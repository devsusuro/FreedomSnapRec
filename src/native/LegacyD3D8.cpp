#include "LegacyCapture.h"
#include "LegacyFpsOverlay.h"
#include "D3D8Abi.h"
namespace legacy {
struct Copy8 {
    Output output;void* surface{};int format{};
    ~Copy8(){dx8::Release(surface);}
    bool Create(void* device,void* source,HWND window){dx8::SurfaceDesc desc{};
        if(FAILED(dx8::Call(source,8,&desc)))return false;format=desc.format;
        if(format!=21&&format!=22&&format!=23&&format!=24&&format!=25)return false;
        return output.Open(window,desc.width,desc.height)&&SUCCEEDED(dx8::Call(device,27,desc.width,desc.height,format,&surface));}
    void Copy(void* device,void* source){dx8::SurfaceDesc desc{};if(FAILED(dx8::Call(source,8,&desc)))return;
        const auto capturedAt=sdrframe::Now();
        if(desc.width!=output.width||desc.height!=output.height||desc.format!=format){output.Invalidate();return;}
        if(FAILED(dx8::Call(device,28,source,static_cast<const RECT*>(nullptr),UINT(0),surface,static_cast<const POINT*>(nullptr))))return;
        dx8::LockedRect rect{};if(SUCCEEDED(dx8::Call(surface,9,&rect,static_cast<const RECT*>(nullptr),DWORD(0x10)))){
            publication.source=reinterpret_cast<UINT64>(source);publication.format=format;output.Publish(rect.pixels,rect.pitch,false,format==23?16:format==24||format==25?15:32,false,capturedAt);dx8::Call(surface,10);}
    }
};
std::map<void*,std::unique_ptr<Copy8>>& copies8=*new std::map<void*,std::unique_ptr<Copy8>>;
using Present8=HRESULT(STDMETHODCALLTYPE*)(void*,const RECT*,const RECT*,HWND,const RGNDATA*);
using Reset8=HRESULT(STDMETHODCALLTYPE*)(void*,dx8::PresentParameters*);
void Capture8(void* device,HWND window){
    if(!window){dx8::CreationParameters p{};if(FAILED(dx8::Call(device,9,&p)))return;window=p.window;}
    if(!Requested(window))return;
    // A replacement device must not compete with the old device's mapping for
    // this HWND. Invalidate the consumer before releasing its staging surface;
    // it can finalize safely, then a subsequent recording opens the new frames.
    for(auto i=copies8.begin();i!=copies8.end();)
        if(i->first!=device&&i->second&&i->second->output.window==window){
            i->second->output.Invalidate(2);i=copies8.erase(i);
        }else ++i;
    void* source{};if(FAILED(dx8::Call(device,16,UINT(0),int(0),&source)))return;
    try{auto& copy=copies8[device];if(!copy){auto candidate=std::make_unique<Copy8>();
            if(!candidate->Create(device,source,window)){copies8.erase(device);dx8::Release(source);return;}copy=std::move(candidate);}
        copy->Copy(device,source);
    }catch(...){dx8::Release(source);throw;}dx8::Release(source);
}
void* present8Entry{};void* reset8Entry{};
struct PresentGuard8 {bool outer;PresentGuard8():outer(!presenting){presenting=true;}~PresentGuard8(){if(outer)presenting=false;}};
HRESULT STDMETHODCALLTYPE OnPresent8(void* d,const RECT* s,const RECT* t,HWND w,const RGNDATA* r){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<Present8>(CodeOriginal(present8Entry));PresentGuard8 scope;
    PublicationScope trace(8,8,0,d);std::unique_ptr<FpsOverlayPass> fps;if(scope.outer)try{Capture8(d,w);fps=DrawGameFps8(d,w,!s&&!t&&!r);}catch(...){}
    HRESULT result=next?next(d,s,t,w,r):E_FAIL;if(fps)fps->Presented(result);return result;
}
HRESULT STDMETHODCALLTYPE OnReset8(void* d,dx8::PresentParameters* p){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<Reset8>(CodeOriginal(reset8Entry));
    ForgetGameFps8(d);auto found=copies8.find(d);if(found!=copies8.end()){found->second->output.Invalidate();copies8.erase(found);}
    HRESULT result=next?next(d,p):E_FAIL;if(SUCCEEDED(result)&&p)RememberGameFps8(d,*p);return result;
}
void* createDevice8Entry{};
using CreateDevice8=HRESULT(STDMETHODCALLTYPE*)(void*,UINT,int,HWND,DWORD,dx8::PresentParameters*,void**);
HRESULT STDMETHODCALLTYPE OnCreateDevice8(void* api,UINT adapter,int type,HWND window,DWORD flags,dx8::PresentParameters* parameters,void** device){auto next=reinterpret_cast<CreateDevice8>(CodeOriginal(createDevice8Entry));HRESULT result=next?next(api,adapter,type,window,flags,parameters,device):E_FAIL;if(SUCCEEDED(result)&&parameters&&device&&*device){std::lock_guard<std::recursive_mutex> lock(gate);RememberGameFps8(*device,*parameters);}return result;}
void TrackCreation8(){HMODULE runtime=GetModuleHandleW(L"d3d8.dll");if(!runtime)return;auto create=reinterpret_cast<void*(WINAPI*)(UINT)>(GetProcAddress(runtime,"Direct3DCreate8"));void* api=create?create(220):nullptr;if(!api)return;createDevice8Entry=(*reinterpret_cast<void***>(api))[dx8::CreateDevice];PatchAddress(createDevice8Entry,reinterpret_cast<void*>(&OnCreateDevice8));dx8::Release(api);}
bool Install8(bool preparedOnly){
    Stage(L"8-start");
    auto present=PreparedAddress(8,15),reset=PreparedAddress(8,14);
    if(present&&reset){TrackCreation8();present8Entry=present;reset8Entry=reset;return PatchAddress(present,reinterpret_cast<void*>(&OnPresent8))&&PatchAddress(reset,reinterpret_cast<void*>(&OnReset8));}
    if(preparedOnly)return false;
    TrackCreation8();
    HMODULE runtime=LoadLibraryW(L"d3d8.dll");if(!runtime)return false;
    auto create=reinterpret_cast<void*(WINAPI*)(UINT)>(GetProcAddress(runtime,"Direct3DCreate8"));if(!create)return false;
    void* api=create(220);if(!api)return false;
    Stage(L"8-api");
    HWND window=CreateWindowW(L"STATIC",L"",WS_POPUP,0,0,16,16,nullptr,nullptr,nullptr,nullptr);
    dx8::PresentParameters p{16,16,22,1,0,1,window,TRUE,FALSE,0,0,0,0};void* device{};
    bool result=window&&SUCCEEDED(dx8::Call(api,dx8::CreateDevice,UINT(0),int(1),window,DWORD(0x20),&p,&device))&&device;
    Stage(L"8-device");
    if(result){auto table=*reinterpret_cast<void***>(device);present8Entry=table[15];reset8Entry=table[14];result=PatchAddress(present8Entry,reinterpret_cast<void*>(&OnPresent8))&&PatchAddress(reset8Entry,reinterpret_cast<void*>(&OnReset8));}
    Stage(L"8-patch");
    dx8::Release(device);dx8::Release(api);if(window)DestroyWindow(window);return result;
}
void Stop8(HWND window){StopGameFps8(window);for(auto i=copies8.begin();i!=copies8.end();)
    if(i->second->output.window==window)i=copies8.erase(i);else ++i;}
}
