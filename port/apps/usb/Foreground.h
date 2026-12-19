#pragma once
#include <switch.h>

// This request belongs to this foreground application. Never change system settings.
class UsbForeground {
    u64 start=armGetSystemTick();
    bool active=false;
    u64 limit;
public:
    explicit UsbForeground(u64 maxNs=900000000000ULL):limit(maxNs) {}
    void update() {
        UsbState state=UsbState_Detached;
        const bool requested=armTicksToNs(armGetSystemTick()-start)<limit &&
            R_SUCCEEDED(usbDsGetState(&state)) &&
            (state==UsbState_Configured || state==UsbState_Suspended) &&
            appletGetFocusState()==AppletFocusState_InFocus;
        if (requested!=active && R_SUCCEEDED(appletSetMediaPlaybackState(requested)))
            active=requested;
    }
    void release() {
        if (active && R_SUCCEEDED(appletSetMediaPlaybackState(false))) active=false;
    }
    ~UsbForeground() { release(); }
};
