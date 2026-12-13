#include "LegacyCapture.h"
#include <d3d11.h>
#include "LegacyContextProtection.h"
#include "LegacyFpsOverlay.h"
#include <d3d10_1.h>
#include <dxgi1_4.h>
#include <array>
#include <algorithm>
#include <condition_variable>
#include <thread>
namespace legacy {
static HANDLE dxgiDiagnosticMap{};static volatile LONG64* dxgiDiagnostic{};
void OpenDxgiDiagnostic(){
    if(dxgiDiagnostic)return;auto name=L"Local\\SnapRec.DxgiDiagnostic."+std::to_wstring(GetCurrentProcessId());
    dxgiDiagnosticMap=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,128,name.c_str());
    if(dxgiDiagnosticMap)dxgiDiagnostic=static_cast<volatile LONG64*>(MapViewOfFile(dxgiDiagnosticMap,FILE_MAP_ALL_ACCESS,0,0,128));
    if(dxgiDiagnostic){InterlockedExchange64(dxgiDiagnostic,0x4447584931ll);InterlockedExchange64(dxgiDiagnostic+1,1);}
}
void DxgiStage(LONG64 stage,HRESULT hr=S_OK){if(dxgiDiagnostic){InterlockedExchange64(dxgiDiagnostic+1,stage);InterlockedExchange64(dxgiDiagnostic+4,hr);}}
void RecordDxgiPublish(){if(dxgiDiagnostic){InterlockedIncrement64(dxgiDiagnostic+7);DxgiStage(12);}}

