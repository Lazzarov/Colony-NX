#pragma once

// A consumer must opt into this ABI. Unrecognized libraries and entry points return null.
// One foreground thread owns the ImGui context, the atlas and all associated draw lists.
#ifdef _WIN32
#define NX_GUI_EXPORT __declspec(dllexport)
#else
#define NX_GUI_EXPORT
#endif
extern "C" NX_GUI_EXPORT void* nxGuiResolve(const char* library, const char* entry) noexcept;
namespace nxgui {
void* resolve(const char* library,const char* entry) noexcept;
}
