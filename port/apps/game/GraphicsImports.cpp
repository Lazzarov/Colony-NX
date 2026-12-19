#include <cstring>
#include <cstdint>
#if defined(_WIN32)
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#endif
#define VK_NO_PROTOTYPES
#define VMA_STATIC_VULKAN_FUNCTIONS 0
#define VMA_DYNAMIC_VULKAN_FUNCTIONS 1
#include <v3.5.0.h>
#include "../../platform/graphics/vma/compat.hpp"
#include "../../platform/graphics/ui/GuiBridge.hpp"
extern "C" void* nxImageResolve(const char*,const char*) noexcept;
extern "C" void nxGameCursor(int,int,int);
extern "C" void nxGameRender();

extern "C" void* nxResolveGraphics(const char* lib,const char* name) {
    if (!lib || !name) return nullptr;
    if (!std::strcmp(lib,"NxGame") && !std::strcmp(name,"nxGameCursor"))
        return reinterpret_cast<void*>(&nxGameCursor);
    if (!std::strcmp(lib,"imgui") && !std::strcmp(name,"Render"))
        return reinterpret_cast<void*>(&nxGameRender);
    if (auto* p=nxGuiResolve(lib,name)) return p;
    if (auto* p=nxImageResolve(lib,name)) return p;
    if (const auto p=nxVmaResolveImport(lib,name)) return reinterpret_cast<void*>(p);
    return nullptr;
}
