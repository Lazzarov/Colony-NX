// The engine owns its Vulkan instance and swapchain. Only the VI window is borrowed from libnx.
#include <cstddef>
#include <cstdint>
#if defined(__SWITCH__) && !defined(NX_WINDOW_HOST)
#include <switch.h>
#define VK_USE_PLATFORM_VI_NN
#define NX_WINDOW_EXPORT extern "C"
#elif defined(NX_WINDOW_HOST) && defined(_WIN64) && !defined(__SWITCH__)
#define NX_WINDOW_EXPORT extern "C" __declspec(dllexport)
#else
#error Select either Horizon or the Windows headless verification build
#endif
#define VK_NO_PROTOTYPES
#include <vulkan/vulkan.h>

namespace {
#ifdef __SWITCH__
constexpr const char* platform=VK_NN_VI_SURFACE_EXTENSION_NAME;
static_assert(sizeof(VkViSurfaceCreateInfoNN)==32 && offsetof(VkViSurfaceCreateInfoNN,window)==24);
#else
constexpr const char* platform=VK_EXT_HEADLESS_SURFACE_EXTENSION_NAME;
#endif

VkResult create(PFN_vkGetInstanceProcAddr resolve,VkInstance instance,
                VkSurfaceKHR* out,PFN_vkDestroySurfaceKHR* release) {
    if (!resolve || !instance || !out || !release) return VK_ERROR_INITIALIZATION_FAILED;
    *out=VK_NULL_HANDLE;
    *release=nullptr;
    auto destroy=reinterpret_cast<PFN_vkDestroySurfaceKHR>(resolve(instance,"vkDestroySurfaceKHR"));
    if (!destroy) return VK_ERROR_EXTENSION_NOT_PRESENT;
#ifdef __SWITCH__
    auto make=reinterpret_cast<PFN_vkCreateViSurfaceNN>(resolve(instance,"vkCreateViSurfaceNN"));
    if (!make) return VK_ERROR_EXTENSION_NOT_PRESENT;
    VkViSurfaceCreateInfoNN ci{};
    ci.sType=VK_STRUCTURE_TYPE_VI_SURFACE_CREATE_INFO_NN;
    ci.window=nwindowGetDefault();
    if (!ci.window) return VK_ERROR_INITIALIZATION_FAILED;
#else
    auto make=reinterpret_cast<PFN_vkCreateHeadlessSurfaceEXT>(resolve(instance,"vkCreateHeadlessSurfaceEXT"));
    if (!make) return VK_ERROR_EXTENSION_NOT_PRESENT;
    VkHeadlessSurfaceCreateInfoEXT ci{};
    ci.sType=VK_STRUCTURE_TYPE_HEADLESS_SURFACE_CREATE_INFO_EXT;
#endif
    VkSurfaceKHR surface{};
    const auto rc=make(instance,&ci,nullptr,&surface);
    if (rc!=VK_SUCCESS) return rc;
    if (!surface) return VK_ERROR_INITIALIZATION_FAILED;
    *out=surface;
    *release=destroy;
    return VK_SUCCESS;
}

struct Api {
    uint32_t version,bytes;
    const char* extensions[2];
    decltype(&create) attach;
};
static_assert(sizeof(VkInstance)==8 && sizeof(VkSurfaceKHR)==8);
static_assert(sizeof(Api)==32 && offsetof(Api,extensions)==8 && offsetof(Api,attach)==24);
constexpr Api api{1,sizeof(Api),{VK_KHR_SURFACE_EXTENSION_NAME,platform},create};
}

NX_WINDOW_EXPORT const void* nxWindowApi() { return &api; }
