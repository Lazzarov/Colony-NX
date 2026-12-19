// Waylith's audio ABI backed by streaming Vorbis, a stereo mixer and libnx audout.
// No engine allocator or managed callback runs on the render thread.
#include <algorithm>
#include <atomic>
#include <cmath>
#include <cstdio>
#include <cstring>
#include <memory>
#include <mutex>
#include <unordered_map>
#include <limits>
#include <new>
#include <vector>
#include <cstdlib>
#include <cstdint>
#include "../../platform/audio/OutputQueue.hpp"
#include "../../platform/audio/StereoFilter.hpp"
#include "../../platform/audio/VoiceEffects.hpp"
#ifdef __SWITCH__
#include "../../platform/audio/SwitchOutput.hpp"
#include "GameFocus.h"
#include <pthread.h>
#else
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#endif
#define STB_VORBIS_NO_STDIO
#define STB_VORBIS_NO_PUSHDATA_API
#define STB_VORBIS_NO_INTEGER_CONVERSION
#define STB_VORBIS_HEADER_ONLY
#include <stb_vorbis.c>

namespace {
using namespace nxaudio;
using Id=uint64_t;
using Allocate=void*(*)(size_t);
using Resize=void*(*)(void*,size_t);
using Release=void(*)(void*);
constexpr size_t MaxInput=128u<<20;
constexpr unsigned MaxVoices=128;
constexpr size_t MaxEchoBytes=16u<<20;
struct Block {
    unsigned char* data{};
    size_t bytes{};
    Release release{};
    Block()=default;
    Block(const Block&)=delete;
    ~Block() { if (data) release(data); }
    bool copy(const void* source,size_t size,Allocate allocate,Release free) {
        if (!source || !size || size>MaxInput || !allocate || !free) return false;
        data=static_cast<unsigned char*>(allocate(size));
        if (!data) return false;
        bytes=size;
        release=free;
        std::memcpy(data,source,size);
        return true;
    }
};
struct Info { Id frames{}; unsigned channels{},rate{}; };
using Stream=std::unique_ptr<stb_vorbis,decltype(&stb_vorbis_close)>;
Stream decoder(const void* data,size_t n) {
    if (!data || !n || n>MaxInput) return Stream(nullptr,&stb_vorbis_close);
    int err=0;
    return Stream(stb_vorbis_open_memory(static_cast<const unsigned char*>(data),static_cast<int>(n),
                                       &err,nullptr),&stb_vorbis_close);
}
Info inspect(const void* data,size_t n) {
    auto in=decoder(data,n);
    if (!in) return {};
    auto info=stb_vorbis_get_info(in.get());
    if (info.channels<1 || info.channels>2 || info.sample_rate<8000 || info.sample_rate>192000) return {};
    unsigned count=stb_vorbis_stream_length_in_samples(in.get());
    if (!count || count==UINT32_MAX) return {};
    return {count,static_cast<unsigned>(info.channels),info.sample_rate};
}
struct Sound {
    Info info;
    Block block;
    bool pcm{};
};
struct Path {
    Id group{};
    float volume{1},pitch{1};
    bool paused{},mute{};
};
struct Point { float x{},y{},z{}; };
struct Voice : Path {
    std::shared_ptr<Sound> sound;
    Stream stream{nullptr,&stb_vorbis_close};
    bool playing{true},loop{},automatic{},spatial{},matrixSet{};
    int priority{128},rolloff{};
    Point position{};
    float pan{},nearDistance{1},farDistance{500},doppler{1};
    // Both endpoints are sampled at the engine's frame boundary. Keeping a
    // distance per voice includes camera motion even when the source is static.
    float previousDistance{},dopplerScale{1};
    Id spatialFrame{};
    bool haveDistance{};
    float matrix[4]{};
    StereoFilter lowPass,highPass;
    StereoEcho echo;
    StereoReverb reverb;
    unsigned trailing{};
    Id beginAt{},base{},next{};
    unsigned valid{};
    double frame{};
    static constexpr unsigned Count=1024;
    float samples[Count*2]{};
    bool read(Id at,float& l,float& r) {
        const auto channels=sound->info.channels;
        if (at>=sound->info.frames) return false;
        if (sound->pcm) {
            auto* p=reinterpret_cast<const int16_t*>(sound->block.data)+at*channels;
            l=p[0]*(1.f/32768.f);
            r=p[channels-1]*(1.f/32768.f);
            return true;
        }
        if (at<base || at-base>=valid) {
            if (at!=next && !stb_vorbis_seek(stream.get(),static_cast<unsigned>(at))) return false;
            base=at;
            int frames=stb_vorbis_get_samples_float_interleaved(stream.get(),channels,samples,Count*channels);
            if (frames<=0) { valid=0; return false; }
            valid=static_cast<unsigned>(frames);
            next=at+valid;
        }
        auto* p=samples+(at-base)*channels;
        l=p[0]; r=p[channels-1];
        return true;
    }
};
struct Mixer {
    std::mutex guard;
    std::unordered_map<Id,std::shared_ptr<Sound>> sounds;
    std::unordered_map<Id,Path> groups;
    std::unordered_map<Id,std::unique_ptr<Voice>> voices;
    Allocate alloc{};
    Resize resize{};
    Release release{};
    Id serial{},clock{},mixed{},active{},peaks{},filtered{},echoed{},reverberated{},tails{};
    float volume{1},peak{};
    Point listener{},forward{0,0,1},up{0,1,0};
    bool paused{},silent{};
    std::atomic<bool> stop{false};
    std::atomic<int> health{0},recoveries{0};
#ifdef __SWITCH__
    pthread_t worker{};
#else
    HANDLE worker{};
#endif
    bool running{};
};
// Process lifetime avoids a static destructor reentering the managed heap after CLR shutdown.
// wa_shutdown joins the only worker and explicitly releases all engine-owned data.
Mixer& engine() { static auto* value=new Mixer; return *value; }
using Lock=std::lock_guard<std::mutex>;
float finite(float f,float fallback=0) { return std::isfinite(f) ? f : fallback; }
float level(float f) { return std::clamp(finite(f),0.f,16.f); }
float speed(float f) { return std::clamp(finite(f,1),.01f,8.f); }
float balance(float f) { return std::clamp(finite(f),-1.f,1.f); }

float distanceTo(const Point& p,const Point& q) {
    float x=p.x-q.x,y=p.y-q.y,z=p.z-q.z;
    return std::sqrt(x*x+y*y+z*z);
}
void updateMotion(Voice& v,const Point& listener,Id current) {
    if (!v.spatial || !v.playing || v.paused || !(v.doppler>0)) {
        v.haveDistance=false;
        v.dopplerScale=1;
        return;
    }
    if (v.haveDistance && current==v.spatialFrame) return;
    float distance=distanceTo(v.position,listener);
    auto elapsed=current-v.spatialFrame;
    float target=1;
    if (v.haveDistance && elapsed>0 && elapsed<=kRate/4 && std::isfinite(distance)) {
        // Positive radial velocity means recession. Ignore discontinuities such
        // as a camera teleport and smooth the estimate over roughly 60 ms.
        float velocity=(distance-v.previousDistance)*kRate/float(elapsed);
        constexpr float soundSpeed=343.f;
        if (std::abs(velocity)<soundSpeed) {
            float delta=std::clamp(velocity*v.doppler,-soundSpeed*.5f,soundSpeed);
            target=soundSpeed/(soundSpeed+delta);
        }
        float weight=1.f-std::exp(-float(elapsed)/(kRate*.06f));
        v.dopplerScale+=(target-v.dopplerScale)*weight;
    } else v.dopplerScale=1;
    v.haveDistance=std::isfinite(distance);
    v.previousDistance=distance;
    v.spatialFrame=current;
}

void spatial(const Mixer& s,const Voice& v,float& gain,float& pan) {
    Point p{v.position.x-s.listener.x,v.position.y-s.listener.y,v.position.z-s.listener.z};
    float d=std::sqrt(p.x*p.x+p.y*p.y+p.z*p.z);
    const float minimum=std::max(v.nearDistance,.001f);
    const float maximum=std::max(v.farDistance,minimum+.001f);
    if (d>minimum) {
        const float range=std::clamp(d,minimum,maximum);
        gain*=v.rolloff==1 ? (maximum-range)/(maximum-minimum) : minimum/range;
    }
    if (d>.001f) {
        const auto& u=s.up;
        const auto& f=s.forward;
        pan=balance(pan+((u.y*f.z-u.z*f.y)*p.x+(u.z*f.x-u.x*f.z)*p.y+(u.x*f.y-u.y*f.x)*p.z)/d);
    }
}
void render(Mixer& s,int16_t* out) {
    float block[kSamples]{};
    Lock lock(s.guard);
    if (!s.paused) {
        for (auto& pair:s.voices) {
            auto& v=*pair.second;
            if (!v.playing || v.paused || v.beginAt>=s.clock+kPeriod) continue;
            bool paused=false;
            float gain=v.mute ? 0 : v.volume;
            float pitch=v.pitch,pan=v.pan;
            Id g=v.group;
            for (size_t depth=0;g && depth<s.groups.size();++depth) {
                auto i=s.groups.find(g);
                if (i==s.groups.end()) break;
                if (i->second.paused) { paused=true; break; }
                gain*=i->second.mute ? 0.f : i->second.volume;
                pitch*=i->second.pitch;
                g=i->second.group;
            }
            if (paused) continue;
            if (v.spatial) spatial(s,v,gain,pan);
            double step=double(v.sound->info.rate)*speed(pitch*(v.spatial ? v.dopplerScale : 1.f))/kRate;
            Id total=v.sound->info.frames;
            for (unsigned i=0;i<kPeriod;++i) {
                if (s.clock+i<v.beginAt) continue;
                float left=0,right=0;
                if (v.loop && v.frame>=double(total)) v.frame=std::fmod(v.frame,double(total));
                if (v.frame<double(total)) {
                    const Id position=static_cast<Id>(v.frame);
                    if (!v.read(position,left,right)) { v.playing=false; break; }
                    const float f=static_cast<float>(v.frame-double(position));
                    if (f>0 && position+1<total) {
                        float l=0,r=0;
                        if (v.read(position+1,l,r)) { left+=(l-left)*f; right+=(r-right)*f; }
                    }
                    v.frame+=step;
                    v.trailing=0;
                    ++s.active;
                } else {
                    // Finish delay lines in output time, even for clips shorter
                    // than the first reflection. Never seek past the decoder.
                    v.frame=double(total);
                    if (v.trailing>=v.echo.tailFrames()+v.reverb.tailFrames()) {
                        v.playing=false;
                        break;
                    }
                    ++v.trailing;
                    ++s.tails;
                }
                if (v.lowPass.enabled() || v.highPass.enabled()) {
                    v.lowPass.apply(left,right);
                    v.highPass.apply(left,right);
                    ++s.filtered;
                }
                if (v.echo.enabled()) { v.echo.apply(left,right); ++s.echoed; }
                if (v.reverb.enabled()) { v.reverb.apply(left,right); ++s.reverberated; }
                if (v.matrixSet) {
                    float l=left*v.matrix[0]+right*v.matrix[1];
                    right=left*v.matrix[2]+right*v.matrix[3]; left=l;
                }
                block[i*2]+=left*gain*std::min(1.f,1-pan);
                block[i*2+1]+=right*gain*std::min(1.f,1+pan);
            }
        }
        s.clock+=kPeriod;
    }
    for (unsigned i=0;i<kSamples;++i) {
        const float value=finite(block[i]*s.volume);
        s.peak=std::max(s.peak,std::abs(value));
        if (std::abs(value)>1) ++s.peaks;
        out[i]=static_cast<int16_t>(std::lrint(std::clamp(value,-1.f,1.f)*32767.f));
    }
    s.mixed+=kPeriod;
}

#ifdef __SWITCH__
static SwitchOutput transport;
static OutputQueue<SwitchOutput> output(transport);
void* pump(void*) {
    auto& s=engine();
    int16_t pcm[kSamples];
    if (!s.silent) output.enable();
    unsigned failures=0;
    uint32_t previous=nxGameFocusSnapshot();
    while (!s.stop.load()) {
        const uint32_t stamp=nxGameFocusSnapshot();
        const bool active=(stamp&1u)!=0;
        if (s.silent) {
            if (active) render(s,pcm);
            svcSleepThread(20000000);
            continue;
        }
        const auto ms=armTicksToNs(armGetSystemTick())/1000000;
        // A sleeping audio thread may never see the inactive sample. Drain the
        // old service first so the gap cannot trip the one-second stall timer.
        int space=stamp!=previous ? output.poll(false,ms) : 0;
        previous=stamp;
        if (space>=0) space=output.poll(active,ms);
        if (space<0) {
            s.health=space;
            if (++failures>3) break;
            svcSleepThread(100000000);
            output.enable();
            continue;
        }
        if (active && failures) {
            ++s.recoveries;
            s.health=0;
            failures=0;
        }
        for (int i=0;i<space;++i) {
            render(s,pcm);
            if (output.submit(pcm,kSamples,ms)!=1) break;
        }
        svcSleepThread(active ? 3000000 : 50000000);
    }
    output.disable();
    return nullptr;
}
#else
DWORD WINAPI pump(void*) {
    auto& s=engine();
    int16_t pcm[kSamples];
    ULONGLONG next=GetTickCount64();
    while (!s.stop.load()) {
        // The desktop integration always uses a silent sink. Mix at the console period.
        render(s,pcm);
        next+=20;
        auto now=GetTickCount64();
        if (now<next) Sleep(static_cast<DWORD>(next-now));
        if (now>next+100) next=now;
    }
    return 0;
}
#endif

void wa_set_allocator(Allocate a,Resize r,Release f) {
    auto& s=engine(); Lock lock(s.guard);
    if (!s.running) { s.alloc=a; s.resize=r; s.release=f; }
}
int wa_init(unsigned rate,unsigned channels,int nullBackend) {
    auto& s=engine(); Lock lock(s.guard);
    if (s.running || rate!=kRate || channels!=kChannels || !s.alloc || !s.resize || !s.release) {
        s.health=-1; return -1;
    }
    s.clock=s.mixed=s.active=s.peaks=s.filtered=0;
    s.echoed=s.reverberated=s.tails=0;
    s.volume=1; s.paused=false; s.peak=0;
    s.silent=nullBackend!=0;
    s.stop=false; s.health=0; s.recoveries=0;
#ifdef __SWITCH__
    pthread_attr_t attr{};
    if (pthread_attr_init(&attr)) { s.health=-2; return -2; }
    int error=pthread_attr_setstacksize(&attr,256u*1024);
    if (!error) error=pthread_create(&s.worker,&attr,pump,nullptr);
    pthread_attr_destroy(&attr);
    if (error) { s.health=-error; return -error; }
#else
    s.worker=CreateThread(nullptr,0,pump,nullptr,0,nullptr);
    if (!s.worker) { s.health=-2; return -2; }
#endif
    s.running=true;
    return 0;
}
void wa_shutdown() {
    auto& s=engine();
    if (!s.running) return;
    s.stop=true;
#ifdef __SWITCH__
    pthread_join(s.worker,nullptr);
#else
    WaitForSingleObject(s.worker,INFINITE);
    CloseHandle(s.worker);
#endif
    Lock lock(s.guard);
    s.running=false;
    std::fprintf(stderr,"NX audio mixed=%llu source=%llu peak=%.6f clipped=%llu health=%d recoveries=%d\n",
                 static_cast<unsigned long long>(s.mixed),static_cast<unsigned long long>(s.active),
                 double(s.peak),static_cast<unsigned long long>(s.peaks),int(s.health),int(s.recoveries));
    std::fprintf(stderr,"NX audio filtered=%llu\n",static_cast<unsigned long long>(s.filtered));
    std::fprintf(stderr,"NX audio echo=%llu reverb=%llu tails=%llu\n",
                 static_cast<unsigned long long>(s.echoed),static_cast<unsigned long long>(s.reverberated),
                 static_cast<unsigned long long>(s.tails));
    s.voices.clear(); s.sounds.clear(); s.groups.clear();
    s.alloc=nullptr; s.release=nullptr; s.resize=nullptr;
}
int wa_last_error() { return engine().health; }
unsigned wa_sample_rate() { return kRate; }
unsigned wa_channels() { return kChannels; }
unsigned wa_period_frames() { return kPeriod; }
Id wa_time_frames() { auto& s=engine(); Lock lock(s.guard); return s.clock; }
void wa_set_master_volume(float volume) { auto& s=engine(); Lock lock(s.guard); s.volume=level(volume); }
void wa_set_master_paused(int paused) { auto& s=engine(); Lock lock(s.guard); s.paused=paused!=0; }
void wa_set_listener(float x,float y,float z,float fx,float fy,float fz,float ux,float uy,float uz) {
    auto& s=engine(); Lock lock(s.guard);
    s.listener={x,y,z}; s.forward={fx,fy,fz}; s.up={ux,uy,uz};
}
void wa_update() {
    auto& s=engine(); Lock lock(s.guard);
    for (auto i=s.voices.begin();i!=s.voices.end();) {
        if (!i->second->playing && i->second->automatic) i=s.voices.erase(i);
        else {
            updateMotion(*i->second,s.listener,s.clock);
            ++i;
        }
    }
}
int wa_playing_count() {
    auto& s=engine(); Lock lock(s.guard);
    int count=0;
    for (auto& i:s.voices) if (i.second->playing && !i.second->paused) ++count;
    return count;
}
int wa_device_recoveries() { return engine().recoveries; }
int wa_device_lost() { return engine().health.load()!=0; }
int wa_probe_memory(const void* data,size_t n,Id* frames,unsigned* channels,unsigned* rate) {
    if (!frames || !channels || !rate) return -1;
    auto info=inspect(data,n);
    *frames=info.frames; *channels=info.channels; *rate=info.rate;
    return info.frames ? 0 : -1;
}
std::vector<unsigned char> readFile(const char* path) {
    if (!path) return {};
    std::unique_ptr<FILE,decltype(&fclose)> f(std::fopen(path,"rb"),&fclose);
    if (!f || std::fseek(f.get(),0,SEEK_END)) return {};
    long bytes=std::ftell(f.get());
    if (bytes<=0 || size_t(bytes)>MaxInput || std::fseek(f.get(),0,SEEK_SET)) return {};
    std::vector<unsigned char> data(static_cast<size_t>(bytes));
    if (std::fread(data.data(),1,data.size(),f.get())!=data.size()) return {};
    return data;
}
int wa_probe_file(const char* path,Id* frames,unsigned* channels,unsigned* rate) try {
    auto bytes=readFile(path);
    return wa_probe_memory(bytes.data(),bytes.size(),frames,channels,rate);
} catch (...) { return -1; }
Id store(const void* data,size_t n,Info info,bool pcm) try {
    if (!info.frames || !data || !n || n>MaxInput) return 0;
    auto& s=engine(); Lock lock(s.guard);
    auto sound=std::make_shared<Sound>();
    if (!sound->block.copy(data,n,s.alloc,s.release)) return 0;
    sound->info=info;
    sound->pcm=pcm;
    auto id=++s.serial;
    s.sounds.emplace(id,std::move(sound));
    return id;
} catch (...) { return 0; }
Id wa_sound_load_memory_stream(const void* data,size_t size,int) {
    // All compressed sources are owned. The original managed span can be released immediately.
    return store(data,size,inspect(data,size),false);
}
Id wa_sound_load_file_stream(const char* path) try {
    auto bytes=readFile(path);
    return wa_sound_load_memory_stream(bytes.data(),bytes.size(),1);
} catch (...) { return 0; }
Id wa_sound_load_pcm(const void* data,Id frames,unsigned channels,unsigned rate,int format) {
    if (format!=1 || !frames || channels<1 || channels>2 || rate<8000 || rate>192000 ||
        frames>MaxInput/(channels*2u)) return 0;
    return store(data,size_t(frames)*channels*2,{frames,channels,rate},true);
}
unsigned get32(const unsigned char* p) {
    return unsigned(p[0])|(unsigned(p[1])<<8)|(unsigned(p[2])<<16)|(unsigned(p[3])<<24);
}
Id wa_sound_load_memory(const void* data,size_t n) {
    auto* p=static_cast<const unsigned char*>(data);
    if (!p || n<12 || n>MaxInput) return 0;
    if (std::memcmp(p,"RIFF",4) || std::memcmp(p+8,"WAVE",4)) return wa_sound_load_memory_stream(data,n,1);
    unsigned channels=0,rate=0;
    for (size_t pos=12;pos<=n-8;) {
        unsigned length=get32(p+pos+4);
        if (length>n-pos-8) return 0;
        auto* bytes=p+pos+8;
        if (!std::memcmp(p+pos,"fmt ",4) && length>=16) {
            if ((get32(bytes)&65535)!=1 || (get32(bytes+12)>>16)!=16) return 0;
            channels=get32(bytes)>>16;
            rate=get32(bytes+4);
        } else if (!std::memcmp(p+pos,"data",4) && channels && length%(channels*2)==0) {
            return wa_sound_load_pcm(bytes,length/(channels*2),channels,rate,1);
        }
        pos+=8+length+(length&1);
    }
    return 0;
}
void wa_sound_release(Id id) {
    auto& s=engine(); Lock lock(s.guard);
    s.sounds.erase(id);
}
#define SOUND_QUERY(type,name,expr) type name(Id id) { \
    auto& s=engine(); Lock lock(s.guard); auto it=s.sounds.find(id); \
    if (it==s.sounds.end()) { return {}; } \
    const auto& sound=*it->second; return (expr); }
