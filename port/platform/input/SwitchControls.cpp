#include "SwitchPointer.hpp"
#include <cstring>

namespace {
nxinput::SwitchPointer controller;
bool initialized;

// Called on the application thread after libnx startup. Return Plus separately
// from the pointer state so the caller can decide how to handle the menu.
int nxReadControls(void* output, int bytes)
{
    if (!output || (bytes!=sizeof(nxinput::ControlSample) && bytes!=sizeof(nxinput::RoutedSample) &&
                    bytes!=sizeof(nxinput::SceneSample))) return -1;
    if (!initialized) {
        controller.initialize();
        initialized=true;
    }
    nxinput::SceneSample frame{};
    const bool menu=controller.read(frame);
    std::memcpy(output,&frame,bytes);
    return menu ? 1 : 0;
}
}

// Compose with the host's static P/Invoke resolver. Unknown imports fall through.
extern "C" void* nxResolveInput(const char* library, const char* entry)
{
    if (!library || !entry || std::strcmp(library,"NxInput") || std::strcmp(entry,"nxReadControls"))
        return nullptr;
    return reinterpret_cast<void*>(nxReadControls);
}
