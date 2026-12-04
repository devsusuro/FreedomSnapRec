#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <commctrl.h>
#include <tlhelp32.h>
#include "detours/detours.h"
#include <d3d12.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <array>
#include <atomic>
#include <cstdint>
#include <cstring>
#include <map>
#include <memory>
#include <mutex>
#include <new>
#include <set>
#include <thread>
#include <vector>
#include "GameHdrFrameProtocol.h"
#include "OpaqueHdrCopy.h"
#include "BgraCaptureCopy.h"
#include "GameFpsD3D12.h"
#include "HookSafety.h"
#include "SdrFrameTiming.h"

using Microsoft::WRL::ComPtr;
namespace {
using CreateSwap = HRESULT (STDMETHODCALLTYPE*)(IDXGIFactory2*, IUnknown*, HWND,
    const DXGI_SWAP_CHAIN_DESC1*, const DXGI_SWAP_CHAIN_FULLSCREEN_DESC*, IDXGIOutput*, IDXGISwapChain1**);
using Present = HRESULT (STDMETHODCALLTYPE*)(IDXGISwapChain*, UINT, UINT);
using Present1 = HRESULT (STDMETHODCALLTYPE*)(IDXGISwapChain1*, UINT, UINT, const DXGI_PRESENT_PARAMETERS*);
using SetSpace = HRESULT (STDMETHODCALLTYPE*)(IDXGISwapChain3*,DXGI_COLOR_SPACE_TYPE);
SetSpace nextSetSpace;
using ResizeBuffers=HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*,UINT,UINT,UINT,DXGI_FORMAT,UINT);using ResizeBuffers1=HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain3*,UINT,UINT,UINT,DXGI_FORMAT,UINT,const UINT*,IUnknown* const*);ResizeBuffers nextResize;ResizeBuffers1 nextResize1;
using Execute = void (STDMETHODCALLTYPE*)(ID3D12CommandQueue*, UINT, ID3D12CommandList* const*);
using Barriers = void (STDMETHODCALLTYPE*)(ID3D12GraphicsCommandList*, UINT, const D3D12_RESOURCE_BARRIER*);
using ResetCommands = HRESULT (STDMETHODCALLTYPE*)(ID3D12GraphicsCommandList*, ID3D12CommandAllocator*, ID3D12PipelineState*);
CreateSwap nextCreate;
Present nextPresent;
Present1 nextPresent1;
Execute nextExecute;
Barriers nextBarriers;
ResetCommands nextReset;
INIT_ONCE init = INIT_ONCE_STATIC_INIT;
thread_local bool copying;
std::atomic<bool> captureEnabled{false};

struct CopyScope {
    CopyScope() { copying=true; }
    ~CopyScope() { copying=false; }
};

struct Handle {
    HANDLE value = nullptr;
    ~Handle() { if (value) CloseHandle(value); }
};

void Mark(const wchar_t* stage)
{
    wchar_t name[96];
    swprintf_s(name,L"Local\\SnapRec.D3D12.Probe.%lu.%ls",GetCurrentProcessId(),stage);
    Handle marker{OpenEventW(EVENT_MODIFY_STATE,FALSE,name)};
    if (marker.value) SetEvent(marker.value);
}

std::wstring Channel(HWND window)
{
    wchar_t name[100];
    swprintf_s(name, L"Local\\SnapRec.D3D12.%lu.%016llX", GetCurrentProcessId(),
        static_cast<unsigned long long>(reinterpret_cast<std::uintptr_t>(window)));
    return name;
}

std::wstring HdrChannel(HWND window) {auto name=Channel(window);name.replace(name.find(L"D3D12"),5,L"GameHdr2");return name;}
bool Requested(HWND window)
{
    Handle request{OpenEventW(SYNCHRONIZE,FALSE,(Channel(window)+L".request").c_str())};
    return request.value && WaitForSingleObject(request.value,0)==WAIT_OBJECT_0;
}
bool RequestedHdr(HWND window) {Handle request{OpenEventW(SYNCHRONIZE,FALSE,(HdrChannel(window)+L".request").c_str())};return request.value&&WaitForSingleObject(request.value,0)==WAIT_OBJECT_0;}
constexpr GUID HdrSpaceKey{0xd53f5fc2,0x1aed,0x4103,{0x92,0xa7,0x86,0x59,0xf4,0xbe,0x7c,0x11}};
struct ObservedSpace {UINT magic;DXGI_COLOR_SPACE_TYPE color;HWND window;DXGI_FORMAT format;};
bool ObservedColorSpace(IDXGISwapChain3* swap,DXGI_FORMAT format,DXGI_COLOR_SPACE_TYPE& color) {
    DXGI_SWAP_CHAIN_DESC1 desc{};HWND window{};ObservedSpace observed{};UINT bytes=sizeof(observed);
    if(FAILED(swap->GetDesc1(&desc))||FAILED(swap->GetHwnd(&window))||
       (desc.AlphaMode!=DXGI_ALPHA_MODE_IGNORE&&desc.AlphaMode!=DXGI_ALPHA_MODE_UNSPECIFIED)||
       FAILED(swap->GetPrivateData(HdrSpaceKey,&bytes,&observed))||bytes!=sizeof(observed)||observed.magic!=0x33434853||observed.window!=window||observed.format!=format)return false;
    color=observed.color;return true;
}
bool HdrSpace(IDXGISwapChain3* swap,DXGI_FORMAT format,DXGI_COLOR_SPACE_TYPE& color) {
    if(!ObservedColorSpace(swap,format,color))return false;
    return(format==DXGI_FORMAT_R16G16B16A16_FLOAT&&color==DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709)||
          (format==DXGI_FORMAT_R10G10B10A2_UNORM&&color==DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020);
}
HRESULT STDMETHODCALLTYPE OnSetSpace(IDXGISwapChain3* swap,DXGI_COLOR_SPACE_TYPE color) {
    HRESULT hr=nextSetSpace(swap,color);
    if(SUCCEEDED(hr)){DXGI_SWAP_CHAIN_DESC1 desc{};HWND window{};
        if(SUCCEEDED(swap->GetDesc1(&desc))&&SUCCEEDED(swap->GetHwnd(&window))){ObservedSpace observed{0x33434853,color,window,desc.Format};swap->SetPrivateData(HdrSpaceKey,sizeof(observed),&observed);}}
    return hr;
}

