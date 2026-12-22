#include <switch.h>
#include <cstdio>
#include <cstring>
#include <algorithm>
#include <array>
#include <atomic>
#include <cerrno>
#include <fcntl.h>
#include <memory>
#include <new>
#include <string>
#include <sys/stat.h>
#include <sys/statvfs.h>
#include <unistd.h>
#include <pthread.h>
#include "MtpServer.h"
#include "MtpStorage.h"
#include "SwitchMtpDatabase.h"
#include "../usb/Foreground.h"
#include "game_files.h"
#include "UserProfile.h"
#include "LaunchScreen.h"
#include "InstalledSizes.h"

int nxlink=0;
extern "C" FILE* nxGameProbe();
namespace {
using std::string;
using namespace install;
using nxinstall::library;
constexpr auto root="sdmc:" NX_PATH "/";
constexpr size_t limit=64u<<20;
constexpr unsigned partCount=sizeof(parts)/sizeof(parts[0]);
constexpr unsigned fileCount=sizeof(files)/sizeof(files[0]);
bool receiving,received,finished;
std::atomic<bool> stop{false};
u64 began,doneAt;
UsbForeground* foreground;
PadState pad{};
pthread_t service{};
bool serviceReady,frameDelivered,returning;

string hex(const unsigned char* data,size_t n) {
    constexpr char code[]="0123456789abcdef";
    string result;
    result.reserve(2*n);
    for (size_t i=0;i<n;++i) {
        result+=code[data[i]>>4]; result+=code[data[i]&15];
    }
    return result;
}
bool absent(const string& path) {
    struct stat s{};
    return stat(path.c_str(),&s) && errno==ENOENT;
}
bool directory(const string& path) {
    if (!mkdir(path.c_str(),0700)) return true;
    struct stat s{};
    return errno==EEXIST && !stat(path.c_str(),&s) && S_ISDIR(s.st_mode);
}
string folder() {
    unsigned char id[12];
    randomGet(id,sizeof(id));
    string base="sdmc:/switch/RimWorld-NX/usb";
    if (!directory(base)) return {};
    string path=base+"/game-"+hex(id,sizeof(id));
    return mkdir(path.c_str(),0700) ? string{} : path;
}
using FilePtr=std::unique_ptr<FILE,decltype(&fclose)>;
FilePtr createNew(const string& path) {
    int fd=open(path.c_str(),O_WRONLY|O_CREAT|O_EXCL,0600);
    FILE* f=fd<0 ? nullptr : fdopen(fd,"wb");
    if (fd>=0 && !f) close(fd);
    return FilePtr(f,&fclose);
}
bool writeText(const string& path,const string& data) {
    auto f=createNew(path);
    if (!f || fwrite(data.data(),1,data.size(),f.get())!=data.size() || fflush(f.get())) return false;
    return fclose(f.release())==0;
}
bool hashMatches(const string& path,unsigned bytes,const char* expected,unsigned char* buffer) {
    FilePtr f(fopen(path.c_str(),"rb"),&fclose);
    if (!f) return false;
    Sha256Context sha;
    sha256ContextCreate(&sha);
    while (bytes) {
        unsigned n=std::min(bytes,128u*1024);
        if (fread(buffer,1,n,f.get())!=n) return false;
        sha256ContextUpdate(&sha,buffer,n);
        bytes-=n;
    }
    if (fgetc(f.get())!=EOF || ferror(f.get())) return false;
    unsigned char sum[32];
    sha256ContextGetHash(&sha,sum);
    return hex(sum,sizeof(sum))==expected;
}
bool verify(const string& path,unsigned bytes,const char* expected,bool full=true,unsigned char* scratch=nullptr) {
    struct stat s{};
    if (stat(path.c_str(),&s) || !S_ISREG(s.st_mode) || s.st_size!=bytes) return false;
    if (!full) return true;
    if (scratch) return hashMatches(path,bytes,expected,scratch);
    auto buffer=std::make_unique<unsigned char[]>(128u*1024);
    return hashMatches(path,bytes,expected,buffer.get());
}

struct DirectoryReader {
    static constexpr unsigned batch=32;
    FsFileSystem* fs=fsdevGetDeviceFileSystem("sdmc");
    std::unique_ptr<FsDirectoryEntry[]> entries{new(std::nothrow) FsDirectoryEntry[batch]};
    unsigned directories{},reads{};

