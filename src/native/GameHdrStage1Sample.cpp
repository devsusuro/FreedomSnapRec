#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <vector>
#include <cstdio>
#include <cstring>
#include <stdexcept>
#include <string>
#include "GameHdrFrameProtocol.h"
using Microsoft::WRL::ComPtr;
namespace {
constexpr UINT Width=318,Height=190;
void Check(HRESULT hr){if(FAILED(hr))throw hr;}
struct Handle {HANDLE value{};~Handle(){if(value)CloseHandle(value);}};
struct Shared {
    Handle mapping,gate,consumed;gamehdr::Header* header{};size_t bytes{};
    Shared(HWND window,DXGI_FORMAT format):bytes(size_t(Width)*Height*(format==DXGI_FORMAT_R16G16B16A16_FLOAT?8:4)){
        wchar_t name[160];swprintf_s(name,L"Local\\SnapRec.GameHdr2.%lu.%016llX",GetCurrentProcessId(),
            static_cast<unsigned long long>(reinterpret_cast<uintptr_t>(window)));std::wstring channel=name;
        mapping.value=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,DWORD(gamehdr::HeaderBytes+bytes),name);
        if(!mapping.value||GetLastError()==ERROR_ALREADY_EXISTS)throw E_FAIL;
        gate.value=CreateMutexW(nullptr,FALSE,(channel+L".lock").c_str());
        consumed.value=CreateEventW(nullptr,FALSE,FALSE,(channel+L".consumed-test-only").c_str());
        header=static_cast<gamehdr::Header*>(MapViewOfFile(mapping.value,FILE_MAP_WRITE,0,0,gamehdr::HeaderBytes+bytes));
        if(!header||!gate.value||!consumed.value)throw E_FAIL;*header={};
    }
    ~Shared(){if(header)UnmapViewOfFile(header);}
    void Publish(const std::vector<unsigned char>& pixels,DXGI_FORMAT format,unsigned frame){
        if(WaitForSingleObject(gate.value,5000)!=WAIT_OBJECT_0)throw E_FAIL;
        gamehdr::Header h{};h.magic=gamehdr::Magic;h.version=gamehdr::Version;h.headerBytes=gamehdr::HeaderBytes;
        h.width=Width;h.height=Height;h.rowBytes=Width*(format==DXGI_FORMAT_R16G16B16A16_FLOAT?8:4);h.dxgiFormat=format;
        bool fp16=format==DXGI_FORMAT_R16G16B16A16_FLOAT;
        h.dxgiColorSpace=fp16?DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709:DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020;
        h.transfer=fp16?1:2;h.primaries=fp16?1:2;h.range=1;h.payloadBytes=bytes;
        h.sequence=frame;h.generation=1;LARGE_INTEGER now{},frequency{};QueryPerformanceCounter(&now);QueryPerformanceFrequency(&frequency);
        h.qpc=now.QuadPart;h.qpcFrequency=frequency.QuadPart;h.linearUnitNits=fp16?80.f:0.f;h.flags=gamehdr::Opaque;
        if(!gamehdr::Valid(h,gamehdr::HeaderBytes+bytes)||pixels.size()!=bytes){ReleaseMutex(gate.value);throw E_INVALIDARG;}
        memcpy(header+1,pixels.data(),bytes);*header=h;ReleaseMutex(gate.value);
    }
};
struct Renderer {
    int api;DXGI_FORMAT format;UINT sourcePitch{};ComPtr<IDXGIAdapter1> adapter;
    ComPtr<ID3D11Device> d11;ComPtr<ID3D11DeviceContext> context;ComPtr<ID3D11Texture2D> target11,read11;ComPtr<ID3D11RenderTargetView> view11;
    ComPtr<ID3D12Device> d12;ComPtr<ID3D12Resource> target12,read12;ComPtr<ID3D12CommandQueue> queue;
    ComPtr<ID3D12CommandAllocator> allocator;ComPtr<ID3D12GraphicsCommandList> commands;ComPtr<ID3D12Fence> fence;
    ComPtr<ID3D12DescriptorHeap> views;Handle event;UINT64 submitted{};D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{};UINT64 total{};
    Renderer(int which,DXGI_FORMAT f):api(which),format(f){
        ComPtr<IDXGIFactory4> factory;Check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)));
        for(UINT i=0;;++i){ComPtr<IDXGIAdapter1> candidate;if(factory->EnumAdapters1(i,&candidate)==DXGI_ERROR_NOT_FOUND)break;
            DXGI_ADAPTER_DESC1 desc{};Check(candidate->GetDesc1(&desc));if(!(desc.Flags&DXGI_ADAPTER_FLAG_SOFTWARE)){adapter=candidate;break;}}
        if(!adapter)throw E_FAIL;
        DXGI_ADAPTER_DESC1 gpu{};Check(adapter->GetDesc1(&gpu));
        printf("{\"event\":\"adapter\",\"vendor\":%u,\"device\":%u,\"luidLow\":%lu,\"luidHigh\":%ld}\n",gpu.VendorId,gpu.DeviceId,gpu.AdapterLuid.LowPart,gpu.AdapterLuid.HighPart);
        if(api==11){
            D3D_FEATURE_LEVEL level{};Check(D3D11CreateDevice(adapter.Get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,0,nullptr,0,D3D11_SDK_VERSION,&d11,&level,&context));
            D3D11_TEXTURE2D_DESC desc{};desc.Width=Width;desc.Height=Height;desc.MipLevels=1;desc.ArraySize=1;desc.Format=format;desc.SampleDesc.Count=1;
            desc.BindFlags=D3D11_BIND_RENDER_TARGET;Check(d11->CreateTexture2D(&desc,nullptr,&target11));Check(d11->CreateRenderTargetView(target11.Get(),nullptr,&view11));
            desc.BindFlags=0;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;Check(d11->CreateTexture2D(&desc,nullptr,&read11));
        }else{
            Check(D3D12CreateDevice(adapter.Get(),D3D_FEATURE_LEVEL_11_0,IID_PPV_ARGS(&d12)));
            D3D12_COMMAND_QUEUE_DESC q{};Check(d12->CreateCommandQueue(&q,IID_PPV_ARGS(&queue)));
            Check(d12->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT,IID_PPV_ARGS(&allocator)));
            Check(d12->CreateCommandList(0,D3D12_COMMAND_LIST_TYPE_DIRECT,allocator.Get(),nullptr,IID_PPV_ARGS(&commands)));Check(commands->Close());
            Check(d12->CreateFence(0,D3D12_FENCE_FLAG_NONE,IID_PPV_ARGS(&fence)));event.value=CreateEventW(nullptr,FALSE,FALSE,nullptr);if(!event.value)throw E_FAIL;
            D3D12_HEAP_PROPERTIES heap{};heap.Type=D3D12_HEAP_TYPE_DEFAULT;heap.CreationNodeMask=heap.VisibleNodeMask=1;
            D3D12_RESOURCE_DESC desc{};desc.Dimension=D3D12_RESOURCE_DIMENSION_TEXTURE2D;desc.Width=Width;desc.Height=Height;desc.DepthOrArraySize=1;desc.MipLevels=1;desc.Format=format;desc.SampleDesc.Count=1;desc.Flags=D3D12_RESOURCE_FLAG_ALLOW_RENDER_TARGET;
            Check(d12->CreateCommittedResource(&heap,D3D12_HEAP_FLAG_NONE,&desc,D3D12_RESOURCE_STATE_RENDER_TARGET,nullptr,IID_PPV_ARGS(&target12)));
            d12->GetCopyableFootprints(&desc,0,1,0,&footprint,nullptr,nullptr,&total);
            D3D12_RESOURCE_DESC buffer{};buffer.Dimension=D3D12_RESOURCE_DIMENSION_BUFFER;buffer.Width=total;buffer.Height=1;buffer.DepthOrArraySize=1;buffer.MipLevels=1;buffer.SampleDesc.Count=1;buffer.Layout=D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
            heap.Type=D3D12_HEAP_TYPE_READBACK;Check(d12->CreateCommittedResource(&heap,D3D12_HEAP_FLAG_NONE,&buffer,D3D12_RESOURCE_STATE_COPY_DEST,nullptr,IID_PPV_ARGS(&read12)));
            D3D12_DESCRIPTOR_HEAP_DESC vd{};vd.Type=D3D12_DESCRIPTOR_HEAP_TYPE_RTV;vd.NumDescriptors=1;Check(d12->CreateDescriptorHeap(&vd,IID_PPV_ARGS(&views)));
            d12->CreateRenderTargetView(target12.Get(),nullptr,views->GetCPUDescriptorHandleForHeapStart());
        }
    }
    std::vector<unsigned char> Render(const float* color){
        UINT row=Width*(format==DXGI_FORMAT_R16G16B16A16_FLOAT?8:4);std::vector<unsigned char> pixels(size_t(row)*Height);
        if(api==11){
            context->ClearRenderTargetView(view11.Get(),color);context->CopyResource(read11.Get(),target11.Get());
            D3D11_MAPPED_SUBRESOURCE mapped{};Check(context->Map(read11.Get(),0,D3D11_MAP_READ,0,&mapped));sourcePitch=mapped.RowPitch;
            for(UINT y=0;y<Height;++y)memcpy(pixels.data()+size_t(y)*row,static_cast<unsigned char*>(mapped.pData)+size_t(y)*mapped.RowPitch,row);
            context->Unmap(read11.Get(),0);
        }else{
            Check(allocator->Reset());Check(commands->Reset(allocator.Get(),nullptr));commands->ClearRenderTargetView(views->GetCPUDescriptorHandleForHeapStart(),color,0,nullptr);
            D3D12_RESOURCE_BARRIER barrier{};barrier.Type=D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;barrier.Transition.pResource=target12.Get();barrier.Transition.Subresource=D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES;barrier.Transition.StateBefore=D3D12_RESOURCE_STATE_RENDER_TARGET;barrier.Transition.StateAfter=D3D12_RESOURCE_STATE_COPY_SOURCE;commands->ResourceBarrier(1,&barrier);
            D3D12_TEXTURE_COPY_LOCATION from{},to{};from.pResource=target12.Get();from.Type=D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;to.pResource=read12.Get();to.Type=D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;to.PlacedFootprint=footprint;commands->CopyTextureRegion(&to,0,0,0,&from,nullptr);
            std::swap(barrier.Transition.StateBefore,barrier.Transition.StateAfter);commands->ResourceBarrier(1,&barrier);Check(commands->Close());ID3D12CommandList* list=commands.Get();queue->ExecuteCommandLists(1,&list);Check(queue->Signal(fence.Get(),++submitted));
            if(fence->GetCompletedValue()<submitted){Check(fence->SetEventOnCompletion(submitted,event.value));if(WaitForSingleObject(event.value,5000)!=WAIT_OBJECT_0)throw E_FAIL;}
            void* data{};D3D12_RANGE range{0,SIZE_T(total)};Check(read12->Map(0,&range,&data));sourcePitch=footprint.Footprint.RowPitch;
            for(UINT y=0;y<Height;++y)memcpy(pixels.data()+size_t(y)*row,static_cast<unsigned char*>(data)+footprint.Offset+size_t(y)*sourcePitch,row);
            D3D12_RANGE written{0,0};read12->Unmap(0,&written);
        }
        return pixels;
    }
};
}
int wmain(int argc,wchar_t** argv){
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX|SEM_NOOPENFILEERRORBOX);setvbuf(stdout,nullptr,_IONBF,0);
    HWND window{};
    try{
        if(argc!=3)return 2;int api=_wtoi(argv[1]);if(api!=11&&api!=12)return 2;
        bool fp16=!wcscmp(argv[2],L"fp16");if(!fp16&&wcscmp(argv[2],L"pq"))return 2;
        DXGI_FORMAT format=fp16?DXGI_FORMAT_R16G16B16A16_FLOAT:DXGI_FORMAT_R10G10B10A2_UNORM;
        Renderer renderer(api,format);window=CreateWindowW(L"STATIC",L"SnapRec offscreen HDR fixture",WS_POPUP,0,0,16,16,nullptr,nullptr,nullptr,nullptr);if(!window)throw E_FAIL;
        Shared shared(window,format);
        printf("{\"event\":\"ready\",\"pid\":%lu,\"window\":%llu,\"arch\":%u,\"headerBytes\":%zu,\"sequenceOffset\":%zu}\n",GetCurrentProcessId(),static_cast<unsigned long long>(reinterpret_cast<uintptr_t>(window)),unsigned(sizeof(void*)*8),sizeof(gamehdr::Header),offsetof(gamehdr::Header,sequence));
        const float linear[4][4]{{.25f,.5f,1,1},{2,4,12.5f,1},{-.125f,0,1.5f,1},{0,0,0,1}};
        const float pq[4][4]{{0,256.f/1023,512.f/1023,1},{1,768.f/1023,497.f/1023,1},{1.f/1023,2.f/1023,1022.f/1023,1},{0,0,0,1}};
        for(unsigned frame=1;frame<=4;++frame){
            auto pixels=renderer.Render(fp16?linear[frame-1]:pq[frame-1]);shared.Publish(pixels,format,frame);
            std::uint64_t hash=14695981039346656037ull;for(auto b:pixels){hash^=b;hash*=1099511628211ull;}
            printf("{\"event\":\"frame\",\"frame\":%u,\"hash\":\"%016llX\",\"sourcePitch\":%u,\"bytes\":%zu}\n",frame,static_cast<unsigned long long>(hash),renderer.sourcePitch,pixels.size());
            if(WaitForSingleObject(shared.consumed.value,10000)!=WAIT_OBJECT_0)throw E_FAIL;
        }
        printf("{\"event\":\"complete\",\"frames\":4}\n");DestroyWindow(window);return 0;
    }catch(HRESULT hr){printf("{\"event\":\"error\",\"hr\":\"0x%08lX\"}\n",hr);}
    catch(...){printf("{\"event\":\"error\",\"message\":\"unexpected failure\"}\n");}
    if(window)DestroyWindow(window);return 1;
}