struct FrameHeader {
    std::uint32_t magic, width, height, reserved;
    std::uint64_t sequence, reserved2;
};
static_assert(sizeof(FrameHeader) == 32);

struct CopyState {
    struct Slot {
        ComPtr<ID3D12CommandAllocator> allocator;
        ComPtr<ID3D12GraphicsCommandList> commands;
        ComPtr<ID3D12Resource> readback;
        UINT64 sequence=0,qpc=0;
        bool reading=false;
    };
    Handle map, mutex, wake, stop, frameReady, idle;
    HWND window{};
    FrameHeader* header = nullptr;
    gamehdr::Header* hdrHeader=nullptr;gamehdr::Header hdrLayout{};
    DXGI_COLOR_SPACE_TYPE sdrColor=DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709;
    UINT width=0,height=0;bool hdr=false;std::atomic<unsigned> invalid{0};
    ComPtr<ID3D12Fence> fence;
    std::array<Slot,3> slots;
    std::mutex slotsMutex;
    std::thread publisher;
    unsigned slotCount=0;
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT layout{};
    UINT64 pending = 0, published = 0;
    ~CopyState()
    {
        if (publisher.joinable()) { SetEvent(stop.value); publisher.join(); }
        if (header) UnmapViewOfFile(header);
    }

    bool Create(HWND target, ID3D12Device* device, const D3D12_RESOURCE_DESC& texture,bool isHdr=false,DXGI_COLOR_SPACE_TYPE color=DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709)
    {
        window=target;hdr=isHdr;width=static_cast<UINT>(texture.Width);height=texture.Height;
        if (texture.Width < 16 || texture.Height < 16 || texture.Width > 16384 ||
            texture.Height > 16384 || (texture.Width & 1) || (texture.Height & 1) ||
            (hdr?(texture.Format!=DXGI_FORMAT_R16G16B16A16_FLOAT&&texture.Format!=DXGI_FORMAT_R10G10B10A2_UNORM):(texture.Format != DXGI_FORMAT_B8G8R8A8_UNORM && texture.Format != DXGI_FORMAT_R8G8B8A8_UNORM && texture.Format!=DXGI_FORMAT_R10G10B10A2_UNORM)))
            return false;
        UINT64 bytes;
        device->GetCopyableFootprints(&texture,0,1,0,&layout,nullptr,nullptr,&bytes);
        D3D12_HEAP_PROPERTIES heap{};
        heap.Type=D3D12_HEAP_TYPE_READBACK; heap.CreationNodeMask=heap.VisibleNodeMask=1;
        D3D12_RESOURCE_DESC buffer{};
        buffer.Dimension=D3D12_RESOURCE_DIMENSION_BUFFER; buffer.Width=bytes; buffer.Height=1;
        buffer.DepthOrArraySize=1; buffer.MipLevels=1; buffer.SampleDesc.Count=1;
        buffer.Layout=D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        if (bytes>512ull*1024*1024||FAILED(device->CreateFence(0,D3D12_FENCE_FLAG_NONE,IID_PPV_ARGS(&fence)))) return false;
        unsigned wanted=bytes<=128ull*1024*1024?3:1;
        for (unsigned i=0;i<wanted;++i) {
            auto& slot=slots[i];
            if (FAILED(device->CreateCommittedResource(&heap,D3D12_HEAP_FLAG_NONE,&buffer,
                D3D12_RESOURCE_STATE_COPY_DEST,nullptr,IID_PPV_ARGS(&slot.readback))) ||
                FAILED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT,IID_PPV_ARGS(&slot.allocator))) ||
                FAILED(device->CreateCommandList(0,D3D12_COMMAND_LIST_TYPE_DIRECT,slot.allocator.Get(),nullptr,IID_PPV_ARGS(&slot.commands))) ||
                FAILED(slot.commands->Close())) break;
            ++slotCount;
        }
        if (!slotCount) return false;
        DWORD total = static_cast<DWORD>(sizeof(FrameHeader) + texture.Width * texture.Height * 4 + sdrframe::TimingBytes);
        if(hdr){auto& h=hdrLayout;h.magic=gamehdr::Magic;h.version=2;h.headerBytes=128;h.width=width;h.height=height;
            bool fp16=texture.Format==DXGI_FORMAT_R16G16B16A16_FLOAT;h.rowBytes=width*(fp16?8:4);h.dxgiFormat=texture.Format;h.dxgiColorSpace=color;h.transfer=fp16?1:2;h.primaries=fp16?1:2;h.range=1;
            h.payloadBytes=std::uint64_t(h.rowBytes)*height;h.sequence=1;h.generation=1;LARGE_INTEGER frequency{};QueryPerformanceFrequency(&frequency);h.qpcFrequency=frequency.QuadPart;h.linearUnitNits=fp16?80.f:0.f;h.flags=1;
            if(!gamehdr::Valid(h,128+h.payloadBytes))return false;total=DWORD(128+h.payloadBytes);h.magic=0;h.sequence=0;}
        auto name=hdr?HdrChannel(window):Channel(window);
        mutex.value=CreateMutexW(nullptr,FALSE,(name+L".lock").c_str());
        frameReady.value=CreateEventW(nullptr,FALSE,FALSE,(name+L".ready").c_str());
        map.value=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,total,name.c_str());
        if (!mutex.value || !frameReady.value || !map.value || (hdr&&GetLastError()==ERROR_ALREADY_EXISTS)) return false;
        idle.value=CreateEventW(nullptr,TRUE,TRUE,(name+L".idle").c_str());
        if(!idle.value)return false;
        header=static_cast<FrameHeader*>(MapViewOfFile(map.value,FILE_MAP_WRITE,0,0,total));
        if (!header) return false;
        if(hdr){hdrHeader=reinterpret_cast<gamehdr::Header*>(header);*hdrHeader=hdrLayout;}
        else *header={0,width,height,0,0,0};
        wake.value=CreateEventW(nullptr,FALSE,FALSE,nullptr);
        stop.value=CreateEventW(nullptr,TRUE,FALSE,nullptr);
        if (!wake.value||!stop.value) return false;
        publisher=std::thread([this]{ PublishLoop(); });
        return true;
    }

    void PublishLoop()
    {
        HANDLE events[]{stop.value,wake.value};
        bool waiting=false;
        while (WaitForMultipleObjects(2,events,FALSE,waiting?2:INFINITE)!=WAIT_OBJECT_0) {
            auto completed=fence->GetCompletedValue();if(completed==UINT64_MAX)Invalidate(2);
            Publish(completed);
            std::lock_guard<std::mutex> lock(slotsMutex);
            waiting=pending!=UINT64_MAX&&published<pending;
        }
    }

    void Publish(UINT64 finished)
    {
        Slot* newest=nullptr;
        {
            std::lock_guard<std::mutex> lock(slotsMutex);
            if (finished==UINT64_MAX||pending==UINT64_MAX) { published=pending;SetEvent(idle.value);return; }
            for (unsigned i=0;i<slotCount;++i) {
                auto& slot=slots[i];
                if (slot.sequence>published&&slot.sequence<=finished&&(!newest||newest->sequence<slot.sequence)) newest=&slot;
            }
            if (!newest) return;
            newest->reading=true;
        }
        bool finishedSlot=false, delivered=false;
        const DWORD lock=WaitForSingleObject(mutex.value,4);
        if (lock==WAIT_OBJECT_0||lock==WAIT_ABANDONED) {
            void* memory=nullptr;
            HRESULT hr=invalid.load()==0?newest->readback->Map(0,nullptr,&memory):E_FAIL;
            if (SUCCEEDED(hr)) {
                auto output=hdr?reinterpret_cast<std::uint8_t*>(hdrHeader+1):reinterpret_cast<std::uint8_t*>(header+1);
                auto input=static_cast<const std::uint8_t*>(memory)+layout.Offset;
                UINT rowBytes=width*4;
                if(hdr)gamehdr::CopyOpaque(output,input,hdrLayout.rowBytes,height,layout.Footprint.RowPitch,hdrLayout.dxgiFormat==10);
                else for (UINT y=0;y<height;++y) {
                    if (layout.Footprint.Format==DXGI_FORMAT_B8G8R8A8_UNORM) std::memcpy(output,input,rowBytes);
                    else if(layout.Footprint.Format==DXGI_FORMAT_R10G10B10A2_UNORM)for(UINT x=0;x<width;++x){
                        uint32_t p=reinterpret_cast<const uint32_t*>(input)[x];
                        output[x*4]=static_cast<std::uint8_t>((((p>>20)&1023)*255+511)/1023);
                        output[x*4+1]=static_cast<std::uint8_t>((((p>>10)&1023)*255+511)/1023);
                        output[x*4+2]=static_cast<std::uint8_t>(((p&1023)*255+511)/1023);output[x*4+3]=255;
                    }
                    else sdrframe::CopyBgraRow<true,false>(output,input,width);
                    output+=rowBytes; input+=layout.Footprint.RowPitch;
                }
                D3D12_RANGE noWrites{0,0};
                newest->readback->Unmap(0,&noWrites);
                if(hdr){auto next=hdrLayout;next.sequence=newest->sequence;next.qpc=newest->qpc;memcpy(hdrHeader,&next,offsetof(gamehdr::Header,status));memcpy(reinterpret_cast<unsigned char*>(hdrHeader)+16,reinterpret_cast<unsigned char*>(&next)+16,sizeof(next)-16);MemoryBarrier();hdrHeader->magic=gamehdr::Magic;}
                else {
                    sdrframe::WriteTimestamp(header+1,width,height,newest->qpc);
                    if(header->reserved2!=1)header->reserved2|=sdrframe::Timed;
                    ++header->sequence;header->magic=0x31435253;
                }
                delivered=true;
            }
            finishedSlot=true;
            ReleaseMutex(mutex.value);
            if (delivered) SetEvent(frameReady.value);
        }
        std::lock_guard<std::mutex> released(slotsMutex);
        if (finishedSlot) published=newest->sequence;
        newest->reading=false;
        // A fence covers the GPU copy. The consumer also needs the shared
        // pixels and header, so acknowledge only after publication finishes.
        if(published==pending)SetEvent(idle.value);
    }

    void Invalidate(unsigned reason=1)
    {
        invalid.store(reason);
        if(header){if(hdr)InterlockedExchange(reinterpret_cast<LONG*>(&hdrHeader->status),LONG(reason));
            else InterlockedExchange(reinterpret_cast<LONG*>(&header->reserved),static_cast<LONG>(reason));}
        if(frameReady.value)SetEvent(frameReady.value);
    }

    void Submit(ID3D12CommandQueue* queue, ID3D12Resource* texture)
    {
        std::lock_guard<std::mutex> lock(slotsMutex);
        const UINT64 finished=fence->GetCompletedValue();
        if (invalid.load()||finished==UINT64_MAX||pending==UINT64_MAX) return;
        Slot* free=nullptr;
        for (unsigned i=0;i<slotCount;++i) {
            auto& slot=slots[i];
            if (!slot.reading&&slot.sequence<=finished&&(!free||slot.sequence<free->sequence)) free=&slot;
        }
        if (!free||FAILED(free->allocator->Reset())||FAILED(free->commands->Reset(free->allocator.Get(),nullptr))) return;
        auto& commands=free->commands;
        D3D12_RESOURCE_BARRIER barrier{};
        barrier.Type=D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barrier.Transition={texture,D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,
            D3D12_RESOURCE_STATE_PRESENT,D3D12_RESOURCE_STATE_COPY_SOURCE};
        commands->ResourceBarrier(1,&barrier);
        D3D12_TEXTURE_COPY_LOCATION source{}, destination{};
        source.pResource=texture; source.Type=D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
        destination.pResource=free->readback.Get(); destination.Type=D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
        destination.PlacedFootprint=layout;
        commands->CopyTextureRegion(&destination,0,0,0,&source,nullptr);
        std::swap(barrier.Transition.StateBefore,barrier.Transition.StateAfter);
        commands->ResourceBarrier(1,&barrier);
        if (FAILED(commands->Close())) return;
        ResetEvent(idle.value);
        const auto capturedAt=sdrframe::Now();
        if(!(hdr?RequestedHdr(window):Requested(window))){
            if(published==pending)SetEvent(idle.value);
            return;
        }
        ID3D12CommandList* list[]{commands.Get()};
        queue->ExecuteCommandLists(1,list);
        if (FAILED(queue->Signal(fence.Get(),++pending))) {pending=UINT64_MAX;Invalidate(2);}
        free->sequence=pending;free->qpc=capturedAt;
        SetEvent(wake.value);
    }

    bool ReadyToRelease() const
    {
        auto completed=fence->GetCompletedValue();
        return completed==UINT64_MAX||(pending!=UINT64_MAX&&completed>=pending);
    }
};