SOUND_QUERY(Id,wa_sound_length_frames,sound.info.frames)
SOUND_QUERY(Id,wa_sound_resident_bytes,sound.block.bytes)
SOUND_QUERY(unsigned,wa_sound_channels,sound.info.channels)
SOUND_QUERY(unsigned,wa_sound_rate,sound.info.rate)
SOUND_QUERY(int16_t*,wa_sound_pcm,sound.pcm ? reinterpret_cast<int16_t*>(sound.block.data) : nullptr)
#undef SOUND_QUERY
Id wa_group_create(Id parent) try {
    auto& s=engine(); Lock lock(s.guard);
    if (parent && !s.groups.count(parent)) return 0;
    Id id=++s.serial;
    s.groups.emplace(id,Path{parent});
    return id;
} catch (...) { return 0; }
void wa_group_release(Id id) {
    auto& s=engine(); Lock lock(s.guard);
    auto p=s.groups.find(id);
    if (p==s.groups.end()) return;
    for (auto& g:s.groups) if (g.second.group==id) g.second.group=p->second.group;
    for (auto& v:s.voices) if (v.second->group==id) v.second->group=p->second.group;
    s.groups.erase(p);
}
#define GROUP_SET(name,type,expr) void name(Id id,type value) { \
    auto& s=engine(); Lock lock(s.guard); auto i=s.groups.find(id); \
    if (i!=s.groups.end()) i->second.expr; }
