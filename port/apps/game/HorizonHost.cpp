#include <switch.h>
#include <vulkan/vulkan.h>
#include <cstdio>
#include <cstdint>
#include <cstring>
#include <cerrno>
#include <cstdlib>
#include <atomic>
#include <sys/stat.h>
#include <unistd.h>
#include "game_files.h"
#include "GameFocus.h"
#include "LaunchScreen.h"
#include "UserProfile.h"
#include "../usb/Return.h"
extern "C" {
#include "nxvm.h"
}

extern "C" const void* nxWindowApi();
extern "C" void* nxResolveGraphics(const char*,const char*);
extern "C" void* nxResolveAudio(const char*,const char*);
extern "C" void* nxResolveInput(const char*,const char*);
extern "C" bool nxInstallGame(bool);
extern "C" void nxGameExchangeStart();
extern "C" void nxGameExchangeStop();
extern "C" bool nxGameDefaults();
extern "C" int64_t SystemNative_SysConf(int32_t);
static bool usb,installed;
static FILE* probe;
static std::atomic<u64> startupTick{0};
static std::atomic_flag vulkanStarted=ATOMIC_FLAG_INIT;

static void startupStage(const char* stage) {
    const u64 start=startupTick.load();
    if (!probe || !start) return;
    const auto ms=armTicksToNs(armGetSystemTick()-start)/1000000ULL;
    std::fprintf(probe,"NX startup %s ms=%llu\n",stage,ms);
}

extern "C" bool nxGameCaptureBoot() {
    return usb;
}

extern "C" void nxLaunchGame() {
    startupStage("managed-entry");
    nxlaunch::show(nxlaunch::Stage::RimWorld);
}

namespace {
AppletHookCookie focusCookie{};
std::atomic<uint32_t> focusStamp{0};
static_assert(std::atomic<uint32_t>::is_always_lock_free);
bool watchingFocus,keyboardVisible,leaving;
uint32_t inputStamp;

void updateFocus(bool interrupted) {
    uint32_t active=!leaving && !keyboardVisible && appletGetFocusState()==AppletFocusState_InFocus;
    uint32_t old=focusStamp.load(std::memory_order_relaxed);
    if (interrupted || (old&1u)!=active)
        focusStamp.store(((old&~1u)+2u)|active,std::memory_order_relaxed);
}
void onGameApplet(AppletHookType type,void*) {
    if (type==AppletHookType_OnFocusState || type==AppletHookType_OnResume)
        updateFocus(true);
}
}

extern "C" uint32_t nxGameFocusSnapshot() {
    return focusStamp.load(std::memory_order_relaxed);
}

static int32_t nxGameThreadId() {
    u64 id=0;
    const Result rc=svcGetThreadId(&id,CUR_THREAD_HANDLE);
    if (R_FAILED(rc) || id>INT32_MAX) {
        errno=R_FAILED(rc) ? EIO : EOVERFLOW;
        std::fprintf(stderr,"NX thread ID unavailable rc=%08x id=%llu\n",rc,
                     static_cast<unsigned long long>(id));
        return -1;
    }
    return static_cast<int32_t>(id);
}

extern "C" void nxGameWaitNanos(int64_t nanoseconds) {
    if (nanoseconds>0) svcSleepThread(nanoseconds);
}

extern "C" int64_t nxGameSysConf(int32_t selector) {
    constexpr int32_t palPageSize=2;
    if (selector==palPageSize) return 0x1000;
    return SystemNative_SysConf(selector);
}