struct SwapBinding {
    ComPtr<ID3D12CommandQueue> queue;
    HWND window;
    CopyState* copy = nullptr;
    bool exact = true, ambiguous = false;
};

struct HookState {
    std::mutex mutex;
    std::map<IDXGISwapChain*,SwapBinding> swaps;
    std::map<ID3D12Resource*,IDXGISwapChain*> buffers;
    std::multimap<ID3D12CommandList*,IDXGISwapChain*> recorded;
    std::set<HWND> registered;
    std::vector<CopyState*> retired;
};
// Keep process-owned hook state alive until the process exits.
HookState* state;
void ReapRetired() {
    for(auto i=state->retired.begin();i!=state->retired.end();)if((*i)->ReadyToRelease()){delete *i;i=state->retired.erase(i);}else ++i;
}
void ForgetSwap(IDXGISwapChain* swap) {
    for(auto i=state->buffers.begin();i!=state->buffers.end();)if(i->second==swap)i=state->buffers.erase(i);else ++i;
    for(auto i=state->recorded.begin();i!=state->recorded.end();)if(i->second==swap)i=state->recorded.erase(i);else ++i;
}

void Capture(IDXGISwapChain* swap,UINT flags)
{
    if (flags & DXGI_PRESENT_TEST) return;
    std::unique_lock<std::mutex> lock(state->mutex,std::try_to_lock);
    if (!lock.owns_lock()) return;
    ReapRetired();
    ComPtr<IDXGISwapChain3> current;
    HWND window=nullptr;
    if (FAILED(swap->QueryInterface(IID_PPV_ARGS(&current))) ||
        FAILED(current->GetHwnd(&window)) || (!Requested(window)&&!RequestedHdr(window))) return;
    bool hdr=RequestedHdr(window);
    if(!state->registered.count(window))return;
    auto found=state->swaps.find(swap);
    if (found==state->swaps.end()) {
        ComPtr<ID3D12Device> device;
        DXGI_SWAP_CHAIN_DESC1 desc{};
        if (FAILED(current->GetDevice(IID_PPV_ARGS(&device))) || FAILED(current->GetDesc1(&desc))) return;
        found=state->swaps.try_emplace(swap,SwapBinding{nullptr,window,nullptr,false}).first;
        for (UINT i=0;i<desc.BufferCount;++i) {
            ComPtr<ID3D12Resource> buffer;
            if (SUCCEEDED(current->GetBuffer(i,IID_PPV_ARGS(&buffer)))) state->buffers[buffer.Get()]=swap;
        }
    }
    auto& binding=found->second;
    if (binding.window!=window || !binding.queue || binding.ambiguous) return;
    ComPtr<ID3D12Resource> texture;
    if (FAILED(current->GetBuffer(current->GetCurrentBackBufferIndex(),IID_PPV_ARGS(&texture)))) return;
    const auto desc=texture->GetDesc();
    CopyScope scope;
    if (!binding.copy) {
        ComPtr<ID3D12Device> device;
        if (FAILED(binding.queue->GetDevice(IID_PPV_ARGS(&device)))) return;
        auto copy=std::make_unique<CopyState>();
        DXGI_COLOR_SPACE_TYPE color{};if(hdr&&!HdrSpace(current.Get(),desc.Format,color))return;
        if (!copy->Create(binding.window,device.Get(),desc,hdr,color)) return;
        if(!hdr){ObservedColorSpace(current.Get(),desc.Format,copy->sdrColor);
            if(copy->sdrColor==DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020||copy->sdrColor==DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709)copy->header->reserved2=1;}
        binding.copy=copy.release();
    }
    auto& copy=*binding.copy;
    DXGI_COLOR_SPACE_TYPE color{};
    if(copy.hdr!=hdr)copy.Invalidate(2);
    else if(copy.width!=desc.Width||copy.height!=desc.Height||copy.layout.Footprint.Format!=desc.Format)copy.Invalidate(1);
    else if(hdr&&(!HdrSpace(current.Get(),desc.Format,color)||static_cast<UINT>(color)!=copy.hdrLayout.dxgiColorSpace))copy.Invalidate(3);
    else if(!hdr&&ObservedColorSpace(current.Get(),desc.Format,color)&&color!=copy.sdrColor)copy.Invalidate(3);
    else copy.Submit(binding.queue.Get(),texture.Get());
}

