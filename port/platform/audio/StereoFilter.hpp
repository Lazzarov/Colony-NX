#pragma once
#include <algorithm>
#include <cmath>
#include "OutputQueue.hpp"

namespace nxaudio {
// A two-pole filter at the output rate, after source-rate conversion.
// The mixer has two independent histories. The game can change cutoff and
// resonance without restarting playback or reallocating on the audio thread.
class StereoFilter {
    struct State { double z1{},z2{}; };
    State left{},right{};
    double b0{},b1{},a1{},a2{};
    float cutoff{},resonance{};
    bool high{};

    float process(State& s,float value) const {
        const double x=std::isfinite(value) ? value : 0;
        const double y=b0*x+s.z1;
        s.z1=b1*x-a1*y+s.z2;
        s.z2=b0*x-a2*y;
        if (!std::isfinite(y)) { s={}; return 0; }
        return static_cast<float>(y);
    }

public:
    bool enabled() const { return cutoff>0; }
    void reset() { left={}; right={}; }
    void configure(bool on,bool highPass,float hz,float q) {
        if (!on) { cutoff=0; reset(); return; }
        hz=std::clamp(std::isfinite(hz) ? hz : 22000.f,10.f,kRate*.49f);
        q=std::clamp(std::isfinite(q) && q>0 ? q : .70710678f,.05f,32.f);
        if (hz==cutoff && q==resonance && highPass==high) return;
        cutoff=hz; resonance=q; high=highPass;
        const double omega=6.283185307179586*hz/kRate;
        const double c=std::cos(omega),alpha=std::sin(omega)/(2*q);
        const double normal=1/(1+alpha);
        b0=(high ? 1+c : 1-c)*.5*normal;
        b1=(high ? -2 : 2)*b0;
        a1=-2*c*normal;
        a2=(1-alpha)*normal;
    }
    void apply(float& l,float& r) {
        if (!enabled()) return;
        l=process(left,l);
        r=process(right,r);
    }
};
}
