#pragma once
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <wrl/client.h>
#include <cstdint>
#include <cstring>
#include <map>
#include <memory>
#include <mutex>
#include <string>
#include <dxgicommon.h>
#include "SdrFrameTiming.h"
using Microsoft::WRL::ComPtr;
struct IDXGISwapChain;
namespace legacy {
// Hooks are pinned for process lifetime. GPU/COM owning registries and callback
// state must not run static destructors under the loader lock at process exit.
// Normal Stop/WM_DESTROY still releases a window's resources while it is alive.
extern std::recursive_mutex& gate;
extern thread_local bool presenting;
bool Requested(HWND window);
std::wstring Channel(HWND window);
bool RequestedHdr(HWND window);
std::wstring HdrChannel(HWND window);
HWND RequestedWindow(HWND preferred=nullptr);
HWND RequestedDirectDrawWindow(HWND clipperWindow);
void Stage(const wchar_t* name);
void RecordDxgiPublish();
struct FrameHeader { uint32_t magic,width,height,reserved; uint64_t sequence,reserved2; };
static_assert(sizeof(FrameHeader)==32);
struct Output {
    HWND window{}; UINT width{},height{}; HANDLE map{},mutex{},ready{}; FrameHeader* data{};
    // Full-raster DirectDraw stretch. Bits 1–15 hold width, bits 16–30 height.
    uint32_t drawStretch{};
    ~Output();
    bool Open(HWND hwnd,UINT w,UINT h);
    void Publish(const void* pixels,int pitch,bool rgba=false,int bits=32,bool original=false,std::int64_t capturedAt=0);
    void Invalidate(unsigned reason=1);
};
struct PublicationContext {UINT api{},operation{};UINT64 flags{},source{};UINT format{};};
extern thread_local PublicationContext publication;
struct PublicationScope {PublicationContext previous;PublicationScope(UINT api,UINT op,UINT64 flags=0,void* source=nullptr):previous(publication){publication={api,op,flags,reinterpret_cast<UINT64>(source),0};}~PublicationScope(){publication=previous;}};
void TracePublication(const Output& output,const unsigned char* bgra,UINT width=0,UINT height=0);
// The patched vtables belong to the runtime, not a single dummy instance. Keep each
// original separately because DXGI may expose different tables for each API.
extern std::map<void**,void*>& originals;
extern std::map<void*,void*>& codeOriginals;
bool PatchCode(void* object,unsigned slot,void* callback);
bool PatchAddress(void* entry,void* callback);
void* CodeOriginal(void* entry);
template<class F> F OriginalCode(void* object,unsigned slot){return reinterpret_cast<F>(CodeOriginal((*reinterpret_cast<void***>(object))[slot]));}
void* PreparedAddress(DWORD kind,DWORD slot);
template<class F> bool Patch(void* object,unsigned slot,F callback) {
    auto entry=*reinterpret_cast<void***>(object)+slot;
    if(originals.count(entry))return true;
    DWORD protection;
    if(!VirtualProtect(entry,sizeof(void*),PAGE_READWRITE,&protection))return false;
    originals.emplace(entry,*entry);
    InterlockedExchangePointer(entry,reinterpret_cast<void*>(callback));
    DWORD ignored; VirtualProtect(entry,sizeof(void*),protection,&ignored);
    return true;
}
template<class F> F Original(void* object,unsigned slot) {
    auto found=originals.find(*reinterpret_cast<void***>(object)+slot);
    if(found!=originals.end())return reinterpret_cast<F>(found->second);
    auto code=codeOriginals.find((*reinterpret_cast<void***>(object))[slot]);
    return code==codeOriginals.end()?nullptr:reinterpret_cast<F>(code->second);
}
bool InstallDxgi(int api); void StopDxgi(HWND window);
bool InstallHdrDx11();void CaptureHdrDx11(IDXGISwapChain* swap,HWND window);void StopHdrDx11(HWND window);
void ObserveHdrColorSpace(IDXGISwapChain* swap,DXGI_COLOR_SPACE_TYPE color);
bool ObservedColorSpace(IDXGISwapChain* swap,DXGI_COLOR_SPACE_TYPE& color);
bool Install9(bool preparedOnly=false); void Stop9(HWND window);
bool Install8(bool preparedOnly=false); void Stop8(HWND window);
bool InstallDirectDraw(bool preparedOnly=false); void StopDirectDraw(HWND window);
bool InstallPreparedDirectDrawOnly();
}