HRESULT STDMETHODCALLTYPE OnReset(ID3D12GraphicsCommandList* list,ID3D12CommandAllocator* allocator,ID3D12PipelineState* pipeline)
{
    const HRESULT result=nextReset(list,allocator,pipeline);
    if (captureEnabled.load(std::memory_order_relaxed)&&!copying&&SUCCEEDED(result)) {
        std::lock_guard<std::mutex> lock(state->mutex);
        state->recorded.erase(list);
    }
    return result;
}

void STDMETHODCALLTYPE OnBarriers(ID3D12GraphicsCommandList* list,UINT count,const D3D12_RESOURCE_BARRIER* barriers)
{
    if (captureEnabled.load(std::memory_order_relaxed)&&!copying) try {
        std::lock_guard<std::mutex> lock(state->mutex);
        for (UINT i=0;i<count;++i) {
            if (barriers[i].Type!=D3D12_RESOURCE_BARRIER_TYPE_TRANSITION) continue;
            const auto& transition=barriers[i].Transition;
            if (transition.StateAfter!=D3D12_RESOURCE_STATE_PRESENT) continue;
            auto backbuffer=state->buffers.find(transition.pResource);
            if (backbuffer!=state->buffers.end()) state->recorded.emplace(list,backbuffer->second);
        }
    } catch (...) {}
    nextBarriers(list,count,barriers);
}

