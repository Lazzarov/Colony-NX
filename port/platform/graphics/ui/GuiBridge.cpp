#include "GuiBridge.hpp"
#include "imgui.h"
#include "imgui_internal.h"
#include "misc/freetype/imgui_freetype.h"
#include <cstddef>
#include <cstdint>
#include <cstring>

namespace {
struct Point { float x, y; };
struct ImageRef { ImTextureData* data; ImTextureID id; };
static_assert(IMGUI_VERSION_NUM == 19220);
static_assert(sizeof(void*) == 8 && sizeof(int) == 4 && sizeof(ImWchar) == 4 && sizeof(ImDrawIdx) == 2);
static_assert(sizeof(Point) == sizeof(ImVec2) && sizeof(ImageRef) == sizeof(ImTextureRef));
static_assert(offsetof(ImageRef, id) == offsetof(ImTextureRef, _TexID));
static_assert(sizeof(ImGuiIO) == 3064 && sizeof(ImGuiPlatformIO) == 328);
static_assert(sizeof(ImFontAtlas) == 736 && sizeof(ImFontBaked) == 104 && sizeof(ImFontGlyph) == 44);
static_assert(sizeof(ImDrawCmd) == 72 && sizeof(ImDrawVert) == 20 && sizeof(ImDrawList) == 224);
static_assert(sizeof(ImDrawData) == 72 && sizeof(ImTextureData) == 88);
static_assert(sizeof(ImGuiContext) == 11320 && offsetof(ImGuiContext, ActiveIdMouseButton) == 5640);
static_assert(offsetof(ImGuiContext, ActiveIdClickOffset) == 5644 && offsetof(ImGuiContext, ActiveIdWindow) == 5656);
static_assert(offsetof(ImGuiContext, TempKeychordName) == 11256);

Point point(const ImVec2& value) { return {value.x, value.y}; }
ImTextureRef texture(ImageRef value) {
    ImTextureRef ref(value.id);
    ref._TexData = value.data;
    return ref;
}

// Flat arguments are intentional. Never return C++ references, classes with constructors
// or native bool through the managed boundary.
#define NX_UI(lib, result, name, args, expr) result bridge_##name args { return expr; }
#include "GuiFunctions.inc"
#undef NX_UI

struct Binding { const char* library; const char* entry; void* address; };
const Binding entries[] = {
#define NX_UI(lib, result, name, args, expr) {#lib, #name, reinterpret_cast<void*>(&bridge_##name)},
#include "GuiFunctions.inc"
#undef NX_UI
};
static_assert(sizeof(entries) / sizeof(entries[0]) == 46);
}

extern "C" NX_GUI_EXPORT void* nxGuiResolve(const char* library, const char* entry) noexcept {
    if (!library || !entry) return nullptr;
    for (const auto& candidate : entries)
        if (!std::strcmp(candidate.entry, entry) && !std::strcmp(candidate.library, library))
            return candidate.address;
    return nullptr;
}
