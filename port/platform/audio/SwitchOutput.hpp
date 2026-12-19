#pragma once
#include <switch.h>
#include "OutputQueue.hpp"

namespace nxaudio {

// This adapter is the sole audout user in the application. Descriptors must keep stable addresses.
// The service returns a submitted descriptor's address as an opaque tag. Never dereference a returned tag.
class SwitchOutput {
    AudioOutBuffer entries[kSlots]{};

public:
    SwitchOutput()=default;
    SwitchOutput(const SwitchOutput&)=delete;
    SwitchOutput& operator=(const SwitchOutput&)=delete;

    uint32_t open(Format& format) {
        const Result rc=audoutInitialize();
        if (R_FAILED(rc)) return rc;
        format={audoutGetSampleRate(),audoutGetChannelCount(),audoutGetPcmFormat()==PcmFormat_Int16 ? 16u : 0u,
                audoutGetDeviceState()==AudioOutState_Stopped};
        return 0;
    }

    uint32_t start() { return audoutStartAudioOut(); }
    uint32_t stop() { return audoutStopAudioOut(); }
    void close() { audoutExit(); }

    uint32_t append(unsigned slot,int16_t* data,unsigned capacity,unsigned length) {
        auto& desc=entries[slot];
        desc={};
        desc.buffer=data;
        desc.buffer_size=capacity;
        desc.data_size=length;
        return audoutAppendAudioOutBuffer(&desc);
    }

    uint32_t release(int& slot) {
        AudioOutBuffer* tag=nullptr;
        u32 count=0;
        const Result rc=audoutGetReleasedAudioOutBuffer(&tag,&count);
        if (R_FAILED(rc)) return rc;
        slot=count ? -2 : -1;
        if (count==1) {
            for (unsigned i=0;i<kSlots;i++)
                if (tag==&entries[i]) { slot=static_cast<int>(i); break; }
        }
        return 0;
    }
};

} // namespace nxaudio