struct DxgiCopy {
    Output output;
    DXGI_COLOR_SPACE_TYPE color=DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709;
    ComPtr<ID3D11Device> d11; ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D10Device> d10;
    std::array<ComPtr<ID3D11Texture2D>,3> read11;
    std::array<ComPtr<ID3D10Texture2D>,3> read10;
    ComPtr<ID3D11Texture2D> resolve11; ComPtr<ID3D10Texture2D> resolve10;
    std::array<bool,3> pending{};std::array<std::int64_t,3> capturedAt{};DXGI_FORMAT format{};
    std::array<std::uint64_t,3> submitted{};
    std::uint64_t nextSubmission=0,lastPublished=0;
    std::array<PublicationContext,3> origins{};
    ContextProtection protection;
    std::mutex slotsGate,publishGate;
    std::condition_variable work;
    HANDLE idle{};
    unsigned reading=3;
    bool workerStarted{},stopping{},submitting{},invalid{};
    ~DxgiCopy(){if(idle)CloseHandle(idle);}
    void Invalidate(unsigned reason){
        {std::lock_guard<std::mutex> lock(slotsGate);stopping=true;}
        work.notify_one();
        {std::lock_guard<std::mutex> lock(publishGate);invalid=true;output.Invalidate(reason);}
        if(idle)SetEvent(idle);
    }
    bool Pending()const{return std::any_of(pending.begin(),pending.end(),[](bool value){return value;});}
    bool Publish(unsigned i,const void* pixels,int pitch){
        if(submitted[i]<=lastPublished)return true;
        std::lock_guard<std::mutex> lock(publishGate);
        if(invalid)return true;
        auto saved=publication;publication=origins[i];
        auto sequence=output.data->sequence;
        bool rgba=format==DXGI_FORMAT_R8G8B8A8_UNORM||format==DXGI_FORMAT_R8G8B8A8_UNORM_SRGB;
        output.Publish(pixels,pitch,rgba,format==DXGI_FORMAT_R10G10B10A2_UNORM?30:32,false,capturedAt[i]);
        publication=saved;
        if(output.data->sequence==sequence)return false;
        lastPublished=submitted[i];return true;
    }
    bool Retire(unsigned i){
        if(d11){
            D3D11_MAPPED_SUBRESOURCE mapped{};
            HRESULT hr=context->Map(read11[i].Get(),0,D3D11_MAP_READ,D3D11_MAP_FLAG_DO_NOT_WAIT,&mapped);
            if(FAILED(hr))return hr!=DXGI_ERROR_WAS_STILL_DRAWING;
            bool delivered=Publish(i,mapped.pData,mapped.RowPitch);context->Unmap(read11[i].Get(),0);return delivered;
        }
        D3D10_MAPPED_TEXTURE2D mapped{};
        HRESULT hr=read10[i]->Map(0,D3D10_MAP_READ,D3D10_MAP_FLAG_DO_NOT_WAIT,&mapped);
        if(FAILED(hr))return hr!=DXGI_ERROR_WAS_STILL_DRAWING;
        bool delivered=Publish(i,mapped.pData,mapped.RowPitch);read10[i]->Unmap(0);return delivered;
    }
    void RetireReady(std::unique_lock<std::mutex>& lock){
        std::array<unsigned,3> order{0,1,2};
        std::sort(order.begin(),order.end(),[&](unsigned a,unsigned b){return submitted[a]>submitted[b];});
        // Keep the existing newest-first rule, even if several GPU copies finish together.
        for(unsigned i:order){
            if(stopping||!pending[i])continue;
            reading=i;
            lock.unlock();bool retired=Retire(i);lock.lock();
            reading=static_cast<unsigned>(pending.size());
            if(retired)pending[i]=false;
        }
        if(idle&&!submitting&&!Pending())SetEvent(idle);
    }
    void Readback(){
        std::unique_lock<std::mutex> lock(slotsGate);
        while(!stopping){
            if(!Pending()){work.wait(lock,[&]{return stopping||Pending();});continue;}
            RetireReady(lock);
            if(Pending())work.wait_for(lock,std::chrono::milliseconds(1),[&]{return stopping;});
        }
    }
    void StartWorker(const std::shared_ptr<DxgiCopy>& owner){
        if(d11){
            if(!protection.Enable(d11.Get(),context.Get()))return;
        }else{
            ComPtr<ID3D10Multithread> sharing;
            if((d10->GetCreationFlags()&D3D10_CREATE_DEVICE_SINGLETHREADED)||FAILED(d10.As(&sharing))||!sharing->GetMultithreadProtected())return;
        }
        idle=CreateEventW(nullptr,TRUE,TRUE,(Channel(output.window)+L".idle").c_str());
        if(!idle)return;
        std::thread([owner]{owner->Readback();}).detach();
        workerStarted=true;
    }
    bool Create(IDXGISwapChain* swap,HWND window) {
        ObservedColorSpace(swap,color);
        swap->GetDevice(IID_PPV_ARGS(&d11));swap->GetDevice(IID_PPV_ARGS(&d10));
        // D3D10 can expose a D3D11 compatibility device. Its immediate context
        // does not own the D3D10 rendering stream; prefer the native D3D10 path.
        bool use11=d11&&(d11->GetFeatureLevel()>=D3D_FEATURE_LEVEL_11_0||!d10);
        if(use11) {
            d10.Reset();
            ComPtr<ID3D11Texture2D> source; if(FAILED(swap->GetBuffer(0,IID_PPV_ARGS(&source))))return false;
            D3D11_TEXTURE2D_DESC desc{};source->GetDesc(&desc); format=desc.Format;if(dxgiDiagnostic){InterlockedExchange64(dxgiDiagnostic+2,LONG64(UINT64(desc.Width)|(UINT64(desc.Height)<<32)));InterlockedExchange64(dxgiDiagnostic+3,format);}
            if(!Format()){DxgiStage(7);return false;}if(!output.Open(window,desc.Width,desc.Height)){DxgiStage(8);return false;}
            d11->GetImmediateContext(&context);
            if(desc.SampleDesc.Count>1){auto r=desc;r.SampleDesc={1,0};r.BindFlags=0;r.MiscFlags=0;
                if(FAILED(d11->CreateTexture2D(&r,nullptr,&resolve11)))return false;}
            desc.Usage=D3D11_USAGE_STAGING;desc.BindFlags=0;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
            desc.MiscFlags=0;desc.SampleDesc={1,0};desc.MipLevels=1;desc.ArraySize=1;
            for(auto& read:read11)if(FAILED(d11->CreateTexture2D(&desc,nullptr,&read)))return false;
        }else if(d10) {
            d11.Reset();
            ComPtr<ID3D10Texture2D> source;if(FAILED(swap->GetBuffer(0,IID_PPV_ARGS(&source))))return false;
            D3D10_TEXTURE2D_DESC desc{};source->GetDesc(&desc);format=desc.Format;
            if(!Format()){DxgiStage(7);return false;}if(!output.Open(window,desc.Width,desc.Height)){DxgiStage(8);return false;}
            if(desc.SampleDesc.Count>1){auto r=desc;r.SampleDesc={1,0};r.BindFlags=0;r.MiscFlags=0;
                if(FAILED(d10->CreateTexture2D(&r,nullptr,&resolve10)))return false;}
            desc.Usage=D3D10_USAGE_STAGING;desc.BindFlags=0;desc.CPUAccessFlags=D3D10_CPU_ACCESS_READ;
            desc.MiscFlags=0;desc.SampleDesc={1,0};desc.MipLevels=1;desc.ArraySize=1;
            for(auto& read:read10)if(FAILED(d10->CreateTexture2D(&desc,nullptr,&read)))return false;
        }else return false;
        // BGRA8 transport cannot preserve a known HDR transfer. Mark this
        // source so the consumer rejects it rather than saving PQ codes as SDR.
        if(color==DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020||color==DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709)output.data->reserved2=1;
        return true;
    }
    bool Format()const{return format==DXGI_FORMAT_B8G8R8A8_UNORM||format==DXGI_FORMAT_B8G8R8A8_UNORM_SRGB||
        format==DXGI_FORMAT_R8G8B8A8_UNORM||format==DXGI_FORMAT_R8G8B8A8_UNORM_SRGB||format==DXGI_FORMAT_B8G8R8X8_UNORM||format==DXGI_FORMAT_R10G10B10A2_UNORM;}
    void Copy(IDXGISwapChain* swap) {
        if(invalid)return;
        // A transfer/primaries change is a stream change even when RGB10 size
        // and format stay identical. Do not mix newly interpreted pixels into
        // the existing SDR recording or publish queued pre-change readbacks.
        DXGI_COLOR_SPACE_TYPE currentColor{};
        if(ObservedColorSpace(swap,currentColor)&&currentColor!=color){Invalidate(3);return;}
        if(d11){ComPtr<ID3D11Device> current;if(FAILED(swap->GetDevice(IID_PPV_ARGS(&current)))||current.Get()!=d11.Get()){Invalidate(2);return;}}
        else{ComPtr<ID3D10Device> current;if(FAILED(swap->GetDevice(IID_PPV_ARGS(&current)))||current.Get()!=d10.Get()){Invalidate(2);return;}}
        ComPtr<ID3D11Texture2D> source11;ComPtr<ID3D10Texture2D> source10;
        if(d11){
            if(FAILED(swap->GetBuffer(0,IID_PPV_ARGS(&source11))))return;
            D3D11_TEXTURE2D_DESC desc{};source11->GetDesc(&desc);
            if(desc.Width!=output.width||desc.Height!=output.height||desc.Format!=format){Invalidate(1);return;}
        }else{
            if(FAILED(swap->GetBuffer(0,IID_PPV_ARGS(&source10))))return;
            D3D10_TEXTURE2D_DESC desc{};source10->GetDesc(&desc);
            if(desc.Width!=output.width||desc.Height!=output.height||desc.Format!=format){Invalidate(1);return;}
        }
        std::unique_lock<std::mutex> lock(slotsGate);
        if(!workerStarted)RetireReady(lock);
        unsigned i=0;while(i<pending.size()&&pending[i])++i;
        if(i==pending.size()){
            // Replace the oldest unpublished copy. Commands on this context
            // write the staging texture in order, and a CPU Map owns its slot.
            for(unsigned candidate=0;candidate<pending.size();++candidate)
                if(candidate!=reading&&(i==pending.size()||submitted[candidate]<submitted[i]))i=candidate;
            if(i==pending.size())return;
            pending[i]=false;
        }
        submitting=true;if(idle)ResetEvent(idle);
        auto qpc=sdrframe::Now();
        lock.unlock();
        if(d11){
            if(resolve11){context->ResolveSubresource(resolve11.Get(),0,source11.Get(),0,format);context->CopyResource(read11[i].Get(),resolve11.Get());}
            else context->CopyResource(read11[i].Get(),source11.Get());
        }else{
            if(resolve10){d10->ResolveSubresource(resolve10.Get(),0,source10.Get(),0,format);d10->CopyResource(read10[i].Get(),resolve10.Get());}
            else d10->CopyResource(read10[i].Get(),source10.Get());
        }
        lock.lock();
        origins[i]=publication;origins[i].api=d11?11:10;origins[i].format=format;
        origins[i].source=d11?reinterpret_cast<UINT64>(read11[i].Get()):reinterpret_cast<UINT64>(read10[i].Get());
        capturedAt[i]=qpc;submitted[i]=++nextSubmission;pending[i]=true;submitting=false;
        if(workerStarted)work.notify_one();
    }
};
std::map<IDXGISwapChain*,std::shared_ptr<DxgiCopy>>& dxgiCopies=*new std::map<IDXGISwapChain*,std::shared_ptr<DxgiCopy>>;
void CaptureDxgi(IDXGISwapChain* swap,UINT flags){
    if(dxgiDiagnostic){InterlockedIncrement64(dxgiDiagnostic+5);InterlockedExchange64(dxgiDiagnostic+10,flags);}DxgiStage(2);
    if(flags&DXGI_PRESENT_TEST)return;
    DXGI_SWAP_CHAIN_DESC desc{};HRESULT description=swap->GetDesc(&desc);if(FAILED(description)){DxgiStage(3,description);return;}
    if(dxgiDiagnostic){InterlockedExchange64(dxgiDiagnostic+8,reinterpret_cast<LONG64>(desc.OutputWindow));InterlockedExchange64(dxgiDiagnostic+9,reinterpret_cast<LONG64>(RequestedWindow()));}
    if(RequestedHdr(desc.OutputWindow)){CaptureHdrDx11(swap,desc.OutputWindow);return;}
    if(!Requested(desc.OutputWindow)){DxgiStage(4);return;}if(dxgiDiagnostic)InterlockedIncrement64(dxgiDiagnostic+6);DxgiStage(5);
    bool replaced=false;
    for(auto existing=dxgiCopies.begin();existing!=dxgiCopies.end();)
        if(existing->first!=swap&&existing->second&&existing->second->output.window==desc.OutputWindow){existing->second->Invalidate(2);existing=dxgiCopies.erase(existing);replaced=true;}
        else ++existing;
    if(replaced)return;
    auto& copy=dxgiCopies[swap];if(!copy){auto candidate=std::make_shared<DxgiCopy>();
        if(!candidate->Create(swap,desc.OutputWindow)){dxgiCopies.erase(swap);return;}candidate->StartWorker(candidate);copy=std::move(candidate);}
    copy->Copy(swap);
}
using Present=HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*,UINT,UINT);
using Present1=HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain1*,UINT,UINT,const DXGI_PRESENT_PARAMETERS*);
// Detour runtime implementations discovered in the separate helper process.
// Do not replace a shared swap-chain vtable: Steam's overlay may keep a pointer
// to that same table, producing overlay -> capture -> overlay recursion.
struct DxgiEntries {void* present{};void* present1{};void* color{};};
DxgiEntries dxgiEntries[2];
using SetColorSpace=HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain3*,DXGI_COLOR_SPACE_TYPE);
struct PresentScope {bool outer;PresentScope():outer(!presenting){presenting=true;}~PresentScope(){if(outer)presenting=false;}};
template<unsigned I> HRESULT STDMETHODCALLTYPE PresentDxgi(IDXGISwapChain* swap,UINT interval,UINT flags){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<Present>(CodeOriginal(dxgiEntries[I].present));PresentScope scope;
    PublicationScope trace(I==0?11:10,12,flags,swap);std::unique_ptr<FpsOverlayPass> fps;
    if(scope.outer){try{CaptureDxgi(swap,flags);fps=DrawGameFps(swap,flags);}catch(...){}}
    HRESULT result=next?next(swap,interval,flags):E_FAIL;if(fps)fps->Presented(result);return result;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE PresentDxgi1(IDXGISwapChain1* swap,UINT interval,UINT flags,const DXGI_PRESENT_PARAMETERS* params){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<Present1>(CodeOriginal(dxgiEntries[I].present1));PresentScope scope;
    PublicationScope trace(I==0?11:10,13,flags,swap);std::unique_ptr<FpsOverlayPass> fps;
    if(scope.outer){try{CaptureDxgi(swap,flags);fps=DrawGameFps(swap,flags,!params||(!params->DirtyRectsCount&&!params->pScrollRect));}catch(...){}}
    HRESULT result=next?next(swap,interval,flags,params):E_FAIL;if(fps)fps->Presented(result);return result;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE SetHdrColorSpace(IDXGISwapChain3* swap,DXGI_COLOR_SPACE_TYPE color){
    std::lock_guard<std::recursive_mutex> lock(gate);auto next=reinterpret_cast<SetColorSpace>(CodeOriginal(dxgiEntries[I].color));
    HRESULT hr=next?next(swap,color):E_FAIL;if(SUCCEEDED(hr))ObserveHdrColorSpace(swap,color);return hr;
}
template<unsigned I> bool InstallPreparedDxgi(DWORD kind,bool hdr){
    OpenDxgiDiagnostic();
    auto& entries=dxgiEntries[I];
    auto present=PreparedAddress(kind,8),present1=PreparedAddress(kind,22),color=PreparedAddress(kind,38);
    if(!present||!present1||(hdr&&!color))return false;
    entries={present,present1,color};
    bool ok=PatchAddress(present,reinterpret_cast<void*>(&PresentDxgi<I>))&&PatchAddress(present1,reinterpret_cast<void*>(&PresentDxgi1<I>));
    if(color)ok=PatchAddress(color,reinterpret_cast<void*>(&SetHdrColorSpace<I>))&&ok;
    return ok;
}
bool InstallDxgi(int api){return api==11?InstallPreparedDxgi<0>(110,false):InstallPreparedDxgi<1>(100,false);}
bool InstallHdrDx11(){return InstallPreparedDxgi<0>(110,true);}
void StopDxgi(HWND window){StopGameFps(window);for(auto i=dxgiCopies.begin();i!=dxgiCopies.end();)
    if(i->second->output.window==window){i->second->Invalidate(4);i=dxgiCopies.erase(i);}else ++i;}
}

