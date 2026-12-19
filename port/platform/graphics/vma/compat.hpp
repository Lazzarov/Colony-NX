// Diagnostic adapter for the pinned VMA 3.5.0 header. The old records are byte
// spans, never references to objects larger than the caller's storage.
#pragma once
#include <cstddef>
#include <cstring>
#include <type_traits>

namespace nxvma {
constexpr size_t allocationBytes = 48;
constexpr size_t tableBytes = 216;
static_assert(sizeof(void*) == 8);
static_assert(sizeof(VmaAllocationCreateInfo) == 56 && sizeof(VmaVulkanFunctions) == 224);
static_assert(sizeof(VmaAllocatorCreateInfo) == 88);
static_assert(offsetof(VmaAllocationCreateInfo, minAlignment) == allocationBytes);
static_assert(offsetof(VmaVulkanFunctions, vkGetPhysicalDeviceProperties2KHR) == tableBytes);
static_assert(std::is_trivially_copyable_v<VmaAllocationCreateInfo>);
static_assert(std::is_trivially_copyable_v<VmaAllocatorCreateInfo>);
static_assert(std::is_trivially_copyable_v<VmaVulkanFunctions>);

template<typename T> struct Arg {
    using Input = T;
    T pass(T value) const { return value; }
};

template<> struct Arg<const VmaAllocationCreateInfo*> {
    using Input = const void*;
    VmaAllocationCreateInfo value{};
    const VmaAllocationCreateInfo* pass(Input source) {
        if (!source) return nullptr;
        std::memcpy(&value, source, allocationBytes);
        return &value;
    }
};

template<> struct Arg<const VmaAllocatorCreateInfo*> {
    using Input = const void*;
    VmaAllocatorCreateInfo value{};
    VmaVulkanFunctions table{};
    const VmaAllocatorCreateInfo* pass(Input source) {
        if (!source) return nullptr;
        std::memcpy(&value, source, sizeof(value));
        if (value.pVulkanFunctions) {
            std::memcpy(&table, value.pVulkanFunctions, tableBytes);
            value.pVulkanFunctions = &table;
        }
        return &value;
    }
};

template<auto Function> struct Entry;
template<class R, class... A, R (*Function)(A...)> struct Entry<Function> {
    static constexpr bool changed = (!std::is_same_v<typename Arg<A>::Input, A> || ...);
    static R invoke(typename Arg<A>::Input... args) {
        // Each temporary, including the nested table, lives through this call.
        return Function(Arg<A>{}.pass(args)...);
    }
    static constexpr auto address() {
        if constexpr (changed) return &invoke;
        else return Function;
    }
};
} // namespace nxvma

// The list is generated from global text symbols in the public reference archive.
// Only exact legacy names resolve. Do not fall through to a raw 3.5 function.
extern "C" VMA_CALL_PRE PFN_vkVoidFunction nxVmaResolveImport(const char* library, const char* name) {
    if (!library || std::strcmp(library, "vma") != 0) return nullptr;
    if (!name) return nullptr;
#define NX_VMA_ENTRY(fn) if (std::strcmp(name, #fn) == 0) \
    return reinterpret_cast<PFN_vkVoidFunction>(nxvma::Entry<&fn>::address());
#include "entries.inc"
#undef NX_VMA_ENTRY
    return nullptr;
}