GROUP_SET(wa_group_set_volume,float,volume=level(value))
GROUP_SET(wa_group_set_mute,int,mute=value!=0)
GROUP_SET(wa_group_set_pitch,float,pitch=speed(value))
GROUP_SET(wa_group_set_paused,int,paused=value!=0)
#undef GROUP_SET

Id wa_voice_play(Id sound,Id group,int paused,int automatic) try {
    auto& s=engine(); Lock lock(s.guard);
    auto source=s.sounds.find(sound);
    if (source==s.sounds.end() || (group && !s.groups.count(group))) return 0;
    auto v=std::make_unique<Voice>();
    v->group=group;
    v->automatic=automatic!=0;
    v->paused=paused!=0;
    v->sound=source->second;
    if (!v->sound->pcm) {
        v->stream=decoder(v->sound->block.data,v->sound->block.bytes);
        if (!v->stream) return 0;
    }
    if (s.voices.size()>=MaxVoices) {
        auto weakest=s.voices.end();
        for (auto i=s.voices.begin();i!=s.voices.end();++i) {
            if (!i->second->playing) { weakest=i; break; }
            if (i->second->automatic && (weakest==s.voices.end() ||
                i->second->priority>weakest->second->priority)) weakest=i;
        }
        if (weakest==s.voices.end()) return 0;
        s.voices.erase(weakest);
    }
    Id id=++s.serial;
    s.voices.emplace(id,std::move(v));
    return id;
} catch (...) { return 0; }
void wa_voice_stop(Id id) {
    auto& s=engine(); Lock lock(s.guard);
    s.voices.erase(id);
}
int wa_voice_is_playing(Id id) {
    auto& s=engine(); Lock lock(s.guard); auto it=s.voices.find(id);
    return it!=s.voices.end() && it->second->playing;
}
#define VOICE_SET(name,type,expr) void name(Id id,type value) { \
    auto& s=engine(); Lock lock(s.guard); auto i=s.voices.find(id); \
    if (i!=s.voices.end()) { auto& v=*i->second; expr; } }
