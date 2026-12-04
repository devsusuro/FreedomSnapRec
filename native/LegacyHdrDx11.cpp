#include "LegacyCapture.h"
#include "GameHdrFrameProtocol.h"
#include "OpaqueHdrCopy.h"
#include <d3d11.h>
#include "LegacyContextProtection.h"
#include <dxgi1_4.h>
#include <array>
#include <condition_variable>
#include <thread>
namespace legacy {
namespace {
// Object-owned private data cannot survive a destroyed swap chain or leak into
// a newly allocated object that happens to reuse its address.
constexpr GUID ColorSpaceKey{0x6edff3bc,0x4972,0x4c12,{0xa4,0x09,0x7f,0xc3,0xf0,0x63,0x2b,0x51}};
struct ObservedSpace {UINT magic;DXGI_COLOR_SPACE_TYPE color;DXGI_SWAP_CHAIN_DESC desc;};
struct HdrOutput {
    HANDLE mapping{},mutex{},ready{};gamehdr::Header* data{};gamehdr::Header layout{};HWND window{};bool invalid{};
    std::mutex publishGate;
    ~HdrOutput(){if(data)UnmapViewOfFile(data);if(mapping)CloseHandle(mapping);if(mutex)CloseHandle(mutex);if(ready)CloseHandle(ready);}
    bool Open(HWND w,const D3D11_TEXTURE2D_DESC& desc,DXGI_COLOR_SPACE_TYPE space){
        bool fp16=desc.Format==DXGI_FORMAT_R16G16B16A16_FLOAT;window=w;
        gamehdr::Header h{};h.magic=gamehdr::Magic;h.version=2;h.headerBytes=128;h.width=desc.Width;h.height=desc.Height;
        h.rowBytes=desc.Width*(fp16?8:4);h.dxgiFormat=desc.Format;h.dxgiColorSpace=space;h.transfer=fp16?1:2;h.primaries=fp16?1:2;h.range=1;
        h.payloadBytes=std::uint64_t(h.rowBytes)*h.height;h.sequence=1;h.generation=1;LARGE_INTEGER frequency{};QueryPerformanceFrequency(&frequency);h.qpcFrequency=frequency.QuadPart;h.linearUnitNits=fp16?80.f:0.f;h.flags=1;
        if(!gamehdr::Valid(h,128+h.payloadBytes))return false;
        auto channel=HdrChannel(w);mapping=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,DWORD(128+h.payloadBytes),channel.c_str());
        if(!mapping||GetLastError()==ERROR_ALREADY_EXISTS)return false;
        mutex=CreateMutexW(nullptr,FALSE,(channel+L".lock").c_str());ready=CreateEventW(nullptr,FALSE,FALSE,(channel+L".ready").c_str());
        data=static_cast<gamehdr::Header*>(MapViewOfFile(mapping,FILE_MAP_ALL_ACCESS,0,0,SIZE_T(128+h.payloadBytes)));if(!mutex||!ready||!data)return false;
        h.magic=0;h.sequence=0;layout=h;*data=h;return true;
    }
    void Invalidate(unsigned state){std::lock_guard<std::mutex> lock(publishGate);invalid=true;if(!data)return;InterlockedExchange(reinterpret_cast<LONG*>(&data->status),LONG(state));SetEvent(ready);}
    bool Publish(const void* pixels,UINT pitch,UINT64 sequence,UINT64 qpc){
        std::lock_guard<std::mutex> lock(publishGate);
        if(!data||invalid||pitch<layout.rowBytes)return false;DWORD locked=WaitForSingleObject(mutex,0);if(locked!=WAIT_OBJECT_0&&locked!=WAIT_ABANDONED)return false;
        gamehdr::CopyOpaque(reinterpret_cast<unsigned char*>(data+1),static_cast<const unsigned char*>(pixels),
            layout.rowBytes,layout.height,pitch,layout.dxgiFormat==10);
        auto header=layout;header.sequence=sequence;header.qpc=qpc;*data=header;MemoryBarrier();data->magic=gamehdr::Magic;ReleaseMutex(mutex);SetEvent(ready);return true;
    }
};
struct HdrCopy {
    HdrOutput output;ComPtr<ID3D11Device> device;ComPtr<ID3D11DeviceContext> context;DXGI_FORMAT format{};DXGI_COLOR_SPACE_TYPE color{};
    struct Slot {ComPtr<ID3D11Texture2D> read;UINT64 sequence{},qpc{};bool pending{};};std::array<Slot,3> slots;UINT64 submitted{};
    Slot* reading{};
    ContextProtection protection;HANDLE idle{};bool workerStarted{};
    std::mutex slotsGate;std::condition_variable work;bool stopping{},submitting{};
    ~HdrCopy(){if(idle)CloseHandle(idle);}
    void Invalidate(unsigned state){
        {std::lock_guard<std::mutex> lock(slotsGate);stopping=true;}
        work.notify_one();
        output.Invalidate(state);
        if(idle)SetEvent(idle);
    }
    Slot* Oldest(){
        Slot* oldest=nullptr;
        for(auto& slot:slots)if(slot.pending&&(!oldest||slot.sequence<oldest->sequence))oldest=&slot;
        return oldest;
    }
    bool Retire(Slot& slot){
        D3D11_MAPPED_SUBRESOURCE mapped{};
        HRESULT hr=context->Map(slot.read.Get(),0,D3D11_MAP_READ,D3D11_MAP_FLAG_DO_NOT_WAIT,&mapped);
        if(FAILED(hr))return hr!=DXGI_ERROR_WAS_STILL_DRAWING;
        bool published=output.Publish(mapped.pData,mapped.RowPitch,slot.sequence,slot.qpc);
        context->Unmap(slot.read.Get(),0);
        return published;
    }
    void Readback(){
        std::unique_lock<std::mutex> lock(slotsGate);
        while(!stopping){
            auto slot=Oldest();
            if(!slot){work.wait(lock,[&]{return stopping||Oldest();});continue;}
            reading=slot;
            lock.unlock();bool retired=Retire(*slot);lock.lock();
            reading=nullptr;
            if(retired){
                slot->pending=false;
                if(!submitting&&!Oldest())SetEvent(idle);
            }else work.wait_for(lock,std::chrono::milliseconds(1),[&]{return stopping;});
        }
    }
    void StartWorker(HWND window,const std::shared_ptr<HdrCopy>& owner){
        // Single-threaded D3D11 devices may only be used on the game thread.
        if(!protection.Enable(device.Get(),context.Get()))return;
        idle=CreateEventW(nullptr,TRUE,TRUE,(HdrChannel(window)+L".idle").c_str());
        if(!idle)return;
        // Stop can run while the game owns the immediate-context lock.
        // The worker retains the resources until it exits, without a join in the hook.
        std::thread([owner]{owner->Readback();}).detach();
        workerStarted=true;
    }
    static bool Space(IDXGISwapChain* swap,DXGI_FORMAT format,DXGI_COLOR_SPACE_TYPE& space){
        ComPtr<IDXGISwapChain3> modern;ComPtr<IDXGISwapChain1> one;DXGI_SWAP_CHAIN_DESC1 desc{};
        if(FAILED(swap->QueryInterface(IID_PPV_ARGS(&modern)))||FAILED(swap->QueryInterface(IID_PPV_ARGS(&one)))||FAILED(one->GetDesc1(&desc)))return false;
        if(desc.AlphaMode!=DXGI_ALPHA_MODE_IGNORE&&desc.AlphaMode!=DXGI_ALPHA_MODE_UNSPECIFIED)return false;
        // DXGI has SetColorSpace1 but no public current-color-space getter.
        // Require an observed successful assignment; never guess from bit depth
        // or monitor HDR capability when attaching to an already running game.
        ObservedSpace observed{};UINT bytes=sizeof(observed);DXGI_SWAP_CHAIN_DESC current{};
        if(FAILED(swap->GetPrivateData(ColorSpaceKey,&bytes,&observed))||bytes!=sizeof(observed)||observed.magic!=0x32434853||FAILED(swap->GetDesc(&current))||current.OutputWindow!=observed.desc.OutputWindow||current.BufferDesc.Format!=observed.desc.BufferDesc.Format)return false;
        space=observed.color;return(format==DXGI_FORMAT_R16G16B16A16_FLOAT&&space==DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709)||
            (format==DXGI_FORMAT_R10G10B10A2_UNORM&&space==DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020);
    }
    bool Create(IDXGISwapChain* swap,HWND window){
        if(FAILED(swap->GetDevice(IID_PPV_ARGS(&device)))||device->GetFeatureLevel()<D3D_FEATURE_LEVEL_11_0)return false;
        ComPtr<ID3D11Texture2D> source;if(FAILED(swap->GetBuffer(0,IID_PPV_ARGS(&source))))return false;
        D3D11_TEXTURE2D_DESC desc{};source->GetDesc(&desc);format=desc.Format;
        if(desc.SampleDesc.Count!=1||!Space(swap,format,color)||!output.Open(window,desc,color))return false;
        device->GetImmediateContext(&context);desc.BindFlags=0;desc.MiscFlags=0;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        for(auto& slot:slots)if(FAILED(device->CreateTexture2D(&desc,nullptr,&slot.read)))return false;
        return true;
    }
    void Copy(IDXGISwapChain* swap){
        if(output.invalid)return;
        ComPtr<ID3D11Device> current;if(FAILED(swap->GetDevice(IID_PPV_ARGS(&current)))||current.Get()!=device.Get()){Invalidate(2);return;}
        ComPtr<ID3D11Texture2D> source;if(FAILED(swap->GetBuffer(0,IID_PPV_ARGS(&source))))return;D3D11_TEXTURE2D_DESC desc{};source->GetDesc(&desc);
        if(desc.Width!=output.layout.width||desc.Height!=output.layout.height||desc.Format!=format){Invalidate(1);return;}
        DXGI_COLOR_SPACE_TYPE now{};if(!Space(swap,format,now)||now!=color){Invalidate(3);return;}
        // Retire completed copies strictly in source order. Never wait for the GPU
        // or the consumer on the game's Present thread.
        if(!workerStarted){
            while(auto oldest=Oldest()){if(!Retire(*oldest))break;oldest->pending=false;}
        }
        std::unique_lock<std::mutex> lock(slotsGate);
        Slot* selected=nullptr;
        for(auto& slot:slots)if(!slot.pending){selected=&slot;break;}
        if(!selected){
            // The GPU executes the replacement after earlier copies on this
            // context. The worker's mapped (or mapping) slot must stay intact.
            for(auto& slot:slots)if(&slot!=reading&&(!selected||slot.sequence<selected->sequence))selected=&slot;
            if(!selected)return;
            selected->pending=false;
        }
        submitting=true;if(idle)ResetEvent(idle);
        LARGE_INTEGER qpc{};QueryPerformanceCounter(&qpc);
        lock.unlock();context->CopyResource(selected->read.Get(),source.Get());lock.lock();
        selected->qpc=qpc.QuadPart;selected->sequence=++submitted;selected->pending=true;submitting=false;
        work.notify_one();
    }
};
std::map<IDXGISwapChain*,std::shared_ptr<HdrCopy>>& copies=*new std::map<IDXGISwapChain*,std::shared_ptr<HdrCopy>>;
}
void ObserveHdrColorSpace(IDXGISwapChain* swap,DXGI_COLOR_SPACE_TYPE color){
    ComPtr<IDXGISwapChain> base;ObservedSpace observed{};observed.magic=0x32434853;observed.color=color;
    if(FAILED(swap->QueryInterface(IID_PPV_ARGS(&base)))||FAILED(base->GetDesc(&observed.desc)))return;
    // Remember only color metadata, including while recording is stopped. This
    // permits mode reapplication after a failed first attach, then safe retry.
    // Pixel capture still requires the selected HWND's active request event.
    base->SetPrivateData(ColorSpaceKey,sizeof(observed),&observed);
}
bool ObservedColorSpace(IDXGISwapChain* swap,DXGI_COLOR_SPACE_TYPE& color){
    ObservedSpace observed{};UINT bytes=sizeof(observed);DXGI_SWAP_CHAIN_DESC current{};
    if(FAILED(swap->GetPrivateData(ColorSpaceKey,&bytes,&observed))||bytes!=sizeof(observed)||observed.magic!=0x32434853||FAILED(swap->GetDesc(&current))||current.OutputWindow!=observed.desc.OutputWindow||current.BufferDesc.Format!=observed.desc.BufferDesc.Format)return false;
    color=observed.color;return true;
}
void CaptureHdrDx11(IDXGISwapChain* swap,HWND window){
    ComPtr<IDXGISwapChain> base;if(FAILED(swap->QueryInterface(IID_PPV_ARGS(&base))))return;swap=base.Get();
    for(auto i=copies.begin();i!=copies.end();)if(i->first!=swap&&i->second&&i->second->output.window==window){i->second->Invalidate(2);i=copies.erase(i);}else ++i;
    auto& item=copies[swap];if(!item){auto candidate=std::make_shared<HdrCopy>();if(!candidate->Create(swap,window)){copies.erase(swap);return;}candidate->StartWorker(window,candidate);item=std::move(candidate);}item->Copy(swap);
}
void StopHdrDx11(HWND window){for(auto i=copies.begin();i!=copies.end();)if(i->second->output.window==window){i->second->Invalidate(4);i=copies.erase(i);}else ++i;}
}