void STDMETHODCALLTYPE OnExecute(ID3D12CommandQueue* queue,UINT count,ID3D12CommandList* const* lists)
{
    nextExecute(queue,count,lists);
    if (!captureEnabled.load(std::memory_order_relaxed)||copying||queue->GetDesc().Type!=D3D12_COMMAND_LIST_TYPE_DIRECT) return;
    std::lock_guard<std::mutex> lock(state->mutex);
    for (UINT i=0;i<count;++i) {
        auto range=state->recorded.equal_range(lists[i]);
        for (auto it=range.first;it!=range.second;++it) {
            auto swap=state->swaps.find(it->second);
            if (swap==state->swaps.end()||swap->second.exact) continue;
            auto& binding=swap->second;
            if (!binding.queue) {
                binding.queue=queue;
                Mark(L"matched-queue");
            } else if (binding.queue.Get()!=queue) {
                binding.ambiguous=true;
            }
        }
    }
}

std::unique_ptr<gamefps12::Pass> BeginFps(IDXGISwapChain* swap,UINT flags,bool allow=true){
    ComPtr<ID3D12CommandQueue> queue;bool enabled=false;
    {std::lock_guard<std::mutex> lock(state->mutex);auto it=state->swaps.find(swap);if(it!=state->swaps.end()&&!it->second.ambiguous){queue=it->second.queue;enabled=state->registered.count(it->second.window)&&(Requested(it->second.window)||RequestedHdr(it->second.window));}}
    ComPtr<IDXGISwapChain3> modern;DXGI_SWAP_CHAIN_DESC desc{};DXGI_COLOR_SPACE_TYPE color{};int mode=0;if(SUCCEEDED(swap->QueryInterface(IID_PPV_ARGS(&modern)))&&SUCCEEDED(swap->GetDesc(&desc))&&ObservedColorSpace(modern.Get(),desc.BufferDesc.Format,color)){if(color==DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709)mode=2;else if(color==DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020)mode=3;}CopyScope scope;return gamefps12::Begin(swap,queue.Get(),enabled,flags,allow,mode);
}
thread_local unsigned fpsPresentDepth;
struct PresentScope {bool outer;PresentScope():outer(fpsPresentDepth++==0){}~PresentScope(){--fpsPresentDepth;}};
HRESULT STDMETHODCALLTYPE OnPresent(IDXGISwapChain* swap,UINT interval,UINT flags)
{
    PresentScope present;std::unique_ptr<gamefps12::Pass> fps;
    if (present.outer&&captureEnabled.load(std::memory_order_relaxed)) {
        Mark(L"present");
        try { Capture(swap,flags); } catch (...) {}
    }
    if(present.outer)try{fps=BeginFps(swap,flags);}catch(...){}
    HRESULT result=nextPresent(swap,interval,flags);if(fps){CopyScope scope;fps->Presented(result);}return result;
}
HRESULT STDMETHODCALLTYPE OnPresent1(IDXGISwapChain1* swap,UINT interval,UINT flags,const DXGI_PRESENT_PARAMETERS* params)
{
    PresentScope present;std::unique_ptr<gamefps12::Pass> fps;
    if (present.outer&&captureEnabled.load(std::memory_order_relaxed)) try { Capture(swap,flags); } catch (...) {}
    if(present.outer)try{fps=BeginFps(swap,flags,!params||(!params->DirtyRectsCount&&!params->pScrollRect));}catch(...){}
    HRESULT result=nextPresent1(swap,interval,flags,params);if(fps){CopyScope scope;fps->Presented(result);}return result;
}
// A game's own fence can precede our capture/FPS work. Drain our copies before
// ResizeBuffers releases the old back buffers; do not hold the binding mutex
// while waiting for GPU completion.
HRESULT CaptureBeforeResize(IDXGISwapChain* swap){ComPtr<ID3D12Fence> fence;UINT64 pending{};{std::lock_guard<std::mutex> lock(state->mutex);auto it=state->swaps.find(swap);if(it!=state->swaps.end()&&it->second.copy){auto& copy=*it->second.copy;std::lock_guard<std::mutex> slots(copy.slotsMutex);fence=copy.fence;pending=copy.pending;}}if(!fence||fence->GetCompletedValue()>=pending)return S_OK;if(pending==UINT64_MAX)return DXGI_ERROR_DEVICE_REMOVED;Handle ready{CreateEventW(nullptr,FALSE,FALSE,nullptr)};if(!ready.value)return HRESULT_FROM_WIN32(GetLastError());HRESULT hr=fence->SetEventOnCompletion(pending,ready.value);if(FAILED(hr))return hr;return WaitForSingleObject(ready.value,5000)==WAIT_OBJECT_0?S_OK:DXGI_ERROR_WAS_STILL_DRAWING;}
HRESULT STDMETHODCALLTYPE OnResize(IDXGISwapChain* swap,UINT count,UINT width,UINT height,DXGI_FORMAT format,UINT flags){HRESULT ready=CaptureBeforeResize(swap);if(FAILED(ready))return ready;ready=gamefps12::BeforeResize(swap);if(FAILED(ready))return ready;HRESULT hr=nextResize(swap,count,width,height,format,flags);if(SUCCEEDED(hr))gamefps12::Reset(swap);return hr;}
HRESULT STDMETHODCALLTYPE OnResize1(IDXGISwapChain3* swap,UINT count,UINT width,UINT height,DXGI_FORMAT format,UINT flags,const UINT* nodes,IUnknown* const* queues){HRESULT ready=CaptureBeforeResize(swap);if(FAILED(ready))return ready;ready=gamefps12::BeforeResize(swap);if(FAILED(ready))return ready;HRESULT hr=nextResize1(swap,count,width,height,format,flags,nodes,queues);if(SUCCEEDED(hr)){gamefps12::Reset(swap);if(queues){DXGI_SWAP_CHAIN_DESC1 desc{};swap->GetDesc1(&desc);ComPtr<ID3D12CommandQueue> selected;bool ambiguous=false;for(UINT i=0;i<desc.BufferCount;++i){ComPtr<ID3D12CommandQueue> queue;if(!queues[i]||FAILED(queues[i]->QueryInterface(IID_PPV_ARGS(&queue)))||queue->GetDesc().Type!=D3D12_COMMAND_LIST_TYPE_DIRECT){ambiguous=true;break;}if(!selected)selected=queue;else if(selected.Get()!=queue.Get())ambiguous=true;}std::lock_guard<std::mutex> lock(state->mutex);auto it=state->swaps.find(swap);if(it!=state->swaps.end()){auto& binding=it->second;if(binding.copy&&(binding.queue.Get()!=selected.Get()||binding.ambiguous!=ambiguous))binding.copy->Invalidate(2);binding.queue=selected;binding.exact=true;binding.ambiguous=ambiguous;}}}return hr;}
HRESULT STDMETHODCALLTYPE OnCreate(IDXGIFactory2* factory,IUnknown* device,HWND window,
    const DXGI_SWAP_CHAIN_DESC1* desc,const DXGI_SWAP_CHAIN_FULLSCREEN_DESC* full,
    IDXGIOutput* restrictOutput,IDXGISwapChain1** result)
{
    HRESULT hr=nextCreate(factory,device,window,desc,full,restrictOutput,result);
    if (captureEnabled.load(std::memory_order_relaxed)&&SUCCEEDED(hr)&&device&&result&&*result) try {
        if (!Requested(window)&&!RequestedHdr(window)) return hr;
        Mark(L"factory");
        ComPtr<ID3D12CommandQueue> queue;
        if (SUCCEEDED(device->QueryInterface(IID_PPV_ARGS(&queue)))) {
            std::lock_guard<std::mutex> lock(state->mutex);
            // A new swap chain can reuse the previous object's pointer. Remove
            // old HWND bindings and barrier associations, retaining in-flight
            // readbacks until their fence completes instead of freeing GPU work.
            for(auto i=state->swaps.begin();i!=state->swaps.end();)if(i->second.window==window){
                if(i->second.copy){i->second.copy->Invalidate(2);state->retired.push_back(i->second.copy);}
                ForgetSwap(i->first);i=state->swaps.erase(i);
            }else ++i;
            ReapRetired();state->swaps.try_emplace(*result,SwapBinding{queue,window});
        }
    } catch (...) {}
    return hr;
}