extern "C" int nxGameKeyboard(const char* initial,char* output,int capacity,int limit,int multiline) {
    if (!initial || !output || limit<1 || limit>256 || capacity!=4*limit+1 ||
        appletGetFocusState()!=AppletFocusState_InFocus) return -1;
    SwkbdConfig keyboard{};
    const Result create=swkbdCreate(&keyboard,0);
    if (R_FAILED(create)) {
        std::fprintf(stderr,"NX keyboard unavailable %08x\n",create);
        return -1;
    }
    swkbdConfigMakePresetDefault(&keyboard);
    swkbdConfigSetType(&keyboard,SwkbdType_All);
    swkbdConfigSetStringLenMax(&keyboard,static_cast<u32>(limit));
    swkbdConfigSetReturnButtonFlag(&keyboard,multiline ? 1 : 0);
    swkbdConfigSetInitialText(&keyboard,initial);
    output[0]='\0';
    keyboardVisible=true;
    updateFocus(true);
    const Result rc=swkbdShow(&keyboard,output,static_cast<size_t>(capacity));
    swkbdClose(&keyboard);
    keyboardVisible=false;
    updateFocus(true);
    if (R_FAILED(rc)) return -1;
    return static_cast<int>(strnlen(output,static_cast<size_t>(capacity)));
}

extern "C" FILE* nxGameProbe() { return probe; }
extern "C" void nxGameArguments(int argc,char** argv,FILE* diagnostics) {
    probe=diagnostics;
    startupTick=armGetSystemTick();
    usb=argc==2 && argv && argv[1] && !std::strcmp(argv[1],NX_USB_FLAG);
    if (!usb) nxlaunch::show(nxlaunch::Stage::Files);
    if (appletGetAppletType()==AppletType_Application) installed=nxInstallGame(usb);
}

namespace {
constexpr size_t MiB=1024u*1024u;
bool configureMemory() {
    bool large=nxvm_init_protected(1152*MiB);
    auto info=nxvm_stats();
    if (!large) {
        std::fprintf(stderr,"NX data pool unavailable svc=%08x poisoned=%d capacity=%zu\n",
                     info.last_svc_error,int(info.poisoned),info.capacity);
        if (info.poisoned || info.capacity || info.reserved || info.committed ||
            info.reservations || nxvm_virtual_capacity() || !nxvm_init(512*MiB)) return false;
        info=nxvm_stats();
    }
    const size_t arena=nxvm_virtual_capacity();
    const size_t range=(large ? 960 : 416)*MiB;
    const size_t limit=(large ? 768 : 384)*MiB;
    std::fprintf(stderr,"NX pool protected=%d bytes=%zu virtual=%zu gcRange=%zu gcLimit=%zu svc=%08x poisoned=%d\n",
                 int(large),info.capacity,arena,range,limit,info.last_svc_error,int(info.poisoned));
    if (info.poisoned || info.capacity!=(large ? 1152 : 512)*MiB ||
        info.reserved || info.committed || info.reservations || arena<range+64*MiB) return false;
    char rangeHex[24],limitHex[24];
    std::snprintf(rangeHex,sizeof(rangeHex),"%zx",range);
    std::snprintf(limitHex,sizeof(limitHex),"%zx",limit);
    return !setenv("DOTNET_GCRegionRange",rangeHex,1) && !setenv("DOTNET_GCHeapHardLimit",limitHex,1);
}
bool makeDirectory(const char* path) {
    if (!mkdir(path,0700)) return true;
    struct stat s{};
    return errno==EEXIST && !stat(path,&s) && S_ISDIR(s.st_mode);
}
void* nxVulkanLookup() {
    if (!vulkanStarted.test_and_set()) startupStage("vulkan");
    nxlaunch::close();
    return reinterpret_cast<void*>(vkGetInstanceProcAddr);
}
int nxGameState() {
    if (!leaving && !appletMainLoop()) leaving=true;
    updateFocus(false);
    if (leaving) return -1;
    const uint32_t state=nxGameFocusSnapshot();
    const int flags=int(state&1u) | (state!=inputStamp ? 2 : 0);
    inputStamp=state;
    return flags;
}
}

