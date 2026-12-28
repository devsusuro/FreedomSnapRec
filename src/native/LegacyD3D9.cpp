#include "LegacyCapture.h"
#include "LegacyFpsOverlay.h"
#include <d3d9.h>
namespace legacy {
struct Copy9 {
    Output output; IDirect3DDevice9* owner{};
    ComPtr<IDirect3DSurface9> staging,resolve;
    D3DFORMAT format{};
    ULONGLONG presentedAt{};
    bool Create(IDirect3DDevice9* device,IDirect3DSurface9* source,HWND window){
        owner=device;D3DSURFACE_DESC desc{};if(FAILED(source->GetDesc(&desc)))return false;
        format=desc.Format;
        if(format!=D3DFMT_A8R8G8B8&&format!=D3DFMT_X8R8G8B8&&format!=D3DFMT_R5G6B5&&
            format!=D3DFMT_X1R5G5B5&&format!=D3DFMT_A1R5G5B5&&format!=D3DFMT_A2R10G10B10)return false;
        if(!output.Open(window,desc.Width,desc.Height))return false;
        if(desc.MultiSampleType!=D3DMULTISAMPLE_NONE&&FAILED(device->CreateRenderTarget(desc.Width,desc.Height,
            format,D3DMULTISAMPLE_NONE,0,FALSE,&resolve,nullptr)))return false;
        return SUCCEEDED(device->CreateOffscreenPlainSurface(desc.Width,desc.Height,format,D3DPOOL_SYSTEMMEM,&staging,nullptr));
    }
    void Copy(IDirect3DDevice9* device,IDirect3DSurface9* source){
        const auto capturedAt=sdrframe::Now();
        D3DSURFACE_DESC desc{};if(FAILED(source->GetDesc(&desc)))return;
        if(desc.Width!=output.width||desc.Height!=output.height||desc.Format!=format){output.Invalidate();return;}
        if(resolve){if(FAILED(device->StretchRect(source,nullptr,resolve.Get(),nullptr,D3DTEXF_NONE)))return;source=resolve.Get();}
        if(FAILED(device->GetRenderTargetData(source,staging.Get())))return;
        D3DLOCKED_RECT locked{};if(SUCCEEDED(staging->LockRect(&locked,nullptr,D3DLOCK_READONLY))){
            publication.source=reinterpret_cast<UINT64>(source);publication.format=format;output.Publish(locked.pBits,locked.Pitch,false,format==D3DFMT_R5G6B5?16:
                format==D3DFMT_A1R5G5B5||format==D3DFMT_X1R5G5B5?15:format==D3DFMT_A2R10G10B10?31:32,false,capturedAt);staging->UnlockRect();}
    }
};
std::map<IDirect3DSwapChain9*,std::unique_ptr<Copy9>>& copies9=*new std::map<IDirect3DSwapChain9*,std::unique_ptr<Copy9>>;
void Capture9(IDirect3DDevice9* device,IDirect3DSwapChain9* swap,HWND overrideWindow){
    D3DPRESENT_PARAMETERS desc{};if(FAILED(swap->GetPresentParameters(&desc)))return;
    HWND window=overrideWindow?overrideWindow:desc.hDeviceWindow;
    if(!window){D3DDEVICE_CREATION_PARAMETERS p{};if(FAILED(device->GetCreationParameters(&p)))return;window=p.hFocusWindow;}
    if(!Requested(window))return;
    ComPtr<IDirect3DSurface9> source;if(FAILED(swap->GetBackBuffer(0,D3DBACKBUFFER_TYPE_MONO,&source)))return;
    // A replacement device or swap chain cannot open the mapping while the old
    // one holds it. Invalidate the consumer so it can finalize, then release the
    // old copy. Keep a chain that is still presenting to the same window, and
    // allow a short hitch while another device draws to it.
    const auto now=GetTickCount64();
    for(auto i=copies9.begin();i!=copies9.end();)
        if(i->first!=swap&&i->second&&i->second->output.window==window&&now-i->second->presentedAt>2000){
            ForgetGameFps9(i->second->owner);i->second->output.Invalidate(2);i=copies9.erase(i);
        }else ++i;
    auto& copy=copies9[swap];if(!copy){auto candidate=std::make_unique<Copy9>();
        if(!candidate->Create(device,source.Get(),window)){copies9.erase(swap);return;}copy=std::move(candidate);}
    copy->presentedAt=now;copy->Copy(device,source.Get());
}
using Present9=HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*,const RECT*,const RECT*,HWND,const RGNDATA*);
using PresentEx9=HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9Ex*,const RECT*,const RECT*,HWND,const RGNDATA*,DWORD);
using PresentSwap9=HRESULT(STDMETHODCALLTYPE*)(IDirect3DSwapChain9*,const RECT*,const RECT*,HWND,const RGNDATA*,DWORD);
using Reset9=HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9*,D3DPRESENT_PARAMETERS*);
using ResetEx9=HRESULT(STDMETHODCALLTYPE*)(IDirect3DDevice9Ex*,D3DPRESENT_PARAMETERS*,D3DDISPLAYMODEEX*);
void CaptureDevice9(IDirect3DDevice9* device,HWND window){ComPtr<IDirect3DSwapChain9> swap;
    if(SUCCEEDED(device->GetSwapChain(0,&swap)))Capture9(device,swap.Get(),window);}