// Keep overlay-owned/shared vtables untouched. All nine runtime hooks are
// attached in one transaction so failure cannot leave a partial installation.
template <typename Function>
bool Resolve(void* object,unsigned slot,Function& previous){
    if(!object)return false;previous=reinterpret_cast<Function>((*reinterpret_cast<void***>(object))[slot]);return previous!=nullptr;
}
struct HookThreads {
    HANDLE handles[1024]{};unsigned count{};
    ~HookThreads(){for(unsigned i=0;i<count;++i)CloseHandle(handles[i]);}
    bool Enlist(){
        HANDLE snapshot=CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD,0);if(snapshot==INVALID_HANDLE_VALUE)return false;
        THREADENTRY32 thread{};thread.dwSize=sizeof(thread);bool ok=true;
        if(Thread32First(snapshot,&thread))do{
            if(thread.th32OwnerProcessID!=GetCurrentProcessId()||thread.th32ThreadID==GetCurrentThreadId())continue;
            if(count==1024){ok=false;break;}
            HANDLE h=OpenThread(THREAD_SUSPEND_RESUME|THREAD_GET_CONTEXT|THREAD_SET_CONTEXT|THREAD_QUERY_INFORMATION,FALSE,thread.th32ThreadID);
            if(!h){if(GetLastError()==ERROR_INVALID_PARAMETER)continue;ok=false;break;}
            handles[count++]=h;if(DetourUpdateThread(h)!=NO_ERROR){ok=false;break;}
        }while(Thread32Next(snapshot,&thread));else ok=false;
        CloseHandle(snapshot);return ok;
    }
};
bool AttachResolved(){
    auto create=nextCreate;auto reset=nextReset;auto barriers=nextBarriers;auto execute=nextExecute;
    auto present=nextPresent;auto present1=nextPresent1;auto space=nextSetSpace;auto resize=nextResize;auto resize1=nextResize1;
    if(DetourTransactionBegin()!=NO_ERROR)return false;
    auto attach=[](auto& original,auto callback){return DetourAttach(reinterpret_cast<PVOID*>(&original),reinterpret_cast<PVOID>(callback))==NO_ERROR;};
    bool ok=DetourUpdateThread(GetCurrentThread())==NO_ERROR&&attach(nextCreate,&OnCreate)&&attach(nextReset,&OnReset)&&
        attach(nextBarriers,&OnBarriers)&&attach(nextExecute,&OnExecute)&&attach(nextPresent,&OnPresent)&&attach(nextPresent1,&OnPresent1)&&attach(nextSetSpace,&OnSetSpace)&&attach(nextResize,&OnResize)&&attach(nextResize1,&OnResize1);
    HookThreads threads;if(ok)ok=threads.Enlist();
    LONG result;if(ok)result=DetourTransactionCommit();else{DetourTransactionAbort();result=ERROR_INVALID_OPERATION;}
    if(result!=NO_ERROR){nextCreate=create;nextReset=reset;nextBarriers=barriers;nextExecute=execute;nextPresent=present;nextPresent1=present1;nextSetSpace=space;nextResize=resize;nextResize1=resize1;return false;}
    return true;
}