extern "C" int HostConfigureApplication() {
    using nxlaunch::Stage;
    auto failure=[](Stage stage,int code) {
        std::fprintf(stderr,"NX startup failure %d errno=%d\n",code,errno);
        nxlaunch::error(stage);
        return code;
    };
    std::fprintf(stderr,"NX game %s\ncode %s\nlock %s\n",NX_ID,NX_SHA,NX_LOCK);
    const auto type=appletGetAppletType();
    if (type!=AppletType_Application) {
        std::fprintf(stderr,"Application Mode is required\n");
        return failure(Stage::ApplicationMode,1);
    }
    if (!installed) return failure(Stage::Missing,2);
    startupStage("profile");
    nxlaunch::show(Stage::Profile);
    if (chdir("sdmc:" NX_PATH) ||
        !makeDirectory("sdmc:" NX_PATH "/Profile") ||
        !makeDirectory("sdmc:" NX_PATH "/Profile/Temp") ||
        !makeDirectory("sdmc:" NX_PATH "/Profile/Config") ||
        !makeDirectory("sdmc:" NX_PATH "/Mods")) return failure(Stage::Storage,3);
    if (setenv("TMPDIR",NX_PATH "/Profile/Temp",1) || setenv("HOME",NX_PATH "/Profile",1) ||
        setenv("DOTNET_PROCESSOR_COUNT","3",1) || setenv("DOTNET_EnableDiagnostics","0",1))
        return failure(Stage::Startup,4);
    if (!nxGameDefaults()) return failure(Stage::Settings,5);
    if (setenv("NX_GAME_PIPELINES",NX_GAME_USER "/Cache/Vulkan",1))
        std::fprintf(stderr,"NX pipeline directory unavailable\n");
    if (!configureMemory()) return failure(Stage::Memory,6);
    appletHook(&focusCookie,onGameApplet,nullptr);
    watchingFocus=true;
    updateFocus(false);
    inputStamp=nxGameFocusSnapshot();
    nxlaunch::show(Stage::Runtime);
    startupStage("runtime");
    std::fprintf(stderr,"NX directory ready. USB delivery %d\n",int(usb));
    if (usb) nxGameExchangeStart();
    return 0;
}

extern "C" void nxGameLeave(bool clean) {
    nxlaunch::close();
    if (watchingFocus) {
        leaving=true;
        updateFocus(false);
        appletUnhook(&focusCookie);
        watchingFocus=false;
    }
    auto info=nxvm_stats();
    std::fprintf(stderr,"NX exit reserved=%zu committed=%zu svc=%08x poisoned=%d\n",
                 info.reserved,info.committed,info.last_svc_error,int(info.poisoned));
    if (usb) nxGameExchangeStop();
}

extern "C" void* HostResolvePInvoke(const char* lib,const char* name) {
    if (!lib || !name) return nullptr;
    if (!std::strcmp(lib,"libSystem.Native") && !std::strcmp(name,"SystemNative_SysConf"))
        return reinterpret_cast<void*>(&nxGameSysConf);
#define BIND(fn) if (!std::strcmp(name,#fn)) return reinterpret_cast<void*>(&fn)
    if (!std::strcmp(lib,"NxGame")) {
        BIND(nxWindowApi); BIND(nxVulkanLookup); BIND(nxGameState); BIND(nxGameKeyboard);
        BIND(nxGameWaitNanos);
    }
    if (!std::strcmp(lib,"libc")) {
        BIND(setenv); BIND(unsetenv);
        if (!std::strcmp(name,"gettid")) return reinterpret_cast<void*>(&nxGameThreadId);
    }
    if (!std::strcmp(lib,"vulkan")) {
        BIND(vkCreateInstance); BIND(vkEnumerateInstanceVersion);
        BIND(vkEnumerateInstanceExtensionProperties); BIND(vkEnumerateInstanceLayerProperties);
    }
#undef BIND
    if (auto* p=nxResolveInput(lib,name)) return p;
    if (auto* p=nxResolveGraphics(lib,name)) return p;
    if (auto* p=nxResolveAudio(lib,name)) return p;
    if (!std::strncmp(lib,"System.",7) || !std::strncmp(lib,"libSystem.",10) ||
        !std::strcmp(lib,"QCall") || !std::strcmp(lib,"__Internal"))
        return nullptr;
    std::fprintf(stderr,"NX unresolved import %.100s/%.100s\n",lib,name);
    return nullptr;
}
