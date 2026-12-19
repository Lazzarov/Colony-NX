#include "imgui.h"
#include "imgui_internal.h"
#include <atomic>
#include <cstdint>

namespace {
// Publish one complete 720p sample. Never call ImGui from the input thread.
constexpr uint32_t modified=1u<<29, visible=1u<<30, pressed=1u<<31;
std::atomic<uint32_t> cursor{0};
static_assert(std::atomic<uint32_t>::is_always_lock_free);

void drawCursor(uint32_t state) {
    auto* context=ImGui::GetCurrentContext();
    if (!context || !context->WithinFrameScope || !(state&visible)) return;
    auto& io=ImGui::GetIO();
    auto* atlas=context->DrawListSharedData.FontAtlas;
    if (!atlas || io.MouseDrawCursor || io.DisplaySize.x<2 || io.DisplaySize.y<2) return;
    const ImVec2 pos((state&2047u)*(io.DisplaySize.x-1)/1279.0f,
                     ((state>>11)&1023u)*(io.DisplaySize.y-1)/719.0f);
    const auto fill=state&pressed ? IM_COL32(105,225,249,255) : IM_COL32(255,255,255,255);
    const auto outline=IM_COL32(10,15,21,255);
    const float scale=1.25f*io.DisplaySize.y/720.0f;
    if (state&modified) {
        // A small stack beside the arrow indicates additive selection or
        // queued orders. Keep the pointer hotspot clear at all four edges.
        auto* list=ImGui::GetForegroundDrawList();
        const float x=pos.x+(pos.x+29*scale<io.DisplaySize.x ? 14 : -16)*scale;
        const float y=pos.y+(pos.y+18*scale<io.DisplaySize.y ? 2 : -15)*scale;
        for (int i=0;i<2;++i) {
            const float dx=x+3*i*scale,dy=y+3*i*scale;
            ImVec2 a(dx,dy),b(dx+9*scale,dy+9*scale);
            list->AddRectFilled(a,b,outline,scale);
            list->AddRect(ImVec2(dx+scale,dy+scale),ImVec2(b.x-scale,b.y-scale),
                          IM_COL32(255,209,111,255),scale,0,1.4f*scale);
        }
    }
    if (!(atlas->Flags & ImFontAtlasFlags_NoMouseCursors)) {
        ImGui::RenderMouseCursor(pos,scale,ImGuiMouseCursor_Arrow,fill,outline,IM_COL32(0,0,0,75));
        return;
    }
    // An atlas built without cursor glyphs still has a white pixel for geometry.
    auto* list=ImGui::GetForegroundDrawList();
    auto at=[&](float x,float y) { return ImVec2(pos.x+x*scale,pos.y+y*scale); };
    list->AddTriangleFilled(pos,at(13,12),at(0,17),outline);
    list->AddTriangleFilled(at(1.5f,3.5f),at(10.5f,11.5f),at(1.5f,15),fill);
}
}

extern "C" void nxGameCursor(int x,int y,int flags) {
    uint32_t state=0;
    if ((flags&1) && unsigned(x)<1280 && unsigned(y)<720)
        state=visible|uint32_t(x)|(uint32_t(y)<<11)|((flags&2) ? pressed : 0u)|((flags&4) ? modified : 0u);
    cursor.store(state,std::memory_order_relaxed);
}

// Waylith snapshots the draw lists immediately after Render. Append to the
// foreground of that same frame, before the snapshot and the Vulkan submission.
extern "C" void nxGameRender() {
    drawCursor(cursor.load(std::memory_order_relaxed));
    ImGui::Render();
}