BOOL CALLBACK Install(PINIT_ONCE, PVOID, PVOID*)
{
    ComPtr<IDXGIFactory4> factory;
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> queue;
    ComPtr<IDXGISwapChain1> swap;
    ComPtr<ID3D12CommandAllocator> allocator;
    ComPtr<ID3D12GraphicsCommandList> commands;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory))) ||
        FAILED(D3D12CreateDevice(nullptr,D3D_FEATURE_LEVEL_11_0,IID_PPV_ARGS(&device)))) return FALSE;
    Mark(L"device");
    D3D12_COMMAND_QUEUE_DESC q{};
    if (FAILED(device->CreateCommandQueue(&q,IID_PPV_ARGS(&queue))) ||
        FAILED(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT,IID_PPV_ARGS(&allocator))) ||
        FAILED(device->CreateCommandList(0,D3D12_COMMAND_LIST_TYPE_DIRECT,allocator.Get(),nullptr,IID_PPV_ARGS(&commands)))) return FALSE;
    HWND dummy=CreateWindowW(L"STATIC",L"",WS_POPUP,0,0,16,16,nullptr,nullptr,nullptr,nullptr);
    if (!dummy) return FALSE;
    DXGI_SWAP_CHAIN_DESC1 desc{};
    desc.Width=16; desc.Height=16; desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;
    desc.SampleDesc.Count=1; desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;
    desc.BufferCount=2; desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD;
    HRESULT hr=factory->CreateSwapChainForHwnd(queue.Get(),dummy,&desc,nullptr,nullptr,&swap);
    bool installed=false;
    if (SUCCEEDED(hr)) {
        HMODULE pinned=nullptr;
        if (GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
            reinterpret_cast<LPCWSTR>(&Install),&pinned)) {
            state=new(std::nothrow) HookState;
            if (state) {
                // IUnknown and inherited DXGI methods precede these ABI slots.
                installed=Resolve(factory.Get(),15,nextCreate);
                if (installed) {
                    ComPtr<IDXGISwapChain3> modern;
                    installed=Resolve(commands.Get(),10,nextReset)&&Resolve(commands.Get(),26,nextBarriers)&&Resolve(queue.Get(),10,nextExecute)&&
                        Resolve(swap.Get(),8,nextPresent)&&Resolve(swap.Get(),22,nextPresent1)&&SUCCEEDED(swap.As(&modern))&&Resolve(modern.Get(),38,nextSetSpace)&&Resolve(swap.Get(),13,nextResize)&&Resolve(modern.Get(),39,nextResize1);
                    if(installed)installed=AttachResolved();
                }
            }
        }
    }
    swap.Reset();
    DestroyWindow(dummy);
    if (installed) Mark(L"installed");
    return installed;
}
}

