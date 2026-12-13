#include "LegacyFpsOverlay.h"
#include "GameFpsMailbox.h"
#include "GameFpsPixels.h"
#include "D3D8Abi.h"
#include <vector>
#include <algorithm>
namespace legacy {namespace {
struct Surface8 {void* value{};~Surface8(){dx8::Release(value);}void Reset(){dx8::Release(value);value=nullptr;}};
struct Backup8 {std::shared_ptr<Surface8> clean;UINT width{},height{};POINT origin{};bool dirty{};};
struct Renderer8 {
    gamefps::Mailbox mail;HWND window{};void* device{};dx8::PresentParameters parameters{};Surface8 paint;std::vector<Backup8> backups;UINT width{},height{};int format{};bool rotates{},stopping{},forgotten{};
    bool Dirty()const{for(const auto& b:backups)if(b.dirty)return true;return false;}
    void Forget(){forgotten=true;backups.clear();paint.Reset();mail.Close();}
    void Restore(HRESULT result){if(forgotten||backups.empty())return;if(rotates&&result==S_OK)std::rotate(backups.begin(),backups.begin()+1,backups.end());auto& b=backups.front();if(!b.dirty)return;Surface8 back;if(FAILED(dx8::Call(device,16,UINT(0),int(0),&back.value)))return;dx8::SurfaceDesc desc{};if(FAILED(dx8::Call(back.value,8,&desc))||desc.width!=width||desc.height!=height||desc.format!=format){b.dirty=false;return;}RECT rect{0,0,LONG(b.width),LONG(b.height)};if(SUCCEEDED(dx8::Call(device,28,b.clean->value,&rect,UINT(1),back.value,&b.origin)))b.dirty=false;}
    bool Draw(void* back){auto pixel=gamefps::PixelFormat::D3D(format);if(!pixel.bytes)return false;UINT left=UINT((width>mail.width?width-mail.width:0)*mail.x+.5f),top=UINT((height>mail.height?height-mail.height:0)*mail.y+.5f),w=(std::min)(mail.width,width-left),h=(std::min)(mail.height,height-top);auto& b=backups.front();
        dx8::SurfaceDesc scratch{};if(paint.value)dx8::Call(paint.value,8,&scratch);if(!paint.value||scratch.width!=w||scratch.height!=h){paint.Reset();if(FAILED(dx8::Call(device,27,w,h,format,&paint.value)))return false;}
        if(!b.clean||b.width!=w||b.height!=h){b.clean=std::make_shared<Surface8>();if(FAILED(dx8::Call(device,27,w,h,format,&b.clean->value)))return false;b.width=w;b.height=h;}
        RECT rect{LONG(left),LONG(top),LONG(left+w),LONG(top+h)};POINT zero{};if(FAILED(dx8::Call(device,28,back,&rect,UINT(1),b.clean->value,&zero)))return false;dx8::LockedRect source{},target{};if(FAILED(dx8::Call(b.clean->value,9,&source,static_cast<const RECT*>(nullptr),DWORD(0x10))))return false;
        HRESULT hr=dx8::Call(paint.value,9,&target,static_cast<const RECT*>(nullptr),DWORD(0));if(FAILED(hr)){dx8::Call(b.clean->value,10);return false;}for(UINT y=0;y<h;++y)memcpy(static_cast<BYTE*>(target.pixels)+ptrdiff_t(y)*target.pitch,static_cast<BYTE*>(source.pixels)+ptrdiff_t(y)*source.pitch,w*pixel.bytes);pixel.Composite(target.pixels,target.pitch,w,h,mail.pixels.data(),mail.width*4,mail.opacity/100.f);dx8::Call(paint.value,10);dx8::Call(b.clean->value,10);b.origin={LONG(left),LONG(top)};RECT full{0,0,LONG(w),LONG(h)};if(FAILED(dx8::Call(device,28,paint.value,&full,UINT(1),back,&b.origin)))return false;
        b.dirty=true;mail.Status(1);InterlockedIncrement64(&mail.header->drawn);InterlockedExchange64(&mail.header->lastDraw,GetTickCount64());return true;
    }
};
constexpr GUID ParametersKey8{0x1d9b609a,0x922c,0x43f2,{0x95,0x34,0xb8,0xe6,0x7d,0xfe,0xf5,0x28}};std::map<void*,std::shared_ptr<Renderer8>>& renderers8=*new std::map<void*,std::shared_ptr<Renderer8>>;
struct Pass8:FpsOverlayPass {std::shared_ptr<Renderer8> r;bool done{};~Pass8(){Restore();}void Restore()noexcept override{Presented(S_OK);}void Presented(HRESULT result)noexcept override{if(done)return;done=true;try{r->Restore(result);}catch(...){}}};
}
void RememberGameFps8(void* device,const dx8::PresentParameters& parameters){for(UINT index=0;index<(std::min)(UINT(16),parameters.count);++index){Surface8 back;if(SUCCEEDED(dx8::Call(device,16,index,int(0),&back.value)))dx8::Call(back.value,4,&ParametersKey8,&parameters,DWORD(sizeof(parameters)),DWORD(0));}}
void ForgetGameFps8(void* device){auto it=renderers8.find(device);if(it!=renderers8.end()){it->second->Forget();renderers8.erase(it);}}
std::unique_ptr<FpsOverlayPass> DrawGameFps8(void* device,HWND window,bool allow)noexcept{try{
    if(!window){dx8::CreationParameters creation{};if(FAILED(dx8::Call(device,9,&creation)))return {};window=creation.window;}auto it=renderers8.find(device);bool requested=Requested(window);if(it==renderers8.end()){if(!requested)return {};auto r=std::make_shared<Renderer8>();r->device=device;r->window=window;it=renderers8.emplace(device,r).first;}auto r=it->second;bool active=requested&&r->mail.Read(window);if(!active&&!r->Dirty()){if(r->stopping)renderers8.erase(it);return {};}
    Surface8 back;if(FAILED(dx8::Call(device,16,UINT(0),int(0),&back.value)))return {};dx8::PresentParameters parameters{};DWORD bytes=sizeof(parameters);if(SUCCEEDED(dx8::Call(back.value,5,&ParametersKey8,&parameters,&bytes))&&bytes==sizeof(parameters))r->parameters=parameters;else if(r->backups.empty()){r->mail.Status(-12);return {};}dx8::SurfaceDesc desc{};if(FAILED(dx8::Call(back.value,8,&desc))||desc.multisample){r->mail.Status(-4);return {};}
    if(r->parameters.swapEffect!=1&&r->parameters.swapEffect!=3){r->mail.Status(-4);return {};}bool rotates=false;UINT count=rotates?r->parameters.count+1:1;if(r->width!=desc.width||r->height!=desc.height||r->format!=desc.format||r->backups.size()!=count){r->backups.clear();r->backups.resize(count);r->paint.Reset();r->width=desc.width;r->height=desc.height;r->format=desc.format;r->rotates=rotates;}
    auto pass=std::make_unique<Pass8>();pass->r=r;if(active){r->stopping=false;r->mail.header->effect=r->parameters.swapEffect;r->mail.header->fullscreen=!r->parameters.windowed;if(!allow)r->mail.Status(-8);else if(!r->Draw(back.value))r->mail.Status(-6);}return pass;
}catch(...){return {};}}
void StopGameFps8(HWND window){for(auto it=renderers8.begin();it!=renderers8.end();)if(it->second->window==window){it->second->stopping=true;it->second->mail.Close();if(!it->second->Dirty())it=renderers8.erase(it);else ++it;}else ++it;}
}
