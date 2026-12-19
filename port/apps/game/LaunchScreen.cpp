#include <switch.h>
#include <cstdint>
#include <cstring>
#include "LaunchScreen.h"
#include "launch_art.h"

extern "C" void* nxImageResolve(const char*,const char*) noexcept;

namespace nxlaunch {
namespace {
using Decode=unsigned char*(*)(const unsigned char*,int,int*,int*,int*,int);
using Free=void(*)(void*);
constexpr unsigned width=1280,height=720,atlasHeight=1120,rowBytes=4*width;
constexpr unsigned stripWidth=640,stripHeight=80,stripY=352;
static_assert(sizeof(launchArt)>1024 && sizeof(launchArt)<=512*1024);
static_assert(height+5*stripHeight==atlasHeight && 2*stripWidth==width);
Framebuffer screen{};
Free release;
unsigned char* pixels;
bool opened,attempted;
constexpr unsigned track=264;
unsigned completed;
u64 lastDraw;

// Keep the warm-up image entirely optional. No game state, disk reads, text
// libraries or callbacks into CoreCLR are required for an early error message.
void open() noexcept {
    attempted=true;
    auto decode=reinterpret_cast<Decode>(nxImageResolve("stb","stbi_load_from_memory"));
    release=reinterpret_cast<Free>(nxImageResolve("stb","stbi_image_free"));
    if (!decode || !release) return;
    int w=0,h=0,n=0;
    pixels=decode(launchArt,sizeof(launchArt),&w,&h,&n,4);
    if (!pixels) return;
    auto win=nwindowGetDefault();
    if (!win || w!=int(width) || h!=int(atlasHeight) || n!=3 ||
        R_FAILED(framebufferCreate(&screen,win,width,height,PIXEL_FORMAT_RGBA_8888,2))) {
        close();
        return;
    }
    opened=true;
    if (R_FAILED(framebufferMakeLinear(&screen))) close();
}
}

void close() noexcept {
    // Do not reopen after Waylith has taken ownership of the VI window.
    attempted=true;
    if (opened) framebufferClose(&screen);
    opened=false;
    if (pixels) release(pixels);
    pixels=nullptr;
}

void show(Stage stage) noexcept {
    const unsigned index=static_cast<unsigned>(stage);
    if (index>=10 || appletGetFocusState()!=AppletFocusState_InFocus) return;
    if (!attempted) open();
    if (!opened) return;
    u32 stride=0;
    auto* out=static_cast<unsigned char*>(framebufferBegin(&screen,&stride));
    if (out && stride>=rowBytes) {
        for (unsigned y=0;y<height;y++) {
            std::memcpy(out+y*stride,pixels+y*rowBytes,rowBytes);
        }
        const auto* strip=pixels+(height+index/2*stripHeight)*rowBytes+(index%2)*stripWidth*4;
        for (unsigned y=0;y<stripHeight;y++)
            std::memcpy(out+(stripY+y)*stride+stripWidth*4,strip+y*rowBytes,stripWidth*4);
        if (stage==Stage::Files) {
            for (unsigned y=412;y<415;y++) {
                auto* line=reinterpret_cast<u32*>(out+y*stride)+863;
                for (unsigned x=0;x<track;x++)
                    line[x]=x<completed ? 0xffe8d8c4u : 0xff605345u;
            }
        }
    }
    framebufferEnd(&screen);
}

void files(unsigned long long done,unsigned long long total) noexcept {
    if (!opened || !total || done>total) return;
    const unsigned position=static_cast<unsigned>((done*track)/total);
    if (position<=completed) return;
    const u64 now=armGetSystemTick();
    if (done!=total && lastDraw && armTicksToNs(now-lastDraw)<200000000ULL) return;
    completed=position;
    lastDraw=now;
    show(Stage::Files);
}

void error(Stage stage) noexcept {
    show(stage);
    if (!opened) return;
    const u64 start=armGetSystemTick();
    while (appletMainLoop() && appletGetFocusState()==AppletFocusState_InFocus &&
           armTicksToNs(armGetSystemTick()-start)<4500000000ULL) svcSleepThread(50000000);
    close();
}
}

extern "C" void nxLaunchGame() { nxlaunch::show(nxlaunch::Stage::RimWorld); }
extern "C" void nxLaunchFailed() { nxlaunch::error(nxlaunch::Stage::Startup); }
extern "C" void nxLaunchStorageFailed() { nxlaunch::error(nxlaunch::Stage::Storage); }