extern "C" __declspec(dllexport) DWORD WINAPI SnapRecD3D12Stop(void* parameter)
{
    if (!state) return 1;
    HWND window=static_cast<HWND>(parameter);
    try {
        gamefps12::Stop(window);
        {
            std::lock_guard<std::mutex> lock(state->mutex);
            state->registered.erase(window);
            for(auto& entry:state->swaps)if(entry.second.window==window&&entry.second.copy)entry.second.copy->Invalidate(4);
            if(state->registered.empty()) captureEnabled.store(false,std::memory_order_relaxed);
        }
        for (unsigned attempt=0;attempt<100;++attempt) {
            {
                std::lock_guard<std::mutex> lock(state->mutex);
                bool pending=false;ReapRetired();
                for (auto it=state->swaps.begin();it!=state->swaps.end();) {
                    auto& binding=it->second;
                    if (binding.window!=window) { ++it; continue; }
                    if (binding.copy&&!binding.copy->ReadyToRelease()) { pending=true; ++it; continue; }
                    auto swap=it->first;
                    delete binding.copy;
                    it=state->swaps.erase(it);
                    for (auto buffer=state->buffers.begin();buffer!=state->buffers.end();)
                        if (buffer->second==swap) buffer=state->buffers.erase(buffer); else ++buffer;
                    for (auto record=state->recorded.begin();record!=state->recorded.end();)
                        if (record->second==swap) record=state->recorded.erase(record); else ++record;
                }
                if (!pending) return 1;
            }
            Sleep(10);
        }
    } catch (...) {}
    return 0;
}

extern "C" __declspec(dllexport) BOOL WINAPI SnapRecInstallD3D12()
{
    if(!HookProcessAllowed(GetCurrentProcess()))return FALSE;
    Mark(L"message");
    if (!InitOnceExecuteOnce(&init,&Install,nullptr,nullptr)) return FALSE;
    captureEnabled.store(true,std::memory_order_relaxed);
    return TRUE;
}

extern "C" __declspec(dllexport) DWORD WINAPI SnapRecD3D12Start(void* parameter)
{
    if(!HookProcessAllowed(GetCurrentProcess()))return 0;
    auto window=static_cast<HWND>(parameter);
    try {
        if ((!Requested(window)&&!RequestedHdr(window))||!InitOnceExecuteOnce(&init,&Install,nullptr,nullptr)) return 0;
        std::lock_guard<std::mutex> lock(state->mutex);
        state->registered.insert(window);
        captureEnabled.store(true,std::memory_order_relaxed);
        return 1;
    } catch (...) { return 0; }
}
extern "C" __declspec(dllexport) LRESULT CALLBACK SnapRecD3D12MessageHook(int code,WPARAM w,LPARAM l)
{
    if (code>=0) SnapRecInstallD3D12();
    return CallNextHookEx(nullptr,code,w,l);
}

// Same-bitness control for x86 targets. The message hook only accepts our
// registered control message; installation runs outside the message callback.
namespace {
struct D3D12ControlTask { HWND window;bool start; };
void SignalD3D12Control(HWND window,bool success) noexcept
{
    try{
        Handle done{OpenEventW(EVENT_MODIFY_STATE,FALSE,(Channel(window)+(success?L".ack":L".failed")).c_str())};
        if(done.value)SetEvent(done.value);
    }catch(...){}
}
LRESULT CALLBACK D3D12WindowProc(HWND window,UINT message,WPARAM w,LPARAM l,UINT_PTR id,DWORD_PTR)
{
    if(message==WM_DESTROY)SnapRecD3D12Stop(window);
    if(message==WM_NCDESTROY)RemoveWindowSubclass(window,&D3D12WindowProc,id);
    return DefSubclassProc(window,message,w,l);
}
DWORD WINAPI RunD3D12Control(void* parameter)
{
    std::unique_ptr<D3D12ControlTask> task(static_cast<D3D12ControlTask*>(parameter));
    const DWORD result=task->start?SnapRecD3D12Start(task->window):SnapRecD3D12Stop(task->window);
    SignalD3D12Control(task->window,result!=0);
    return result;
}
}
extern "C" __declspec(dllexport) LRESULT CALLBACK SnapRecD3D12ControlHook(int code,WPARAM w,LPARAM l)
{
    if(code>=0&&w==PM_REMOVE){
        auto message=reinterpret_cast<MSG*>(l);
        static const UINT control=RegisterWindowMessageW(L"SnapRec.D3D12Capture.Control.1");
        if(control&&message&&message->message==control){
            HWND window=reinterpret_cast<HWND>(message->wParam);DWORD owner=0;GetWindowThreadProcessId(window,&owner);
            if(owner==GetCurrentProcessId()){
                HMODULE pinned{};
                if(GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
                    reinterpret_cast<LPCWSTR>(&RunD3D12Control),&pinned)){
                    bool start=message->lParam!=0;
                    bool ready=!start||SetWindowSubclass(window,&D3D12WindowProc,reinterpret_cast<UINT_PTR>(&D3D12WindowProc),0);
                    if(!start)RemoveWindowSubclass(window,&D3D12WindowProc,reinterpret_cast<UINT_PTR>(&D3D12WindowProc));
                    auto task=ready?new(std::nothrow) D3D12ControlTask{window,start}:nullptr;
                    HANDLE worker=task?CreateThread(nullptr,0,&RunD3D12Control,task,0,nullptr):nullptr;
                    if(worker)CloseHandle(worker);
                    else{
                        delete task;
                        if(start)RemoveWindowSubclass(window,&D3D12WindowProc,reinterpret_cast<UINT_PTR>(&D3D12WindowProc));
                        SignalD3D12Control(window,false);
                    }
                }else SignalD3D12Control(window,false);
            }
            message->message=WM_NULL;message->wParam=0;message->lParam=0;
        }
    }
    return CallNextHookEx(nullptr,code,w,l);
}

