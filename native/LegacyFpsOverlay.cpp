#include "LegacyFpsOverlay.h"
#include "GameFpsMailbox.h"
#include "GameFpsShader.h"
#include <d3d11_1.h>
#include <dxgi1_4.h>
#include <d3dcompiler.h>
#include <vector>
#include <algorithm>
#include <atomic>
namespace legacy {namespace {
using gamefps::Mailbox;
const char* shader=gamefps::Shader;
struct Backup {ComPtr<ID3D11Texture2D> clean;UINT left{},top{},width{},height{};D3D11_TEXTURE2D_DESC desc{};bool dirty{},full{};};
struct Renderer {
    Mailbox mail;ComPtr<ID3D11Device> device;ComPtr<ID3D11DeviceContext> context;ComPtr<ID3D11DeviceContext1> context1;ComPtr<ID3DDeviceContextState> state;
    ComPtr<ID3D11VertexShader> vs;ComPtr<ID3D11PixelShader> ps;ComPtr<ID3D11Buffer> constants;ComPtr<ID3D11SamplerState> sampler;ComPtr<ID3D11BlendState> blend,opaque;ComPtr<ID3D11RasterizerState> raster;
    ComPtr<ID3D11Texture2D> image;ComPtr<ID3D11ShaderResourceView> srv;UINT imageW{},imageH{};UINT64 uploaded{},uploadedGeneration{};bool ready{},stopping{},flip{};
    UINT64 bufferGeneration{};UINT bufferW{},bufferH{},sampleCount{},bufferCount{};DXGI_FORMAT bufferFormat{};std::vector<Backup> backups;
    bool Dirty()const{for(const auto& b:backups)if(b.dirty)return true;return false;}
    bool Initialize(ID3D11Device* d){
        if(device.Get()==d&&ready)return true;ready=false;
        if(device.Get()!=d){vs.Reset();ps.Reset();constants.Reset();sampler.Reset();blend.Reset();opaque.Reset();raster.Reset();image.Reset();srv.Reset();backups.clear();state.Reset();uploaded=0;}
        device=d;d->GetImmediateContext(&context);if(FAILED(context.As(&context1)))return false;
        ComPtr<ID3D11Device1> device1;if(FAILED(device.As(&device1)))return false;D3D_FEATURE_LEVEL level=d->GetFeatureLevel(),chosen;
        if(FAILED(device1->CreateDeviceContextState(0,&level,1,D3D11_SDK_VERSION,__uuidof(ID3D11Device),&chosen,&state)))return false;
        ComPtr<ID3DBlob> vertex,pixel,errors;HRESULT hr=D3DCompile(shader,strlen(shader),nullptr,nullptr,nullptr,"VS","vs_4_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,&vertex,&errors);
        if(FAILED(hr))return false;hr=D3DCompile(shader,strlen(shader),nullptr,nullptr,nullptr,"PS","ps_4_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,&pixel,&errors);if(FAILED(hr))return false;
        if(FAILED(d->CreateVertexShader(vertex->GetBufferPointer(),vertex->GetBufferSize(),nullptr,&vs))||FAILED(d->CreatePixelShader(pixel->GetBufferPointer(),pixel->GetBufferSize(),nullptr,&ps)))return false;
        D3D11_BUFFER_DESC cb{};cb.ByteWidth=32;cb.Usage=D3D11_USAGE_DEFAULT;cb.BindFlags=D3D11_BIND_CONSTANT_BUFFER;if(FAILED(d->CreateBuffer(&cb,nullptr,&constants)))return false;
        D3D11_SAMPLER_DESC sd{};sd.Filter=D3D11_FILTER_MIN_MAG_MIP_POINT;sd.AddressU=sd.AddressV=sd.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;sd.MaxLOD=D3D11_FLOAT32_MAX;if(FAILED(d->CreateSamplerState(&sd,&sampler)))return false;
        D3D11_BLEND_DESC bd{};auto& rt=bd.RenderTarget[0];rt.BlendEnable=TRUE;rt.SrcBlend=D3D11_BLEND_SRC_ALPHA;rt.DestBlend=D3D11_BLEND_INV_SRC_ALPHA;rt.BlendOp=D3D11_BLEND_OP_ADD;rt.SrcBlendAlpha=D3D11_BLEND_ONE;rt.DestBlendAlpha=D3D11_BLEND_ZERO;rt.BlendOpAlpha=D3D11_BLEND_OP_ADD;rt.RenderTargetWriteMask=7;if(FAILED(d->CreateBlendState(&bd,&blend)))return false;
        bd.RenderTarget[0].BlendEnable=FALSE;if(FAILED(d->CreateBlendState(&bd,&opaque)))return false;D3D11_RASTERIZER_DESC rd{};rd.FillMode=D3D11_FILL_SOLID;rd.CullMode=D3D11_CULL_NONE;rd.DepthClipEnable=TRUE;return ready=SUCCEEDED(d->CreateRasterizerState(&rd,&raster));
    }
    void Configure(const D3D11_TEXTURE2D_DESC& desc,UINT count,bool isFlip){
        if(bufferW!=desc.Width||bufferH!=desc.Height||bufferFormat!=desc.Format||sampleCount!=desc.SampleDesc.Count||bufferCount!=count||flip!=isFlip){
            backups.clear();backups.resize(count);bufferW=desc.Width;bufferH=desc.Height;bufferFormat=desc.Format;sampleCount=desc.SampleDesc.Count;bufferCount=count;flip=isFlip;}
    }
    bool Upload(){
        if(!image||imageW!=mail.width||imageH!=mail.height){image.Reset();srv.Reset();D3D11_TEXTURE2D_DESC td{};td.Width=mail.width;td.Height=mail.height;td.MipLevels=td.ArraySize=1;td.Format=DXGI_FORMAT_B8G8R8A8_UNORM;td.SampleDesc.Count=1;td.Usage=D3D11_USAGE_DEFAULT;td.BindFlags=D3D11_BIND_SHADER_RESOURCE;
            if(FAILED(device->CreateTexture2D(&td,nullptr,&image))||FAILED(device->CreateShaderResourceView(image.Get(),nullptr,&srv)))return false;imageW=mail.width;imageH=mail.height;uploaded=0;}
        if(uploaded!=mail.sequence||uploadedGeneration!=mail.generation){context->UpdateSubresource(image.Get(),0,nullptr,mail.pixels.data(),mail.width*4,0);uploaded=mail.sequence;uploadedGeneration=mail.generation;}return true;
    }
    void Restore(IDXGISwapChain* swap,HRESULT result)noexcept{
        if(backups.empty())return;
        // D3D11's logical buffer identities rotate after a successful Flip Present.
        // Restore only the newly writable buffer, never the displayed front buffer.
        if(flip&&result==S_OK)std::rotate(backups.begin(),backups.begin()+1,backups.end());
        auto& b=backups.front();if(!b.dirty)return;ComPtr<ID3D11Texture2D> target;if(FAILED(swap->GetBuffer(0,IID_PPV_ARGS(&target))))return;
        D3D11_TEXTURE2D_DESC desc{};target->GetDesc(&desc);if(desc.Width!=bufferW||desc.Height!=bufferH||desc.Format!=bufferFormat){b.dirty=false;return;}
        if(b.full)context->CopyResource(target.Get(),b.clean.Get());else{D3D11_BOX box{0,0,0,b.width,b.height,1};context->CopySubresourceRegion(target.Get(),0,b.left,b.top,0,b.clean.Get(),0,&box);}b.dirty=false;
    }
};
struct Pass:FpsOverlayPass{std::shared_ptr<Renderer> renderer;ComPtr<IDXGISwapChain> swap;bool done{};Pass(std::shared_ptr<Renderer> r,IDXGISwapChain* s):renderer(std::move(r)),swap(s){}~Pass(){Restore();}void Restore()noexcept override{Presented(S_OK);}void Presented(HRESULT result)noexcept override{if(done)return;done=true;renderer->Restore(swap.Get(),result);}};
struct Entry {HWND window{};UINT64 serial{};std::shared_ptr<Renderer> renderer;};std::map<IDXGISwapChain*,Entry>& renderers=*new std::map<IDXGISwapChain*,Entry>;
constexpr GUID BufferKey{0xf35029bb,0x3513,0x4f89,{0xae,0xd9,0x6b,0x62,0x5a,0x38,0x75,0x0f}};
constexpr GUID RendererKey{0x0fb35194,0xe6c8,0x433f,{0x83,0x33,0xf9,0xaf,0xda,0x53,0xb4,0x92}};std::atomic<UINT64> serials{1};
}
std::unique_ptr<FpsOverlayPass> DrawGameFps(IDXGISwapChain* swap,UINT flags,bool allowDraw)noexcept{
    try{
        if(flags&DXGI_PRESENT_TEST)return {};ComPtr<ID3D11Device> nativeDevice;if(FAILED(swap->GetDevice(IID_PPV_ARGS(&nativeDevice)))||nativeDevice->GetFeatureLevel()<D3D_FEATURE_LEVEL_11_0)return DrawGameFps10(swap,flags,allowDraw);DXGI_SWAP_CHAIN_DESC desc{};if(FAILED(swap->GetDesc(&desc)))return {};
        bool requested=Requested(desc.OutputWindow)||RequestedHdr(desc.OutputWindow);auto it=renderers.find(swap);if(!requested&&it==renderers.end())return {};
        if(it!=renderers.end()){UINT bytes=sizeof(UINT64);UINT64 serial{};if(FAILED(swap->GetPrivateData(RendererKey,&bytes,&serial))||serial!=it->second.serial){renderers.erase(it);it=renderers.end();}}
        if(it==renderers.end()){Entry entry;entry.window=desc.OutputWindow;entry.serial=serials.fetch_add(1);if(FAILED(swap->SetPrivateData(RendererKey,sizeof(entry.serial),&entry.serial)))return {};entry.renderer=std::make_shared<Renderer>();it=renderers.emplace(swap,std::move(entry)).first;}
        auto& r=*it->second.renderer;
        bool active=requested&&r.mail.Read(desc.OutputWindow);if(active){r.stopping=false;BOOL fullscreen=FALSE;swap->GetFullscreenState(&fullscreen,nullptr);r.mail.header->effect=desc.SwapEffect;r.mail.header->fullscreen=fullscreen;}
        if(!active&&!r.Dirty()){if(r.stopping)renderers.erase(it);return {};}
        bool flip=desc.SwapEffect==DXGI_SWAP_EFFECT_FLIP_DISCARD||desc.SwapEffect==DXGI_SWAP_EFFECT_FLIP_SEQUENTIAL;
        if(!flip&&desc.SwapEffect!=DXGI_SWAP_EFFECT_DISCARD&&desc.SwapEffect!=DXGI_SWAP_EFFECT_SEQUENTIAL){r.mail.Status(-2);return {};}
        ComPtr<ID3D11Texture2D> back;ComPtr<ID3D11Device> d;if(FAILED(swap->GetBuffer(0,IID_PPV_ARGS(&back)))||FAILED(swap->GetDevice(IID_PPV_ARGS(&d)))||d->GetFeatureLevel()<D3D_FEATURE_LEVEL_11_0){r.mail.Status(-3);return {};}
        D3D11_TEXTURE2D_DESC td{};back->GetDesc(&td);
        DXGI_COLOR_SPACE_TYPE space{};bool knownSpace=ObservedColorSpace(swap,space);int colorMode=knownSpace&&space==DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020?3:knownSpace&&space==DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709?2:0;
        bool srgb=td.Format==DXGI_FORMAT_B8G8R8A8_UNORM_SRGB||td.Format==DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
        if(srgb)colorMode=1;if((td.Format==DXGI_FORMAT_R16G16B16A16_FLOAT&&colorMode!=2)||(colorMode==3&&(td.Format!=DXGI_FORMAT_R10G10B10A2_UNORM||td.SampleDesc.Count!=1))||(colorMode==2&&td.Format!=DXGI_FORMAT_R16G16B16A16_FLOAT)){r.mail.Status(-4);return {};}
        if(!(td.Format==DXGI_FORMAT_R16G16B16A16_FLOAT||srgb||td.Format==DXGI_FORMAT_B8G8R8A8_UNORM||td.Format==DXGI_FORMAT_B8G8R8X8_UNORM||td.Format==DXGI_FORMAT_R8G8B8A8_UNORM||td.Format==DXGI_FORMAT_R10G10B10A2_UNORM)){r.mail.Status(-4);return {};}
        if(!r.Initialize(d.Get())){r.mail.Status(-5);return {};}
        UINT64 generation{};UINT generationBytes=sizeof(generation);if(FAILED(back->GetPrivateData(BufferKey,&generationBytes,&generation))||generation!=r.bufferGeneration){r.backups.clear();r.bufferW=0;r.bufferGeneration=serials.fetch_add(1);if(FAILED(back->SetPrivateData(BufferKey,sizeof(r.bufferGeneration),&r.bufferGeneration)))return {};}
        bool rotates=flip||desc.SwapEffect==DXGI_SWAP_EFFECT_SEQUENTIAL;r.Configure(td,rotates?desc.BufferCount:1,rotates);auto pass=std::make_unique<Pass>(it->second.renderer,swap);
        if(!active||!allowDraw){if(active)r.mail.Status(-8);return pass;}
        if(!r.Upload()){r.mail.Status(-5);return pass;}
        UINT left=UINT((td.Width>r.mail.width?td.Width-r.mail.width:0)*r.mail.x+.5f),top=UINT((td.Height>r.mail.height?td.Height-r.mail.height:0)*r.mail.y+.5f);
        UINT width=(std::min)(r.mail.width,td.Width-left),height=(std::min)(r.mail.height,td.Height-top);auto& b=r.backups.front();bool full=td.SampleDesc.Count>1;
        UINT copyW=full?td.Width:width,copyH=full?td.Height:height;
        if(!b.clean||b.width!=copyW||b.height!=copyH||b.desc.SampleDesc.Count!=td.SampleDesc.Count||b.desc.Format!=td.Format||((b.desc.BindFlags&D3D11_BIND_SHADER_RESOURCE)!=0)!=(colorMode==3)){b.clean.Reset();auto copy=td;copy.Width=copyW;copy.Height=copyH;copy.Usage=D3D11_USAGE_DEFAULT;copy.BindFlags=colorMode==3?D3D11_BIND_SHADER_RESOURCE:0;copy.CPUAccessFlags=copy.MiscFlags=0;copy.MipLevels=copy.ArraySize=1;
            if(full)copy.BindFlags=D3D11_BIND_RENDER_TARGET;
            if(FAILED(d->CreateTexture2D(&copy,nullptr,&b.clean))){r.mail.Status(-6);return pass;}b.desc=copy;b.width=copyW;b.height=copyH;}
        b.left=left;b.top=top;b.full=full;
        if(full)r.context->CopyResource(b.clean.Get(),back.Get());else{D3D11_BOX box{left,top,0,left+width,top+height,1};r.context->CopySubresourceRegion(b.clean.Get(),0,0,0,0,back.Get(),0,&box);}
        ComPtr<ID3D11ShaderResourceView> background;if(colorMode==3&&FAILED(d->CreateShaderResourceView(b.clean.Get(),nullptr,&background))){r.mail.Status(-6);return pass;}
        ComPtr<ID3D11RenderTargetView> target;HRESULT hr=d->CreateRenderTargetView(back.Get(),nullptr,&target);if(FAILED(hr)){r.mail.Status(-7,hr);return pass;}
        ComPtr<ID3DDeviceContextState> previous;r.context1->SwapDeviceContextState(r.state.Get(),&previous);
        struct RestoreState{Renderer& r;ComPtr<ID3DDeviceContextState>& previous;~RestoreState(){r.context->OMSetRenderTargets(0,nullptr,nullptr);ID3D11ShaderResourceView* empty[2]{};r.context->PSSetShaderResources(0,2,empty);r.context1->SwapDeviceContextState(previous.Get(),&r.state);}} restore{r,previous};
        float values[8]={2.f*left/td.Width-1,1-2.f*top/td.Height,2.f*r.mail.width/td.Width,-2.f*r.mail.height/td.Height,r.mail.opacity/100.f,float(colorMode),float(left),float(top)};r.context->UpdateSubresource(r.constants.Get(),0,nullptr,values,0,0);
        ID3D11RenderTargetView* targets=target.Get();r.context->OMSetRenderTargets(1,&targets,nullptr);float factors[4]={};r.context->OMSetBlendState(colorMode==3?r.opaque.Get():r.blend.Get(),factors,0xffffffff);
        D3D11_VIEWPORT viewport{0,0,float(td.Width),float(td.Height),0,1};r.context->RSSetViewports(1,&viewport);r.context->RSSetState(r.raster.Get());
        r.context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);r.context->IASetInputLayout(nullptr);r.context->VSSetShader(r.vs.Get(),nullptr,0);r.context->PSSetShader(r.ps.Get(),nullptr,0);
        ID3D11Buffer* cb=r.constants.Get();r.context->VSSetConstantBuffers(0,1,&cb);r.context->PSSetConstantBuffers(0,1,&cb);ID3D11ShaderResourceView* textures[2]={r.srv.Get(),background.Get()};r.context->PSSetShaderResources(0,2,textures);ID3D11SamplerState* sample=r.sampler.Get();r.context->PSSetSamplers(0,1,&sample);r.context->Draw(6,0);b.dirty=true;
        r.mail.Status(1);InterlockedIncrement64(&r.mail.header->drawn);InterlockedExchange64(&r.mail.header->lastDraw,GetTickCount64());return pass;
    }catch(...){return {};}
}
void StopGameFps(HWND window){StopGameFps10(window);for(auto it=renderers.begin();it!=renderers.end();)if(it->second.window==window){it->second.renderer->stopping=true;it->second.renderer->mail.Close();if(!it->second.renderer->Dirty())it=renderers.erase(it);else ++it;}else ++it;}
}