    template<class Record>
    bool operator()(std::string_view parent,size_t expected,Record record) {
        if (!fs || !entries) return false;
        string path=NX_PATH "/";
        path.append(parent);
        FsDir dir{};
        if (R_FAILED(fsFsOpenDirectory(fs,path.c_str(),FsDirOpenMode_ReadFiles,&dir))) return false;
        ++directories;
        bool ok=false;
        for (size_t seen=0;seen<expected+128;) {
            s64 count=0;
            ++reads;
            if (R_FAILED(fsDirRead(&dir,&count,batch,entries.get())) || count<0 || count>batch) break;
            if (!count) { ok=true; break; }
            seen+=static_cast<size_t>(count);
            for (s64 i=0;i<count;++i) {
                const auto& item=entries[i];
                if (item.type!=FsDirEntryType_File) continue;
                size_t length=strnlen(item.name,sizeof(item.name));
                if (length && length<sizeof(item.name) &&
                    record(std::string_view(item.name,length),item.file_size)) { ok=true; break; }
            }
            if (ok) break;
        }
        fsDirClose(&dir);
        return ok;
    }
};

struct InstalledFiles {
    DirectoryReader reader;
    nxinstall::InstalledSizes<fileCount> sizes;
    u64 started=armGetSystemTick();
    bool present(unsigned index) { return sizes.contains(files,index,reader); }
    void report() const {
        const auto ms=armTicksToNs(armGetSystemTick()-started)/1000000ULL;
        if (auto* log=nxGameProbe())
            std::fprintf(log,"NX install checks ms=%llu directories=%u batches=%u matched=%zu\n",
                         ms,reader.directories,reader.reads,sizes.hits());
    }
};

bool serve(const string& path,bool incoming) {
    if (path.empty()) return false;
    receiving=incoming;
    received=finished=false;
    began=armGetSystemTick();
    usb_device_descriptor desc{};
    desc.bLength=USB_DT_DEVICE_SIZE; desc.bDescriptorType=USB_DT_DEVICE;
    desc.bcdUSB=0x0110; desc.bMaxPacketSize0=64; desc.idVendor=0x057e;
    desc.idProduct=0x4000; desc.bcdDevice=0x0100; desc.bNumConfigurations=1;
    UsbInterfaceDesc info{};
    USBMtpInterface usb(0,&info);
    android::MtpStorage storage(MTP_STORAGE_REMOVABLE_RAM,path.c_str(),"NX USB",0,false,limit);
    android::SwitchMtpDatabase db;
    db.addStoragePath(path,"NX USB",MTP_STORAGE_REMOVABLE_RAM,true);
    android::MtpServer server(&usb,&db,false,0,0600,0700);
    server.addStorage(&storage);
    if (R_FAILED(usbInitialize(&desc,1,&info))) return false;
    UsbForeground request(incoming ? 300000000000ULL : 0);
    foreground=&request;
    try { server.run(); }
    catch (...) { request.release(); foreground=nullptr; usbExit(); throw; }
    request.release();
    foreground=nullptr;
    usbExit();
    return incoming ? received : finished;
}
struct Writer {
    unsigned index{},offset{};
    bool local{};
    string pending,final;
    FilePtr file{nullptr,&fclose};
    explicit Writer(bool fromSd=false):local(fromSd) { advance(); }
    void advance() {
#ifdef NX_REUSE
        while (index<fileCount && fromCard[index]!=local) ++index;
#endif
    }
    bool complete() const { return index==fileCount && !offset && !file; }
    bool append(const unsigned char* data,size_t size) {
        while (size) {
            if (index>=fileCount) return false;
            const auto& spec=files[index];
            if (!file) {
                final=string(root)+spec.path;
                pending=final+".nx-part";
                if (!absent(final)) return false;
                for (auto k=final.find('/',std::strlen(root));k!=string::npos;k=final.find('/',k+1))
                    if (!directory(final.substr(0,k))) return false;
                file=createNew(pending);
                if (!file) return false;
            }
            size_t count=std::min(size,static_cast<size_t>(spec.bytes-offset));
            if (!count || fwrite(data,1,count,file.get())!=count) return false;
            data+=count; size-=count; offset+=count;
            if (offset==spec.bytes) {
                if (fflush(file.get()) || fclose(file.release()) ||
                    !verify(pending,spec.bytes,spec.sha) || !absent(final) ||
                    rename(pending.c_str(),final.c_str())) return false;
                ++index;
                offset=0;
                advance();
            }
        }
        return true;
    }
};

#ifdef NX_REUSE
bool reuseContent() {
    Writer writer(true);
    auto buffer=std::make_unique<unsigned char[]>(128u*1024);
    std::printf("  Verifying existing content on SD...\n");
    consoleUpdate(nullptr);
    while (writer.index<fileCount) {
        const unsigned before=writer.index;
        const auto& spec=files[before];
        const string src=string("sdmc:" NX_REUSE)+spec.path;
        if (!appletMainLoop() || !verify(src,spec.bytes,spec.sha,false)) {
            std::fprintf(stderr,"NX missing installed input %s errno=%d\n",spec.path,errno);
            return false;
        }
        FilePtr file(fopen(src.c_str(),"rb"),&fclose);
        if (!file) return false;
        for (size_t left=spec.bytes;left;) {
            auto n=std::min(left,size_t(128u*1024));
            if (fread(buffer.get(),1,n,file.get())!=n || !writer.append(buffer.get(),n)) {
                std::fprintf(stderr,"NX installed content mismatch %s errno=%d\n",spec.path,errno);
                return false;
            }
            left-=n;
        }
        if (writer.index<=before || fgetc(file.get())!=EOF || ferror(file.get())) return false;
        if ((before&127)==0) {
            std::printf("  Checked %u / %u\n",writer.index,fileCount);
            consoleUpdate(nullptr);
        }
    }
    return writer.complete();
}
#endif

bool receiveContent() {
    struct statvfs space{};
    uint64_t bytes=limit+(96u<<20);
    for (auto& spec:files) bytes+=spec.bytes;
    if (statvfs(root,&space) || uint64_t(space.f_bavail)*space.f_bsize<bytes) return false;
    Writer writer;
    padConfigureInput(1,HidNpadStyleSet_NpadStandard);
    padInitializeDefault(&pad);
    padUpdate(&pad);
    auto buffer=std::make_unique<unsigned char[]>(limit);
    for (unsigned i=0;i<partCount;++i) {
        string work=folder();
        if (work.empty() || !parts[i].bytes || parts[i].bytes>limit) return false;
        const string info=string("NXGAME1\n" NX_ID "\n")+std::to_string(i)+"\n"+
                          std::to_string(partCount)+"\n"+parts[i].sha+"\n";
        if (!writeText(work+"/game.txt",info)) return false;
        std::fprintf(stderr,"NX USB receiving %u/%u\n",i+1,partCount);
        std::printf("  Installing game data    %u / %u\n",i+1,partCount);
        consoleUpdate(nullptr);
        if (!serve(work,true)) return false;
        string path=work+"/nx-build.bin";
        FilePtr file(fopen(path.c_str(),"rb"),&fclose);
        auto n=parts[i].bytes;
        if (!file || fread(buffer.get(),1,n,file.get())!=n || fgetc(file.get())!=EOF || ferror(file.get())) return false;
        file.reset();
        unsigned char sum[32];
        sha256CalculateHash(sum,buffer.get(),n);
        if (hex(sum,sizeof(sum))!=parts[i].sha || !writer.append(buffer.get(),n)) {
            std::fprintf(stderr,"NX failed to install part=%u file=%u offset=%u errno=%d\n",
                         i,writer.index,writer.offset,errno);
            return false;
        }
        unlink(path.c_str());
        unlink((work+"/game.txt").c_str());
        rmdir(work.c_str());
    }
    if (!writer.complete()) return false;
#ifdef NX_REUSE
    buffer.reset();
    return reuseContent();
#else
    return true;
#endif
}

bool installPrivate(bool usb) {
    InstalledFiles installed;
    auto scratch=std::make_unique<unsigned char[]>(128u*1024);
    string bridgePath=string(root)+bridge.path;
    if (usb && absent(bridgePath)) {
        const string incoming=string(root)+"Probe.dll";
        if (!verify(incoming,bridge.bytes,bridge.sha) || rename(incoming.c_str(),bridgePath.c_str())) return false;
    }
    if (!verify(bridgePath,bridge.bytes,bridge.sha,true,scratch.get())) return false;
    if (usb && absent(string(root)+"RimWorld.dll")) {
        consoleInit(nullptr);
        std::printf("\n  RimWorld   " NX_GAME_VERSION "\n  Keep USB connected during installation.\n\n");
        consoleUpdate(nullptr);
        bool ok=false;
        try { ok=receiveContent(); }
        catch (...) { consoleExit(nullptr); throw; }
        consoleExit(nullptr);
        if (!ok) return false;
    }
    for (unsigned i=0;i<fileCount;i++) {
        if (!usb && !(i&31u)) {
            if (!appletMainLoop()) return false;
            nxlaunch::files(i,fileCount);
        }
        const auto& spec=files[i];
        if (!usb && installed.present(i)) continue;
        if (!verify(string(root)+spec.path,spec.bytes,spec.sha,library(spec.path),scratch.get())) {
            std::fprintf(stderr,"NX verification failed %s errno=%d\n",spec.path,errno);
            return false;
        }
    }
    if (!usb) nxlaunch::files(fileCount,fileCount);
    installed.report();
    return true;
}

bool snapshotLog(FILE* file,const string& to) {
    if (!file) return false;
    int fd=fileno(file);
    struct stat s{};
    if (fd<0 || fstat(fd,&s) || s.st_size<=0) return false;
    size_t count=std::min<uint64_t>(s.st_size,256u<<10);
    string data(count,'\0');
    for (size_t offset=0;offset<count;) {
        ssize_t n=pread(fd,data.data()+offset,count-offset,s.st_size-count+offset);
        if (n<=0) return false;
        offset+=size_t(n);
    }
    return writeText(to,data);
}
bool snapshot(const string& from,const string& to,long maximum,bool tail) {
    FilePtr file(fopen(from.c_str(),"rb"),&fclose);
    if (!file || fseek(file.get(),0,SEEK_END)) return false;
    auto length=ftell(file.get());
    if (length<=0 || (!tail && length>maximum)) return false;
    const auto count=std::min(length,maximum);
    if (fseek(file.get(),length-count,SEEK_SET)) return false;
    string data(static_cast<size_t>(count),'\0');
    if (fread(data.data(),1,data.size(),file.get())!=data.size()) return false;
    if (!tail && (count<32 || std::memcmp(data.data(),"\x89PNG\r\n\x1a\n",8) ||
                  std::memcmp(data.data()+data.size()-8,"IEND",4))) return false;
    return writeText(to,data);
}
bool publish(const char* stage,bool image) {
    string work=folder();
    if (work.empty()) return false;
    if (image && !snapshot(string(root)+"Profile/after-boot.png",work+"/screen.png",8u<<20,false)) {
        rmdir(work.c_str());
        return false;
    }
    auto log=[&](FILE* source,const char* suffix) {
        string to=work+"/"+suffix+".txt";
        if (!snapshotLog(source,to)) snapshot(string(root)+"run-"+suffix+".txt",to,256u<<10,true);
    };
    log(nxGameProbe(),"probe");
    log(stdout,"stdout");
    log(stderr,"stderr");
    const string status=string("NXGAMELOG1\n" NX_ID "\n")+stage+"\n";
    if (!writeText(work+"/status.txt",status) || !writeText(work+"/done.txt",status)) return false;
    const bool ok=serve(work,false);
    for (auto* name:{"status.txt","done.txt","screen.png","probe.txt","stdout.txt","stderr.txt"})
        unlink((work+"/"+name).c_str());
    rmdir(work.c_str());
    return ok;
}
void* reports(void*) try {
    publish("STARTING",false);
    auto start=armGetSystemTick();
    bool early=false,waiting=false,slow=false;
    while (!stop.load()) {
        if (!absent(string(root)+"Profile/after-boot.png")) {
            svcSleepThread(500000000);
            if (publish("FRAME",true)) { frameDelivered=true; break; }
        }
        const u64 time=armTicksToNs(armGetSystemTick()-start);
        if (!early && time>6000000000ULL) {
            early=true;
            publish("RUNTIME",false);
        } else if (!waiting && time>35000000000ULL) {
            waiting=true;
            publish("LOADING",false);
        } else if (!slow && time>150000000000ULL) {
            slow=true;
            publish("BUSY",false);
        }
        if (time>600000000000ULL) break;
        svcSleepThread(500000000);
    }
    return nullptr;
} catch (...) { std::fprintf(stderr,"NX report endpoint unavailable\n"); return nullptr; }
}

