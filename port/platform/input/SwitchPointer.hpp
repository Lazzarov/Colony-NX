#pragma once
#include <switch.h>
#include <cstddef>

namespace nxinput {
struct Sample {
    int32_t connected, select, cancel, rightX, rightY, contacts, finger, x, y;
};

// Extended frame used by the action layer. Keep the nine-word probe ABI intact.
struct ControlSample {
    Sample pointer;
    int32_t leftX, leftY, context, zoomIn, zoomOut, secondFinger, secondX, secondY;
};
static_assert(sizeof(Sample)==9*4 && offsetof(ControlSample,leftX)==9*4 &&
              offsetof(ControlSample,secondFinger)==14*4 && sizeof(ControlSample)==17*4);

struct RoutedSample {
    ControlSample controls;
    int32_t directions;
};
static_assert(offsetof(RoutedSample,directions)==68 && sizeof(RoutedSample)==72);

struct SceneSample {
    RoutedSample routed;
    int32_t commands;
};
static_assert(offsetof(SceneSample,commands)==72 && sizeof(SceneSample)==76);

class SwitchPointer {
    PadState pad{};
    uint64_t buttons{};
public:
    void initialize() {
        padConfigureInput(1, HidNpadStyleSet_NpadStandard);
        padInitializeDefault(&pad);
        hidInitializeTouchScreen();
        padUpdate(&pad);
    }

    bool read(Sample& sample) { return poll(sample,nullptr); }

    bool read(ControlSample& frame) {
        frame = {};
        return poll(frame.pointer,&frame);
    }

    bool read(RoutedSample& frame) {
        const bool menu = read(frame.controls);
        frame.directions = ((buttons & HidNpadButton_Left)  ? 1 : 0) |
                           ((buttons & HidNpadButton_Up)    ? 2 : 0) |
                           ((buttons & HidNpadButton_Right) ? 4 : 0) |
                           ((buttons & HidNpadButton_Down)  ? 8 : 0);
        return menu;
    }

    bool read(SceneSample& frame) {
        const bool menu = read(frame.routed);
        frame.commands = ((buttons & HidNpadButton_X)     ? 1 : 0) |
                         ((buttons & HidNpadButton_L)     ? 2 : 0) |
                         ((buttons & HidNpadButton_R)     ? 4 : 0) |
                         ((buttons & HidNpadButton_Minus) ? 8 : 0) |
                         ((buttons & HidNpadButton_StickL) ? 16 : 0) |
                         ((buttons & HidNpadButton_StickR) ? 32 : 0);
        return menu;
    }

private:
    bool poll(Sample& sample, ControlSample* extended) {
        sample = {};
        padUpdate(&pad);
        sample.connected = padIsConnected(&pad);
        const auto previous=buttons;
        buttons=padGetButtons(&pad);
        const auto stick = padGetStickPos(&pad, 1);
        sample.rightX = stick.x;
        sample.rightY = stick.y;
        if (extended) {
            const auto left = padGetStickPos(&pad, 0);
            extended->leftX = left.x;
            extended->leftY = left.y;
        }
        HidTouchScreenState state{};
        if (hidGetTouchScreenStates(&state, 1) == 1) {
            for (int i = 0; i < state.count && i < 16; ++i) {
                const auto& t = state.touches[i];
                if (t.attributes & HidTouchAttribute_End) continue;
                if (++sample.contacts == 1) {
                    sample.finger = t.finger_id;
                    sample.x = t.x;
                    sample.y = t.y;
                } else if (extended && sample.contacts == 2) {
                    extended->secondFinger = t.finger_id;
                    extended->secondX = t.x;
                    extended->secondY = t.y;
                }
            }
        }
        sample.select = (buttons & HidNpadButton_A) != 0;
        sample.cancel = (buttons & HidNpadButton_B) != 0;
        if (extended) {
            extended->context = (buttons & HidNpadButton_Y) != 0;
            extended->zoomIn = (buttons & HidNpadButton_ZL) != 0;
            extended->zoomOut = (buttons & HidNpadButton_ZR) != 0;
        }
        return (buttons & ~previous & HidNpadButton_Plus) != 0;
    }
};
}
