#include <atomic>
#include <cstddef>
#include <cstdint>
#include <cstdlib>
#include <cstring>
#include <type_traits>

// Ordinary allocator pointers are returned to stb. Do not put an allocation header
// before pixels or adopt the caller's input buffer. Release through stbi_image_free.
namespace {
constexpr size_t requestLimit=64u*1024*1024;
static_assert(std::atomic<uint64_t>::is_always_lock_free);
std::atomic<uint64_t> allocations{},releases{},resizes{},denied{},requested{};

bool allowed(size_t n) noexcept {
    if (n>requestLimit) { ++denied; return false; }
    requested+=n;
    return true;
}

void* acquire(size_t n) noexcept {
    if (!allowed(n)) return nullptr;
    auto* p=std::malloc(n ? n : 1);
    if (p) ++allocations;
    return p;
}

void release(void* p) noexcept {
    if (p) { ++releases; std::free(p); }
}

void* resize(void* old,size_t n) noexcept {
    if (!old) return acquire(n);
    if (!n) { release(old); return nullptr; }
    if (!allowed(n)) return nullptr;
    auto* p=std::realloc(old,n);
    if (p) ++resizes;
    return p;
}
}

#define STBI_MAX_DIMENSIONS 16384
#define STBI_MALLOC(n) acquire(n)
#define STBI_REALLOC(p,n) resize(p,n)
#define STBI_FREE(p) release(p)
#define STBIW_MALLOC(n) acquire(n)
#define STBIW_REALLOC(p,n) resize(p,n)
#define STBIW_FREE(p) release(p)
#define STB_IMAGE_STATIC
#define STB_IMAGE_WRITE_STATIC
#define STBI_WRITE_NO_STDIO
#ifdef _WIN32
#define STBI_WINDOWS_UTF8
#define NX_IMAGE_EXPORT extern "C" __declspec(dllexport)
#else
#define NX_IMAGE_EXPORT extern "C"
#endif
#define STB_IMAGE_IMPLEMENTATION
#include <stb_image.h>
#define STB_IMAGE_WRITE_IMPLEMENTATION
#include <stb_image_write.h>

static_assert(sizeof(void*)==8 && sizeof(stbi_uc)==1 && sizeof(stbi_us)==2 &&
              sizeof(float)==4 && sizeof(int)==4);
static_assert(std::is_same_v<stbi_write_func,void(void*,void*,int)>);
#define NX_IMAGE(result,name,args) static_assert(std::is_same_v<decltype(&name),result (*) args>);
#include "ImageFunctions.inc"
#undef NX_IMAGE

NX_IMAGE_EXPORT void* nxImageResolve(const char* lib,const char* name) noexcept {
    if (!lib || !name || std::strcmp(lib,"stb")) return nullptr;
#define NX_IMAGE(result,fn,args) if (!std::strcmp(name,#fn)) return reinterpret_cast<void*>(&fn);
#include "ImageFunctions.inc"
#undef NX_IMAGE
    return nullptr;
}

// Read only after all readers have been joined. Requested bytes include reallocations,
// so this is deliberately not a measurement of peak memory.
NX_IMAGE_EXPORT int nxImageCounts(uint64_t* out,int count) noexcept {
    if (!out || count!=5) return -1;
    out[0]=allocations.load(); out[1]=releases.load(); out[2]=resizes.load();
    out[3]=denied.load(); out[4]=requested.load();
    return 0;
}