VOICE_SET(wa_voice_set_paused,int,v.paused=value!=0)
VOICE_SET(wa_voice_set_volume,float,v.volume=level(value))
VOICE_SET(wa_voice_set_mute,int,v.mute=value!=0)
VOICE_SET(wa_voice_set_pitch,float,v.pitch=speed(value))
VOICE_SET(wa_voice_set_priority,int,v.priority=value)
VOICE_SET(wa_voice_set_loop,int,v.loop=value!=0)
VOICE_SET(wa_voice_set_pan,float,v.pan=balance(value))
VOICE_SET(wa_voice_set_group,Id,if (!value || s.groups.count(value)) v.group=value)
VOICE_SET(wa_voice_set_start_time,Id,v.beginAt=value)
VOICE_SET(wa_voice_set_doppler,float,v.doppler=std::max(0.f,finite(value)))
#undef VOICE_SET
int setFilter(Id id,int enabled,float hz,float q,bool high) {
    auto& s=engine(); Lock lock(s.guard);
    auto it=s.voices.find(id);
    if (it==s.voices.end()) return -3;
    auto& v=*it->second;
    (high ? v.highPass : v.lowPass).configure(enabled!=0,high,hz,q);
    return 0;
}
int wa_voice_set_lowpass(Id id,int enabled,float hz,float q) {
    return setFilter(id,enabled,hz,q,false);
}
int wa_voice_set_highpass(Id id,int enabled,float hz,float q) {
    return setFilter(id,enabled,hz,q,true);
}
int wa_voice_set_echo(Id id,int enabled,float delayMs,float feedback,float wet,float dry) try {
    auto& s=engine(); Lock lock(s.guard);
    auto it=s.voices.find(id);
    if (it==s.voices.end()) return -3;
    if (enabled) {
        size_t bytes=StereoEcho::frames(delayMs)*sizeof(effect::Pair);
        for (const auto& pair:s.voices) if (pair.first!=id) bytes+=pair.second->echo.bytes();
        if (bytes>MaxEchoBytes) return -2;
    }
    it->second->echo.configure(enabled!=0,delayMs,feedback,wet,dry);
    return 0;
} catch (...) { return -2; }
int wa_voice_set_reverb(Id id,int enabled,float room,float damp,float wet,float dry,float width,float highCut) try {
    auto& s=engine(); Lock lock(s.guard);
    auto it=s.voices.find(id);
    if (it==s.voices.end()) return -3;
    it->second->reverb.configure(enabled!=0,room,damp,wet,dry,width,highCut);
    return 0;
} catch (...) { return -2; }
void wa_voice_set_mix_matrix(Id id,const float* matrix,unsigned outCh,unsigned inCh) {
    auto& s=engine(); Lock lock(s.guard); auto it=s.voices.find(id);
    if (it==s.voices.end()) return;
    auto& v=*it->second;
    v.matrixSet=matrix && outCh==2 && (inCh==1 || inCh==2);
    if (!v.matrixSet) return;
    if (inCh==1) {
        v.matrix[0]=finite(matrix[0]); v.matrix[1]=0;
        v.matrix[2]=0; v.matrix[3]=finite(matrix[1]);
    } else for (unsigned i=0;i<4;i++) v.matrix[i]=finite(matrix[i]);
}
Id wa_voice_get_position_frames(Id id) {
    auto& s=engine(); Lock lock(s.guard); auto it=s.voices.find(id);
    return it==s.voices.end() ? 0 : static_cast<Id>(it->second->frame);
}
int wa_voice_set_position_frames(Id id,Id frame) {
    auto& s=engine(); Lock lock(s.guard); auto it=s.voices.find(id);
    if (it==s.voices.end() || frame>it->second->sound->info.frames) return -1;
    auto& v=*it->second;
    v.frame=static_cast<double>(frame);
    v.lowPass.reset();
    v.highPass.reset();
    v.echo.reset();
    v.reverb.reset();
    v.trailing=0;
    v.playing=frame<v.sound->info.frames;
    return 0;
}
void wa_voice_set_3d(Id id,int enabled,float min,float max,int rolloff) {
    auto& s=engine(); Lock lock(s.guard); auto it=s.voices.find(id);
    if (it==s.voices.end()) return;
    auto& v=*it->second;
    v.spatial=enabled!=0; v.nearDistance=finite(min,1); v.farDistance=finite(max,500);
    v.rolloff=rolloff;
}
void wa_voice_set_3d_position(Id id,float x,float y,float z) {
    auto& s=engine(); Lock lock(s.guard); auto it=s.voices.find(id);
    if (it!=s.voices.end()) it->second->position={x,y,z};
}
}

