#pragma once
#include <algorithm>
#include <cmath>
#include <memory>
#include "OutputQueue.hpp"

namespace nxaudio {
namespace effect {
inline float bounded(float x,float low,float high,float fallback=0) {
    return std::clamp(std::isfinite(x) ? x : fallback,low,high);
}
inline float sample(float x) { return std::isfinite(x) ? x : 0; }
struct Pair { float l{},r{}; };
}

// Only configure() allocates. The voice and all its delay lines are owned by
// the mixer, never by the managed allocator or by the Switch audio service.
class StereoEcho {
    std::unique_ptr<effect::Pair[]> line;
    unsigned length{},cursor{},tail{};
    float feedback{},wet{},dry{1};
public:
    static unsigned frames(float ms) {
        return unsigned(std::lround(effect::bounded(ms,1,5000,1)*kRate*.001f));
    }
    bool enabled() const { return length!=0; }
    size_t bytes() const { return length*sizeof(effect::Pair); }
    unsigned tailFrames() const { return tail; }
    void reset() {
        if (length) std::fill_n(line.get(),length,effect::Pair{});
        cursor=0;
    }
    void configure(bool on,float ms,float decay,float mix,float direct) {
        if (!on) { *this=StereoEcho{}; return; }
        const unsigned n=frames(ms);
        if (length!=n) {
            line=std::make_unique<effect::Pair[]>(n);
            cursor=0;
            length=n;
        }
        feedback=effect::bounded(decay,0,.99f);
        wet=effect::bounded(mix,0,1);
        dry=effect::bounded(direct,0,1,1);
        // Include the first return even when feedback is zero. Limit very
        // long feedback chains so a finished one-shot cannot own a slot forever.
        const unsigned repeats=feedback>0 ? unsigned(std::ceil(std::log(.001f)/std::log(feedback))) : 1;
        tail=wet>0 ? std::min(n*repeats,20*kRate) : 0;
    }
    void apply(float& l,float& r) {
        if (!enabled()) return;
        auto& slot=line[cursor];
        const auto delayed=slot;
        l=effect::sample(l); r=effect::sample(r);
        slot={effect::sample(l+feedback*delayed.l),effect::sample(r+feedback*delayed.r)};
        l=dry*l+wet*delayed.l;
        r=dry*r+wet*delayed.r;
        if (++cursor==length) cursor=0;
    }
};

// Four unequal delays mixed through a normalized Hadamard matrix. Per-line
// feedback uses the backend's reference decay interval of 31.7 ms. The
// low-pass inside each loop absorbs high frequencies with every reflection.
class StereoReverb {
    static constexpr unsigned lengths[4]={1213,1429,1613,1823};
    struct Tank {
        float samples[lengths[0]+lengths[1]+lengths[2]+lengths[3]]{};
        unsigned pos[4]{};
        float low[4]{};
        effect::Pair input{};
    };
    std::unique_ptr<Tank> tank;
    float gain[4]{},damping{},wet{},dry{1},width{},cut{};
    unsigned tail{};
public:
    static_assert(sizeof(Tank)<=24*1024,"Reverb storage per voice");
    bool enabled() const { return bool(tank); }
    unsigned tailFrames() const { return tail; }
    void reset() {
        if (tank) *tank=Tank{};
    }
    void configure(bool on,float room,float damp,float mix,float direct,float spread,float highCut) {
        if (!on) { *this=StereoReverb{}; return; }
        if (!tank) tank=std::make_unique<Tank>();
        const float g=.70f+.28f*effect::bounded(room,0,.98f);
        for (unsigned i=0;i<4;++i) gain[i]=std::pow(g,lengths[i]/(.0317f*kRate));
        damping=effect::bounded(damp,0,1)*.92f;
        wet=effect::bounded(mix,0,4);
        dry=effect::bounded(direct,0,10,1);
        width=effect::bounded(spread,0,1,1);
        cut=highCut>0 ? 1-std::exp(-6.283185307f*effect::bounded(highCut,20,20000,20000)/kRate) : 1;
        tail=wet>0 ? unsigned(std::ceil(.0317f*kRate*std::log(.001f)/std::log(g)))+lengths[3] : 0;
    }
    void apply(float& l,float& r) {
        if (!tank) return;
        auto& t=*tank;
        l=effect::sample(l); r=effect::sample(r);
        t.input.l+=cut*(l-t.input.l);
        t.input.r+=cut*(r-t.input.r);
        unsigned at[4],base=0;
        float d[4];
        for (unsigned i=0;i<4;++i) {
            at[i]=base+t.pos[i];
            d[i]=t.samples[at[i]];
            t.low[i]=d[i]+damping*(t.low[i]-d[i]);
            if (++t.pos[i]==lengths[i]) t.pos[i]=0;
            base+=lengths[i];
        }
        const float a=t.low[0]+t.low[1],b=t.low[0]-t.low[1];
        const float c=t.low[2]+t.low[3],e=t.low[2]-t.low[3];
        const float reflected[4]={a+c,b+e,a-c,b-e};
        const float input[4]={t.input.l,t.input.r,-t.input.r,t.input.l};
        for (unsigned i=0;i<4;++i)
            t.samples[at[i]]=effect::sample(.5f*(input[i]+gain[i]*reflected[i]));
        const float mid=.25f*(d[0]+d[3]+d[1]-d[2]);
        const float side=.25f*width*(d[0]+d[3]-d[1]+d[2]);
        l=dry*l+wet*(mid+side);
        r=dry*r+wet*(mid-side);
    }
};
}
