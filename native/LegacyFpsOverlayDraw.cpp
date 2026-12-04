#include "LegacyFpsOverlay.h"
#include "GameFpsMailbox.h"
#include "GameFpsPixels.h"
#include "DirectDrawRectUnlock.h"
#include <ddraw.h>
#include <vector>
#include <algorithm>
#include <atomic>
namespace legacy {namespace {
struct DrawBackup {std::vector<BYTE> pixels;RECT rect{};UINT bytes{};bool dirty{};};
struct DrawRenderer {
    gamefps::Mailbox mail;HWND window{};UINT64 serial{};UINT width{},height{},count{};DDPIXELFORMAT format{};std::vector<DrawBackup> backups;bool stopping{};
    bool Dirty()const{for(const auto& b:backups)if(b.dirty)return true;return false;}
    bool Draw(IDirectDrawSurface7* back,IDirectDrawSurface7* primary){UINT left=UINT((width>mail.width?width-mail.width:0)*mail.x+.5f),top=UINT((height>mail.height?height-mail.height:0)*mail.y+.5f),w=(std::min)(mail.width,width-left),h=(std::min)(mail.height,height-top);auto& b=backups.front();RECT rect{LONG(left),LONG(top),LONG(left+w),LONG(top+h)};DDSURFACEDESC2 locked{};locked.dwSize=sizeof(locked);HRESULT hr=back->Lock(&rect,&locked,DDLOCK_WAIT|DDLOCK_NOSYSLOCK,nullptr);if(FAILED(hr))return false;
        DirectDrawRectUnlock unlock{back,rect};const auto& f=locked.ddpfPixelFormat;UINT bytes=f.dwRGBBitCount/8;bool indexed=(f.dwFlags&DDPF_PALETTEINDEXED8)!=0;if((!indexed&&!(f.dwFlags&DDPF_RGB))||(!indexed&&bytes!=2&&bytes!=3&&bytes!=4)||(indexed&&bytes!=1)||!locked.lpSurface||!locked.lPitch)return false;
        PALETTEENTRY palette[256]{};if(indexed){ComPtr<IDirectDrawPalette> p;if(FAILED(back->GetPalette(&p)))primary->GetPalette(&p);if(!p||FAILED(p->GetEntries(0,0,256,palette)))return false;}
        b.pixels.resize(size_t(w)*h*bytes);b.rect=rect;b.bytes=bytes;for(UINT y=0;y<h;++y)memcpy(b.pixels.data()+size_t(y)*w*bytes,static_cast<BYTE*>(locked.lpSurface)+ptrdiff_t(y)*locked.lPitch,w*bytes);
        gamefps::PixelFormat pixel{bytes,f.dwRBitMask,f.dwGBitMask,f.dwBBitMask};for(UINT y=0;y<h;++y)for(UINT x=0;x<w;++x){auto* dst=static_cast<BYTE*>(locked.lpSurface)+ptrdiff_t(y)*locked.lPitch+x*bytes;auto* src=mail.pixels.data()+(size_t(y)*mail.width+x)*4;if(!src[3]||!mail.opacity)continue;
            if(!indexed){UINT value{};memcpy(&value,dst,bytes);value=pixel.Blend(value,src,mail.opacity/100.f);memcpy(dst,&value,bytes);}else{const auto& base=palette[*dst];float alpha=src[3]*mail.opacity/(255.f*100.f);float r=base.peRed*(1-alpha)+src[2]*alpha,g=base.peGreen*(1-alpha)+src[1]*alpha,blue=base.peBlue*(1-alpha)+src[0]*alpha;float best=1e20f;BYTE chosen=*dst;for(UINT i=0;i<256;++i){float dr=palette[i].peRed-r,dg=palette[i].peGreen-g,db=palette[i].peBlue-blue,d=dr*dr+dg*dg+db*db;if(d<best){best=d;chosen=BYTE(i);}}*dst=chosen;}}
        b.dirty=true;if(FAILED(unlock.Release()))return false;
        mail.Status(1);InterlockedIncrement64(&mail.header->drawn);InterlockedExchange64(&mail.header->lastDraw,GetTickCount64());return true;
    }
    void RestoreTo(IDirectDrawSurface7* surface,DrawBackup& b){
        if(!b.dirty)return;
        DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);
        if(FAILED(surface->GetSurfaceDesc(&desc))||desc.dwWidth!=width||desc.dwHeight!=height||desc.ddpfPixelFormat.dwRGBBitCount!=format.dwRGBBitCount){b.dirty=false;return;}
        DDSURFACEDESC2 locked{};locked.dwSize=sizeof(locked);
        if(FAILED(surface->Lock(&b.rect,&locked,DDLOCK_WAIT|DDLOCK_NOSYSLOCK,nullptr)))return;
        DirectDrawRectUnlock unlock{surface,b.rect};
        if(!locked.lpSurface||!locked.lPitch)return;
        UINT w=b.rect.right-b.rect.left,h=b.rect.bottom-b.rect.top;
        for(UINT y=0;y<h;++y)memcpy(static_cast<BYTE*>(locked.lpSurface)+ptrdiff_t(y)*locked.lPitch,b.pixels.data()+size_t(y)*w*b.bytes,w*b.bytes);
        if(SUCCEEDED(unlock.Release()))b.dirty=false;
    }
    void Restore(IDirectDrawSurface7* primary,HRESULT result){if(backups.empty())return;if(result==DD_OK)std::rotate(backups.begin(),backups.begin()+1,backups.end());auto& b=backups.front();if(!b.dirty)return;ComPtr<IDirectDrawSurface7> back;DDSCAPS2 caps{};caps.dwCaps=DDSCAPS_BACKBUFFER;if(SUCCEEDED(primary->GetAttachedSurface(&caps,&back)))RestoreTo(back.Get(),b);}
    void RestoreFront(IDirectDrawSurface7* primary){if(backups.empty()||!backups.back().dirty)return;RestoreTo(primary,backups.back());mail.Status(-8);}
};
constexpr GUID Key{0x2f19bcd9,0x8c81,0x4a17,{0x92,0x19,0xb7,0x3b,0xef,0x26,0x49,0x54}};std::atomic<UINT64> serials{1};std::map<IDirectDrawSurface7*,std::shared_ptr<DrawRenderer>>& renderers=*new std::map<IDirectDrawSurface7*,std::shared_ptr<DrawRenderer>>;
struct DrawPass:FpsOverlayPass {std::shared_ptr<DrawRenderer> r;ComPtr<IDirectDrawSurface7> primary;bool done{};~DrawPass(){Restore();}void Restore()noexcept override{Presented(DD_OK);}void Presented(HRESULT hr)noexcept override{if(done)return;done=true;try{r->Restore(primary.Get(),hr);}catch(...){}}};
}
void RestoreGameFpsDrawFront(IDirectDrawSurface7* primary){if(GameFpsDrawActive(primary)){auto it=renderers.find(primary);if(it!=renderers.end())it->second->RestoreFront(primary);}}
void ForgetGameFpsDraw(IDirectDrawSurface7* primary){renderers.erase(primary);}
bool GameFpsDrawActive(IDirectDrawSurface7* primary){auto it=renderers.find(primary);if(it!=renderers.end()){UINT64 serial{};DWORD bytes=sizeof(serial);if(FAILED(primary->GetPrivateData(Key,&serial,&bytes))||serial!=it->second->serial){renderers.erase(it);return false;}}return it!=renderers.end()&&!it->second->backups.empty()&&it->second->backups.back().dirty;}
std::unique_ptr<FpsOverlayPass> DrawGameFpsDraw(IDirectDrawSurface7* primary,HWND window,bool allow)noexcept{try{
    auto it=renderers.find(primary);if(it!=renderers.end()){UINT64 serial{};DWORD bytes=sizeof(serial);if(FAILED(primary->GetPrivateData(Key,&serial,&bytes))||serial!=it->second->serial){renderers.erase(it);it=renderers.end();}}
    if(it==renderers.end()){if(!window||!Requested(window))return {};auto r=std::make_shared<DrawRenderer>();r->window=window;r->serial=serials.fetch_add(1);HRESULT tag=primary->SetPrivateData(Key,&r->serial,sizeof(r->serial),0);if(FAILED(tag)){r->mail.Read(window);r->mail.Status(-13,tag);return {};}it=renderers.emplace(primary,r).first;}auto r=it->second;bool active=Requested(r->window)&&r->mail.Read(r->window);if(!active&&!r->Dirty()){if(r->stopping)renderers.erase(it);return {};}
    DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);if(FAILED(primary->GetSurfaceDesc(&desc))||!(desc.ddsCaps.dwCaps&DDSCAPS_FLIP)||!(desc.ddsCaps.dwCaps&DDSCAPS_PRIMARYSURFACE)||!desc.dwBackBufferCount||desc.dwBackBufferCount>16||(desc.ddpfPixelFormat.dwFlags&DDPF_PALETTEINDEXED8)){r->mail.Status(-4);return {};}
    UINT count=desc.dwBackBufferCount+1;if(r->width!=desc.dwWidth||r->height!=desc.dwHeight||r->count!=count||memcmp(&r->format,&desc.ddpfPixelFormat,sizeof(r->format))){r->backups.clear();r->backups.resize(count);r->width=desc.dwWidth;r->height=desc.dwHeight;r->count=count;r->format=desc.ddpfPixelFormat;}
    auto pass=std::make_unique<DrawPass>();pass->r=r;pass->primary=primary;if(active){r->stopping=false;r->mail.header->effect=2;r->mail.header->fullscreen=1;if(!allow)r->mail.Status(-8);else{ComPtr<IDirectDrawSurface7> back;DDSCAPS2 caps{};caps.dwCaps=DDSCAPS_BACKBUFFER;if(FAILED(primary->GetAttachedSurface(&caps,&back))||!r->Draw(back.Get(),primary))r->mail.Status(-6);}}return pass;
}catch(...){return {};}}
void StopGameFpsDraw(HWND window){for(auto it=renderers.begin();it!=renderers.end();)if(it->second->window==window){it->second->stopping=true;it->second->mail.Close();if(!it->second->Dirty())it=renderers.erase(it);else ++it;}else ++it;}
}