bool nxUsbCanSend() { return receiving && !received; }
void nxUsbReceived() { received=true; doneAt=armGetSystemTick(); }
void nxUsbRead(const char* path) {
    if (!receiving && path) {
        auto* p=std::strrchr(path,'/');
        if (p && !std::strcmp(p,"/done.txt")) { finished=true; doneAt=armGetSystemTick(); }
    }
}
bool nxUsbContinue() {
    if (stop.load()) return false;
    if (receiving) {
        if (!appletMainLoop()) return false;
        padUpdate(&pad);
        if (padGetButtonsDown(&pad)&(HidNpadButton_B|HidNpadButton_Plus)) return false;
        foreground->update();
    }
    const auto now=armGetSystemTick();
    if (received || finished) return armTicksToNs(now-doneAt)<1000000000ULL;
    return armTicksToNs(now-began)<(receiving ? 300000000000ULL : returning ? 25000000000ULL : 90000000000ULL);
}
extern "C" bool nxGameDefaults() try {
    if (!directory("sdmc:" NX_GAME_USER_PARENT) || !directory("sdmc:" NX_GAME_USER) ||
        !directory("sdmc:" NX_GAME_USER "/Config") || !directory("sdmc:" NX_GAME_USER "/Saves")) return false;
    const string prefs="sdmc:" NX_GAME_USER "/Config/Prefs.xml";
    if (!absent(prefs)) {
        struct stat st{};
        return !stat(prefs.c_str(),&st) && S_ISREG(st.st_mode);
    }
    unsigned char id[8];
    randomGet(id,sizeof(id));
    const string pending=prefs+".nx-"+hex(id,sizeof(id));
    if (!absent(pending) || !writeText(pending,"<PrefsData><volumeMaster>0.25</volumeMaster><fullscreen>False</fullscreen>"
        "<screenWidth>1280</screenWidth><screenHeight>720</screenHeight>"
        "<langFolderName>English</langFolderName></PrefsData>")) return false;
    return absent(prefs) && rename(pending.c_str(),prefs.c_str())==0;
} catch (...) { return false; }
extern "C" bool nxInstallGame(bool usb) try {
    bool ok=installPrivate(usb);
    std::fprintf(stderr,"NX verified private installation %d errno %d\n",int(ok),errno);
    return ok;
} catch (...) { std::fprintf(stderr,"NX installation failed\n"); return false; }
extern "C" void nxGameExchangeStart() {
    pthread_attr_t attr{};
    if (pthread_attr_init(&attr)) return;
    if (!pthread_attr_setstacksize(&attr,384u*1024) && !pthread_create(&service,&attr,reports,nullptr))
        serviceReady=true;
    pthread_attr_destroy(&attr);
}
extern "C" void nxGameExchangeStop() {
    stop=true;
    if (serviceReady) { pthread_join(service,nullptr); serviceReady=false; }
    if (!frameDelivered) {
        returning=true;
        stop=false;
        try { publish("EXIT",false); }
        catch (...) { std::fprintf(stderr,"NX final USB receipt unavailable\n"); }
    }
}
