#include "LegacyFpsOverlay.h"
#include "GameFpsMailbox.h"
#include "GameFpsPixels.h"
#include <d3d9.h>
#include <vector>
#include <algorithm>
namespace legacy {namespace {
struct Backup9 {ComPtr<IDirect3DSurface9> clean;UINT width{},height{};POINT origin{};bool dirty{};};
struct Renderer9 {
    gamefps::Mailbox mail;HWND window{};IDirect3DDevice9* owner{};ComPtr<IDirect3DSwapChain9> swap;ComPtr<IDirect3DSurface9> crop,paint;std::vector<Backup9> backups;UINT width{},height{};D3DFORMAT format{};bool rotates{},stopping{},forgotten{};
    bool Dirty()const{for(const auto& b:backups)if(b.dirty)return true;return false;}
    void Forget(){forgotten=true;backups.clear();crop.Reset();paint.Reset();swap.Reset();mail.Close();}
    void Restore(HRESULT result){if(forgotten||backups.empty())return;if(rotates&&result==S_OK)std::rotate(backups.begin(),backups.begin()+1,backups.end());auto& b=backups.front();if(!b.dirty)return;ComPtr<IDirect3DSurface9> back;if(FAILED(swap->GetBackBuffer(0,D3DBACKBUFFER_TYPE_MONO,&back)))return;D3DSURFACE_DESC desc{};if(FAILED(back->GetDesc(&desc))||desc.Width!=width||desc.Height!=height||desc.Format!=format){b.dirty=false;return;}if(SUCCEEDED(owner->UpdateSurface(b.clean.Get(),nullptr,back.Get(),&b.origin)))b.dirty=false;}
    bool Draw(IDirect3DSurface9* back){auto pixel=gamefps::PixelFormat::D3D(format);if(!pixel.bytes)return false;UINT left=UINT((width>mail.width?width-mail.width:0)*mail.x+.5f),top=UINT((height>mail.height?height-mail.height:0)*mail.y+.5f),w=(std::min)(mail.width,width-left),h=(std::min)(mail.height,height-top);auto& b=backups.front();
        D3DSURFACE_DESC scratch{};if(crop)crop->GetDesc(&scratch);if(!crop||scratch.Width!=w||scratch.Height!=h){crop.Reset();paint.Reset();if(FAILED(owner->CreateRenderTarget(w,h,format,D3DMULTISAMPLE_NONE,0,FALSE,&crop,nullptr))||FAILED(owner->CreateOffscreenPlainSurface(w,h,format,D3DPOOL_SYSTEMMEM,&paint,nullptr)))return false;}
        if(!b.clean||b.width!=w||b.height!=h){b.clean.Reset();if(FAILED(owner->CreateOffscreenPlainSurface(w,h,format,D3DPOOL_SYSTEMMEM,&b.clean,nullptr)))return false;b.width=w;b.height=h;}
        RECT rect{LONG(left),LONG(top),LONG(left+w),LONG(top+h)};if(FAILED(owner->StretchRect(back,&rect,crop.Get(),nullptr,D3DTEXF_NONE))||FAILED(owner->GetRenderTargetData(crop.Get(),b.clean.Get())))return false;
        D3DLOCKED_RECT source{},target{};if(FAILED(b.clean->LockRect(&source,nullptr,D3DLOCK_READONLY)))return false;HRESULT hr=paint->LockRect(&target,nullptr,0);if(FAILED(hr)){b.clean->UnlockRect();return false;}
        for(UINT y=0;y<h;++y)memcpy(static_cast<BYTE*>(target.pBits)+ptrdiff_t(y)*target.Pitch,static_cast<BYTE*>(source.pBits)+ptrdiff_t(y)*source.Pitch,w*pixel.bytes);pixel.Composite(target.pBits,target.Pitch,w,h,mail.pixels.data(),mail.width*4,mail.opacity/100.f);paint->UnlockRect();b.clean->UnlockRect();b.origin={LONG(left),LONG(top)};
        if(FAILED(owner->UpdateSurface(paint.Get(),nullptr,back,&b.origin)))return false;b.dirty=true;mail.Status(1);InterlockedIncrement64(&mail.header->drawn);InterlockedExchange64(&mail.header->lastDraw,GetTickCount64());return true;
    }
};
std::map<IDirect3DSwapChain9*,std::shared_ptr<Renderer9>>& renderers9=*new std::map<IDirect3DSwapChain9*,std::shared_ptr<Renderer9>>;
struct Pass9:FpsOverlayPass{std::shared_ptr<Renderer9> r;bool done{};~Pass9(){Restore();}void Restore()noexcept override{Presented(S_OK);}void Presented(HRESULT result)noexcept override{if(done)return;done=true;try{r->Restore(result);}catch(...){}}};
}
std::unique_ptr<FpsOverlayPass> DrawGameFps9(IDirect3DDevice9* device,IDirect3DSwapChain9* swap,HWND window,DWORD flags,bool allow)noexcept{try{
    if(flags&D3DPRESENT_DONOTFLIP)return {};D3DPRESENT_PARAMETERS parameters{};if(FAILED(swap->GetPresentParameters(&parameters)))return {};if(!window)window=parameters.hDeviceWindow;if(!window){D3DDEVICE_CREATION_PARAMETERS cp{};if(FAILED(device->GetCreationParameters(&cp)))return {};window=cp.hFocusWindow;}
    auto it=renderers9.find(swap);bool requested=Requested(window);if(it==renderers9.end()){if(!requested)return {};auto r=std::make_shared<Renderer9>();r->window=window;r->owner=device;r->swap=swap;it=renderers9.emplace(swap,r).first;}auto r=it->second;bool active=requested&&r->mail.Read(window);if(!active&&!r->Dirty()){if(r->stopping)renderers9.erase(it);return {};}
    ComPtr<IDirect3DSurface9> back;if(FAILED(swap->GetBackBuffer(0,D3DBACKBUFFER_TYPE_MONO,&back)))return {};D3DSURFACE_DESC desc{};if(FAILED(back->GetDesc(&desc))||desc.MultiSampleType!=D3DMULTISAMPLE_NONE){r->mail.Status(-4);return {};}
    if(parameters.SwapEffect!=D3DSWAPEFFECT_COPY&&parameters.SwapEffect!=D3DSWAPEFFECT_DISCARD){r->mail.Status(-4);return {};}bool rotates=false;UINT count=rotates?parameters.BackBufferCount+1:1;if(r->width!=desc.Width||r->height!=desc.Height||r->format!=desc.Format||r->backups.size()!=count){r->backups.clear();r->backups.resize(count);r->crop.Reset();r->paint.Reset();r->width=desc.Width;r->height=desc.Height;r->format=desc.Format;r->rotates=rotates;}
    auto pass=std::make_unique<Pass9>();pass->r=r;if(active){r->stopping=false;r->mail.header->effect=parameters.SwapEffect;r->mail.header->fullscreen=!parameters.Windowed;if(!allow)r->mail.Status(-8);else if(!r->Draw(back.Get()))r->mail.Status(-6);}return pass;
}catch(...){return {};}}
void StopGameFps9(HWND window){for(auto it=renderers9.begin();it!=renderers9.end();)if(it->second->window==window){it->second->stopping=true;it->second->mail.Close();if(!it->second->Dirty())it=renderers9.erase(it);else ++it;}else ++it;}
void ForgetGameFps9(IDirect3DDevice9* device){for(auto it=renderers9.begin();it!=renderers9.end();)if(it->second->owner==device){it->second->Forget();it=renderers9.erase(it);}else ++it;}
}