extern "C" void* nxResolveAudio(const char* lib,const char* name) {
    if (!lib || !name || std::strcmp(lib,"waylithaudio")) return nullptr;
#define BIND(fn) if (!std::strcmp(name,#fn)) return reinterpret_cast<void*>(&fn)
    BIND(wa_set_allocator); BIND(wa_init); BIND(wa_shutdown); BIND(wa_last_error);
    BIND(wa_sample_rate); BIND(wa_channels); BIND(wa_period_frames); BIND(wa_time_frames);
    BIND(wa_set_master_volume); BIND(wa_set_master_paused); BIND(wa_set_listener);
    BIND(wa_update); BIND(wa_playing_count); BIND(wa_device_recoveries); BIND(wa_device_lost);
    BIND(wa_probe_memory); BIND(wa_probe_file); BIND(wa_sound_load_memory);
    BIND(wa_sound_load_memory_stream); BIND(wa_sound_load_file_stream); BIND(wa_sound_load_pcm);
    BIND(wa_sound_release); BIND(wa_sound_length_frames); BIND(wa_sound_resident_bytes);
    BIND(wa_sound_channels); BIND(wa_sound_rate); BIND(wa_sound_pcm);
    BIND(wa_group_create); BIND(wa_group_release); BIND(wa_group_set_volume);
    BIND(wa_group_set_mute); BIND(wa_group_set_pitch); BIND(wa_group_set_paused);
    BIND(wa_voice_play); BIND(wa_voice_stop); BIND(wa_voice_is_playing); BIND(wa_voice_set_paused);
    BIND(wa_voice_set_volume); BIND(wa_voice_set_mute); BIND(wa_voice_set_pitch);
    BIND(wa_voice_set_priority); BIND(wa_voice_set_loop); BIND(wa_voice_set_pan);
    BIND(wa_voice_set_mix_matrix); BIND(wa_voice_set_group); BIND(wa_voice_get_position_frames);
    BIND(wa_voice_set_position_frames); BIND(wa_voice_set_start_time);
    BIND(wa_voice_set_3d); BIND(wa_voice_set_3d_position); BIND(wa_voice_set_doppler);
    BIND(wa_voice_set_lowpass); BIND(wa_voice_set_highpass);
    BIND(wa_voice_set_echo); BIND(wa_voice_set_reverb);
#undef BIND
    return nullptr;
}
