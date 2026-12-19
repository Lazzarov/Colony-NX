#pragma once
#include <cstddef>
#include <cstdint>
#include <cstring>

namespace nxaudio {

constexpr unsigned kSlots=3, kPeriod=960, kChannels=2, kRate=48000, kPage=4096;
constexpr unsigned kSamples=kPeriod*kChannels, kBytes=kSamples*sizeof(int16_t);
static_assert(kBytes<=kPage && kPeriod*1000/kRate==20);
struct alignas(kPage) Packet { int16_t pcm[kPage/sizeof(int16_t)]; };
static_assert(alignof(Packet)==kPage && sizeof(Packet)==kPage);

struct Format {
    uint32_t rate,channels,bits;
    bool stopped;
};

enum class Fault : int {
    None, Open, Format, Start, Append, Release, Ownership, Stop, Stalled, InvalidInput
};

struct Statistics {
    uint64_t accepted{},released{},submitted{},replayed{},discarded{};
    uint32_t opens{},pauses{},emptyTransitions{},failures{},timeouts{};
    Fault lastFault{};
    uint32_t lastResult{};
};

// Exactly one thread owns all calls, including pause and disposal. No service callback can enter managed code.
// Transport::release returns one slot, -1 if none or an invalid index for unexpected service data.
template<class Transport>
class OutputQueue {
    Packet blocks[kSlots]{};
    unsigned order[kSlots]{};
    unsigned used{};
    bool enabled{},opened{},started{};
    uint64_t lastProgress{};
    Fault error{};
    Statistics stats{};
    Transport& driver;

    int fail(Fault reason,uint32_t result=0) {
        if (error==Fault::None) {
            error=reason;
            stats.lastFault=reason;
            stats.lastResult=result;
            ++stats.failures;
        }
        shutdown();
        return -static_cast<int>(error);
    }

    void shutdown() {
        if (!opened) return;
        const uint32_t result=started ? driver.stop() : 0;
        driver.close();
        opened=started=false;
        if (result && error==Fault::None) {
            error=Fault::Stop;
            stats.lastFault=error;
            stats.lastResult=result;
            ++stats.failures;
        }
    }

    bool send(unsigned i,bool replay) {
        const auto rc=driver.append(i,blocks[i].pcm,kPage,kBytes);
        if (rc) { fail(Fault::Append,rc); return false; }
        ++stats.submitted;
        if (replay) ++stats.replayed;
        return true;
    }

    bool connect(uint64_t ms) {
        Format f{};
        if (auto rc=driver.open(f)) { fail(Fault::Open,rc); return false; }
        opened=true;
        ++stats.opens;
        if (f.rate!=kRate || f.channels!=kChannels || f.bits!=16 || !f.stopped) {
            fail(Fault::Format);
            return false;
        }
        if (auto rc=driver.start()) { fail(Fault::Start,rc); return false; }
        started=true;
        lastProgress=ms;
        for (unsigned j=0;j<used;j++) if (!send(order[j],true)) return false;
        return true;
    }

    bool reclaim(uint64_t ms) {
        const unsigned before=used;
        // Bound each pass even if the driver returns corrupt tags or never settles.
        for (unsigned n=0;n<before;n++) {
            int index=-1;
            if (auto rc=driver.release(index)) { fail(Fault::Release,rc); return false; }
            if (index==-1) break;
            unsigned pos=0;
            while (pos<used && static_cast<int>(order[pos])!=index) ++pos;
            if (pos==used) { fail(Fault::Ownership); return false; }
            for (unsigned j=pos+1;j<used;j++) order[j-1]=order[j];
            --used;
            ++stats.released;
            lastProgress=ms;
        }
        if (before && !used) ++stats.emptyTransitions;
        return true;
    }

public:
    explicit OutputQueue(Transport& device) : driver(device) {}
    OutputQueue(const OutputQueue&)=delete;
    OutputQueue& operator=(const OutputQueue&)=delete;

    void enable() {
        if (opened) return;
        enabled=true;
        error=Fault::None;
    }

    // Only an explicit disable discards unacknowledged audio. Pauses and errors retain those pages.
    void disable() {
        shutdown();
        enabled=false;
        stats.discarded+=used;
        used=0;
    }

    // Return the number of writable periods, zero while idle, or a negative latched fault.
    int poll(bool foreground,uint64_t ms) {
        if (error!=Fault::None) return -static_cast<int>(error);
        if (!enabled) return 0;
        if (!foreground) {
            if (opened) {
                ++stats.pauses;
                if (reclaim(ms)) shutdown();
            }
            return -static_cast<int>(error);
        }
        if (!opened) {
            if (!connect(ms)) return -static_cast<int>(error);
        } else {
            if (!reclaim(ms)) return -static_cast<int>(error);
            if (ms<lastProgress) lastProgress=ms;
            if (used && ms-lastProgress>=1000) {
                ++stats.timeouts;
                return fail(Fault::Stalled);
            }
        }
        return static_cast<int>(kSlots-used);
    }

    int submit(const int16_t* data,int samples,uint64_t ms) {
        if (error!=Fault::None) return -static_cast<int>(error);
        if (!started || used==kSlots) return 0;
        if (!data || samples!=static_cast<int>(kSamples)) return fail(Fault::InvalidInput);
        bool busy[kSlots]{};
        for (unsigned j=0;j<used;j++) busy[order[j]]=true;
        unsigned i=0;
        while (i<kSlots && busy[i]) ++i;
        if (i==kSlots) return fail(Fault::Ownership);
        std::memcpy(blocks[i].pcm,data,kBytes);
        if (!used) lastProgress=ms;
        order[used++]=i;
        ++stats.accepted;
        if (!send(i,false)) return -static_cast<int>(error);
        return 1;
    }

    unsigned pending() const { return used; }
    bool running() const { return started; }
    Fault fault() const { return error; }
    const Statistics& statistics() const { return stats; }
};

} // namespace nxaudio