std::unique_ptr<FpsOverlayPass> DrawDeviceFps9(IDirect3DDevice9* device,HWND window,DWORD flags,bool allow){ComPtr<IDirect3DSwapChain9> swap;if(SUCCEEDED(device->GetSwapChain(0,&swap)))return DrawGameFps9(device,swap.Get(),window,flags,allow);return {};}
// Resolve the trampoline from the entry we actually detoured, not the
// object's current vtable: an overlay can replace that slot with its wrapper.
void* presentEntries[2]{};void* resetEntries[2]{};void* swapEntries[2]{};void* presentExEntry{};void* resetExEntry{};
struct PresentGuard9 {bool outer;PresentGuard9():outer(!presenting){presenting=true;}~PresentGuard9(){if(outer)presenting=false;}};
template<unsigned I> HRESULT STDMETHODCALLTYPE OnPresent9(IDirect3DDevice9* d,const RECT* s,const RECT* t,HWND w,const RGNDATA* r){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<Present9>(CodeOriginal(presentEntries[I]));PresentGuard9 scope;
    PublicationScope trace(9,9,0,d);std::unique_ptr<FpsOverlayPass> fps;if(scope.outer)try{CaptureDevice9(d,w);fps=DrawDeviceFps9(d,w,0,!s&&!t&&!r);}catch(...){}HRESULT result=next?next(d,s,t,w,r):E_FAIL;if(fps)fps->Presented(result);return result;
}
HRESULT STDMETHODCALLTYPE OnPresentEx9(IDirect3DDevice9Ex* d,const RECT* s,const RECT* t,HWND w,const RGNDATA* r,DWORD flags){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<PresentEx9>(CodeOriginal(presentExEntry));PresentGuard9 scope;
    PublicationScope trace(9,10,flags,d);std::unique_ptr<FpsOverlayPass> fps;if(scope.outer)try{CaptureDevice9(d,w);fps=DrawDeviceFps9(d,w,flags,!s&&!t&&!r);}catch(...){}HRESULT result=next?next(d,s,t,w,r,flags):E_FAIL;if(fps)fps->Presented(result);return result;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnPresentSwap9(IDirect3DSwapChain9* swap,const RECT* s,const RECT* t,HWND w,const RGNDATA* r,DWORD flags){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<PresentSwap9>(CodeOriginal(swapEntries[I]));PresentGuard9 scope;
    PublicationScope trace(9,11,flags,swap);std::unique_ptr<FpsOverlayPass> fps;if(scope.outer)try{ComPtr<IDirect3DDevice9> d;if(SUCCEEDED(swap->GetDevice(&d))){Capture9(d.Get(),swap,w);fps=DrawGameFps9(d.Get(),swap,w,flags,!s&&!t&&!r);}}catch(...){}
    HRESULT result=next?next(swap,s,t,w,r,flags):E_FAIL;if(fps)fps->Presented(result);return result;
}
void Forget9(IDirect3DDevice9* device){ForgetGameFps9(device);for(auto i=copies9.begin();i!=copies9.end();)if(i->second->owner==device){i->second->output.Invalidate();i=copies9.erase(i);}else ++i;}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnReset9(IDirect3DDevice9* d,D3DPRESENT_PARAMETERS* p){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<Reset9>(CodeOriginal(resetEntries[I]));Forget9(d);return next?next(d,p):E_FAIL;
}
HRESULT STDMETHODCALLTYPE OnResetEx9(IDirect3DDevice9Ex* d,D3DPRESENT_PARAMETERS* p,D3DDISPLAYMODEEX* m){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<ResetEx9>(CodeOriginal(resetExEntry));Forget9(d);return next?next(d,p,m):E_FAIL;
}
template<unsigned I> bool Attach9(){
    bool result=PatchAddress(presentEntries[I],reinterpret_cast<void*>(&OnPresent9<I>))&&PatchAddress(resetEntries[I],reinterpret_cast<void*>(&OnReset9<I>));
    if(swapEntries[I])result=PatchAddress(swapEntries[I],reinterpret_cast<void*>(&OnPresentSwap9<I>))&&result;
    if constexpr(I==1){if(presentExEntry)result=PatchAddress(presentExEntry,reinterpret_cast<void*>(&OnPresentEx9))&&result;if(resetExEntry)result=PatchAddress(resetExEntry,reinterpret_cast<void*>(&OnResetEx9))&&result;}
    return result;
}
template<unsigned I> bool Prepared9(DWORD kind){
    presentEntries[I]=PreparedAddress(kind,17);resetEntries[I]=PreparedAddress(kind,16);swapEntries[I]=PreparedAddress(kind+10,3);
    if constexpr(I==1){presentExEntry=PreparedAddress(kind,121);resetExEntry=PreparedAddress(kind,132);}
    return presentEntries[I]&&resetEntries[I]&&Attach9<I>();
}
template<unsigned I> bool Patch9(IDirect3DDevice9* device){
    auto table=*reinterpret_cast<void***>(device);presentEntries[I]=table[17];resetEntries[I]=table[16];
    ComPtr<IDirect3DSwapChain9> swap;if(SUCCEEDED(device->GetSwapChain(0,&swap)))swapEntries[I]=(*reinterpret_cast<void***>(swap.Get()))[3];
    if constexpr(I==1){ComPtr<IDirect3DDevice9Ex> ex;if(SUCCEEDED(device->QueryInterface(IID_PPV_ARGS(&ex)))){auto t=*reinterpret_cast<void***>(ex.Get());presentExEntry=t[121];resetExEntry=t[132];}}
    return Attach9<I>();
}
bool Install9(bool preparedOnly){
    bool first=Prepared9<0>(9),second=Prepared9<1>(10);if(first||second)return true;
    if(preparedOnly)return false;
    HWND window=CreateWindowW(L"STATIC",L"",WS_POPUP,0,0,16,16,nullptr,nullptr,nullptr,nullptr);if(!window)return false;
    D3DPRESENT_PARAMETERS p{};p.BackBufferWidth=16;p.BackBufferHeight=16;p.BackBufferFormat=D3DFMT_X8R8G8B8;p.BackBufferCount=1;p.SwapEffect=D3DSWAPEFFECT_DISCARD;p.hDeviceWindow=window;p.Windowed=TRUE;
    ComPtr<IDirect3D9> api;api.Attach(Direct3DCreate9(D3D_SDK_VERSION));ComPtr<IDirect3DDevice9> device;
    bool result=api&&SUCCEEDED(api->CreateDevice(0,D3DDEVTYPE_HAL,window,D3DCREATE_SOFTWARE_VERTEXPROCESSING,&p,&device))&&Patch9<0>(device.Get());
    ComPtr<IDirect3D9Ex> apiEx;ComPtr<IDirect3DDevice9Ex> deviceEx;
    if(SUCCEEDED(Direct3DCreate9Ex(D3D_SDK_VERSION,&apiEx))&&SUCCEEDED(apiEx->CreateDeviceEx(0,D3DDEVTYPE_HAL,window,D3DCREATE_SOFTWARE_VERTEXPROCESSING,&p,nullptr,&deviceEx)))result=Patch9<1>(deviceEx.Get())&&result;
    deviceEx.Reset();device.Reset();DestroyWindow(window);return result;
}
void Stop9(HWND window){StopGameFps9(window);for(auto i=copies9.begin();i!=copies9.end();)
    if(i->second->output.window==window)i=copies9.erase(i);else ++i;}
}
