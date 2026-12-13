#pragma once
#include <windows.h>
// Minimal Direct3D 8 COM ABI declarations. Kept separate from D3D9 headers;
// D3D8 has no native x64 Windows runtime. A third-party x64 implementation
// (DXVK) can expose this ABI; no replacement runtime is redistributed.
namespace dx8 {
inline constexpr unsigned CreateDevice=15;
struct PresentParameters { UINT width,height;int format;UINT count;int multisample,swapEffect;
    HWND window;BOOL windowed,autoDepth;int depthFormat;DWORD flags;UINT refresh,interval; };
struct SurfaceDesc { int format,type;DWORD usage;int pool;UINT size;int multisample;UINT width,height; };
struct CreationParameters { UINT adapter;int type;HWND window;DWORD behavior; };
struct LockedRect { int pitch;void* pixels; };
template<class... A> HRESULT Call(void* object,unsigned slot,A... args) {
    return reinterpret_cast<HRESULT(STDMETHODCALLTYPE*)(void*,A...)>((*reinterpret_cast<void***>(object))[slot])(object,args...);
}
inline void Release(void* object){if(object)Call(object,2);}
}
