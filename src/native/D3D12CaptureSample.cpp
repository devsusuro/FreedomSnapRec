#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d12.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <algorithm>
#include <cstdint>
#include <cstring>
#include <cwchar>
#include <memory>
#include <stdexcept>

using Microsoft::WRL::ComPtr;
namespace {
constexpr UINT Width = 640, Height = 360;
struct FrameHeader {
    std::uint32_t magic, width, height, reserved;
    std::uint64_t sequence, reserved2;
};
static_assert(sizeof(FrameHeader) == 32);
constexpr DWORD ChannelBytes = sizeof(FrameHeader) + Width * Height * 4;

void Check(HRESULT hr)
{
    if (FAILED(hr)) throw hr;
}

struct Handle {
    HANDLE value = nullptr;
    ~Handle() { if (value) CloseHandle(value); }
};

struct Publisher {
    Handle mapping, gate;
    FrameHeader* header = nullptr;
    explicit Publisher(HWND window)
    {
        wchar_t name[100];
        swprintf_s(name, L"Local\\SnapRec.D3D12.%lu.%016llX", GetCurrentProcessId(),
            static_cast<unsigned long long>(reinterpret_cast<std::uintptr_t>(window)));
        wchar_t mutexName[110];
        swprintf_s(mutexName, L"%ls.lock", name);
        gate.value = CreateMutexW(nullptr, FALSE, mutexName);
        mapping.value = CreateFileMappingW(INVALID_HANDLE_VALUE, nullptr, PAGE_READWRITE, 0, ChannelBytes, name);
        if (mapping.value && gate.value)
            header = static_cast<FrameHeader*>(MapViewOfFile(mapping.value, FILE_MAP_WRITE, 0, 0, ChannelBytes));
        if (!header) throw std::runtime_error("Could not open the sample frame channel");
        *header = {0, Width, Height, 0, 0, 0};
    }
    ~Publisher() { if (header) UnmapViewOfFile(header); }
    void Publish(const std::uint8_t* pixels, UINT pitch)
    {
        auto lock = WaitForSingleObject(gate.value, 0);
        if (lock != WAIT_OBJECT_0 && lock != WAIT_ABANDONED) return;
        auto destination = reinterpret_cast<std::uint8_t*>(header + 1);
        for (UINT row = 0; row < Height; ++row)
            std::memcpy(destination + row * Width * 4, pixels + row * pitch, Width * 4);
        header->magic = 0x31435253;
        ++header->sequence;
        ReleaseMutex(gate.value);
    }
};

struct Renderer {
    ComPtr<ID3D12Device> device;
    ComPtr<ID3D12CommandQueue> queue;
    ComPtr<ID3D12CommandQueue> extraQueue;
    ComPtr<IDXGISwapChain3> swap;
    ComPtr<ID3D12DescriptorHeap> views;
    ComPtr<ID3D12Resource> surface[2], readback;
    ComPtr<ID3D12CommandAllocator> allocator;
    ComPtr<ID3D12GraphicsCommandList> commands;
    ComPtr<ID3D12CommandAllocator> extraAllocator;
    ComPtr<ID3D12GraphicsCommandList> extraCommands;
    ComPtr<ID3D12Fence> fence;
    Handle ready;
    UINT stride = 0;
    UINT64 frame = 0;bool resizeVia1=false,earlyFenceResize=false;
    D3D12_PLACED_SUBRESOURCE_FOOTPRINT footprint{};
    std::uint8_t* pixels = nullptr;

    explicit Renderer(HWND window,bool multiQueue,UINT width,UINT height,DXGI_FORMAT textureFormat=DXGI_FORMAT_B8G8R8A8_UNORM)
    {
        ComPtr<IDXGIFactory4> factory;
        Check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)));
        HRESULT hr = D3D12CreateDevice(nullptr, D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device));
        if (FAILED(hr)) {
            ComPtr<IDXGIAdapter> warp;
            Check(factory->EnumWarpAdapter(IID_PPV_ARGS(&warp)));
            Check(D3D12CreateDevice(warp.Get(), D3D_FEATURE_LEVEL_11_0, IID_PPV_ARGS(&device)));
        }
        D3D12_COMMAND_QUEUE_DESC queueDesc{};
        Check(device->CreateCommandQueue(&queueDesc, IID_PPV_ARGS(&queue)));
        if (multiQueue) {
            Check(device->CreateCommandQueue(&queueDesc,IID_PPV_ARGS(&extraQueue)));
            Check(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT,IID_PPV_ARGS(&extraAllocator)));
            Check(device->CreateCommandList(0,D3D12_COMMAND_LIST_TYPE_DIRECT,extraAllocator.Get(),nullptr,IID_PPV_ARGS(&extraCommands)));
            Check(extraCommands->Close());
        }
        DXGI_SWAP_CHAIN_DESC1 desc{};
        desc.Width = width; desc.Height = height; desc.Format = textureFormat;
        desc.SampleDesc.Count = 1; desc.BufferCount = 2; desc.BufferUsage = DXGI_USAGE_RENDER_TARGET_OUTPUT;
        desc.SwapEffect = DXGI_SWAP_EFFECT_FLIP_DISCARD;
        ComPtr<IDXGISwapChain1> created;
        Check(factory->CreateSwapChainForHwnd(queue.Get(), window, &desc, nullptr, nullptr, &created));
        Check(factory->MakeWindowAssociation(window, DXGI_MWA_NO_ALT_ENTER));
        Check(created.As(&swap));
        D3D12_DESCRIPTOR_HEAP_DESC viewDesc{};
        viewDesc.Type = D3D12_DESCRIPTOR_HEAP_TYPE_RTV; viewDesc.NumDescriptors = 2;
        Check(device->CreateDescriptorHeap(&viewDesc, IID_PPV_ARGS(&views)));
        stride = device->GetDescriptorHandleIncrementSize(viewDesc.Type);
        for (UINT i = 0; i < 2; ++i) {
            Check(swap->GetBuffer(i, IID_PPV_ARGS(&surface[i])));
            device->CreateRenderTargetView(surface[i].Get(), nullptr, View(i));
        }
        UINT64 bytes = 0;
        auto texture = surface[0]->GetDesc();
        device->GetCopyableFootprints(&texture, 0, 1, 0, &footprint, nullptr, nullptr, &bytes);
        D3D12_HEAP_PROPERTIES heap{};
        heap.Type = D3D12_HEAP_TYPE_READBACK; heap.CreationNodeMask = heap.VisibleNodeMask = 1;
        D3D12_RESOURCE_DESC buffer{};
        buffer.Dimension = D3D12_RESOURCE_DIMENSION_BUFFER; buffer.Width = bytes;
        buffer.Height = 1; buffer.DepthOrArraySize = 1; buffer.MipLevels = 1;
        buffer.SampleDesc.Count = 1; buffer.Layout = D3D12_TEXTURE_LAYOUT_ROW_MAJOR;
        Check(device->CreateCommittedResource(&heap, D3D12_HEAP_FLAG_NONE, &buffer,
            D3D12_RESOURCE_STATE_COPY_DEST, nullptr, IID_PPV_ARGS(&readback)));
        Check(readback->Map(0, nullptr, reinterpret_cast<void**>(&pixels)));
        Check(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT, IID_PPV_ARGS(&allocator)));
        Check(device->CreateCommandList(0, D3D12_COMMAND_LIST_TYPE_DIRECT, allocator.Get(), nullptr, IID_PPV_ARGS(&commands)));
        Check(commands->Close());
        Check(device->CreateFence(0, D3D12_FENCE_FLAG_NONE, IID_PPV_ARGS(&fence)));
        ready.value = CreateEventW(nullptr, FALSE, FALSE, nullptr);
        if (!ready.value) throw std::runtime_error("Could not create the sample fence event");
    }

    D3D12_CPU_DESCRIPTOR_HANDLE View(UINT index) const
    {
        auto view = views->GetCPUDescriptorHandleForHeapStart();
        view.ptr += index * stride;
        return view;
    }

    void Transition(UINT index, D3D12_RESOURCE_STATES before, D3D12_RESOURCE_STATES after)
    {
        D3D12_RESOURCE_BARRIER barrier{};
        barrier.Type = D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;
        barrier.Transition = {surface[index].Get(), D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES, before, after};
        commands->ResourceBarrier(1, &barrier);
    }

    void Resize()
    {
        if(!earlyFenceResize){Check(queue->Signal(fence.Get(),++frame));Check(fence->SetEventOnCompletion(frame,ready.value));if(WaitForSingleObject(ready.value,5000)!=WAIT_OBJECT_0)throw std::runtime_error("Sample GPU did not finish before resizing");}
        for (auto& buffer:surface) buffer.Reset();
        if(resizeVia1){UINT masks[2]={1,1};IUnknown* queues[2]={queue.Get(),queue.Get()};Check(swap->ResizeBuffers1(2,800,448,DXGI_FORMAT_UNKNOWN,0,masks,queues));}else Check(swap->ResizeBuffers(2,800,448,DXGI_FORMAT_UNKNOWN,0));
        for (UINT i=0;i<2;++i) {
            Check(swap->GetBuffer(i,IID_PPV_ARGS(&surface[i])));
            device->CreateRenderTargetView(surface[i].Get(),nullptr,View(i));
        }
    }

    void Render(Publisher* publisher, bool red,bool benchmark)
    {
        const UINT index = swap->GetCurrentBackBufferIndex();
        Check(allocator->Reset());
        Check(commands->Reset(allocator.Get(), nullptr));
        Transition(index, D3D12_RESOURCE_STATE_PRESENT, D3D12_RESOURCE_STATE_RENDER_TARGET);
        float pulse = .1f + (frame % 30) / 150.0f;
        float color[4] = {red ? .8f : pulse, pulse, red ? pulse : .8f, 1};
        commands->ClearRenderTargetView(View(index), color, 0, nullptr);
        if (benchmark) {
            for (int bit=0;bit<8;++bit) {
                const LONG left=16+16*bit;
                const D3D12_RECT region{left,0,left+16,16};
                float level=(frame&(1ull<<bit))?.9f:.1f;
                float marker[]{level,level,level,1};
                commands->ClearRenderTargetView(View(index),marker,1,&region);
            }
        }
        if (publisher) {
            Transition(index, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_COPY_SOURCE);
            D3D12_TEXTURE_COPY_LOCATION source{};
            source.pResource = surface[index].Get();
            source.Type = D3D12_TEXTURE_COPY_TYPE_SUBRESOURCE_INDEX;
            D3D12_TEXTURE_COPY_LOCATION destination{};
            destination.pResource = readback.Get();
            destination.Type = D3D12_TEXTURE_COPY_TYPE_PLACED_FOOTPRINT;
            destination.PlacedFootprint = footprint;
            commands->CopyTextureRegion(&destination, 0, 0, 0, &source, nullptr);
            Transition(index, D3D12_RESOURCE_STATE_COPY_SOURCE, D3D12_RESOURCE_STATE_PRESENT);
        } else {
            Transition(index, D3D12_RESOURCE_STATE_RENDER_TARGET, D3D12_RESOURCE_STATE_PRESENT);
        }
        Check(commands->Close());
        ID3D12CommandList* batch[] = {commands.Get()};
        if (extraQueue) {
            ID3D12CommandList* unrelated[]{extraCommands.Get()};
            extraQueue->ExecuteCommandLists(1,unrelated);
        }
        queue->ExecuteCommandLists(1, batch);
        Check(queue->Signal(fence.Get(), ++frame));
        Check(swap->Present(0, 0));
        Check(fence->SetEventOnCompletion(frame, ready.value));
        if (WaitForSingleObject(ready.value, 5000) != WAIT_OBJECT_0)
            throw std::runtime_error("Sample frame did not reach its GPU fence");
        if (publisher) publisher->Publish(pixels + footprint.Offset, footprint.Footprint.RowPitch);
    }
};

bool resizeRequested;
constexpr UINT ResizeProbe=WM_APP+29;

LRESULT CALLBACK WindowProc(HWND window, UINT message, WPARAM w, LPARAM l)
{
    if (message == WM_DESTROY) { PostQuitMessage(0); return 0; }
    if (message == ResizeProbe) { resizeRequested=true; return 0; }
    return DefWindowProcW(window, message, w, l);
}

void MarkThreadProbe(const wchar_t* stage)
{
    wchar_t name[96];
    swprintf_s(name,L"Local\\SnapRec.D3D12.Probe.%lu.%ls",GetCurrentProcessId(),stage);
    Handle marker{OpenEventW(EVENT_MODIFY_STATE,FALSE,name)};
    if (marker.value) SetEvent(marker.value);
}

bool PumpMessages()
{
    MSG message{};
    while (PeekMessageW(&message, nullptr, 0, 0, PM_REMOVE)) {
        if (message.message==WM_QUIT) return false;
        if (!message.hwnd && message.message==WM_USER+432) {
            MarkThreadProbe(L"queue-message");
            if (GetModuleHandleW(L"D3D12CaptureHook.dll")) MarkThreadProbe(L"probe-dll-loaded");
        }
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }
    return true;
}

struct BenchmarkClock {
    Handle mapping,timer;
    volatile LONG64* count = nullptr;
    LARGE_INTEGER frequency{}, next{};
    explicit BenchmarkClock(bool enabled)
    {
        if (!enabled) return;
        wchar_t name[72];
        swprintf_s(name,L"Local\\SnapRec.D3D12.Bench.%lu",GetCurrentProcessId());
        mapping.value=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(LONG64),name);
        if (mapping.value) count=static_cast<volatile LONG64*>(MapViewOfFile(mapping.value,FILE_MAP_WRITE,0,0,sizeof(LONG64)));
        if (!count) throw std::runtime_error("Cannot create sample benchmark counter");
        timer.value=CreateWaitableTimerExW(nullptr,nullptr,CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,TIMER_ALL_ACCESS);
        QueryPerformanceFrequency(&frequency);
        QueryPerformanceCounter(&next);
    }
    ~BenchmarkClock() { if (count) UnmapViewOfFile(const_cast<LONG64*>(count)); }
    void Wait()
    {
        if (!count) { Sleep(25); return; }
        InterlockedIncrement64(count);
        next.QuadPart+=frequency.QuadPart/60;
        LARGE_INTEGER now;
        QueryPerformanceCounter(&now);
        if (next.QuadPart<=now.QuadPart) { next=now; return; }
        if (!timer.value) { Sleep(static_cast<DWORD>((next.QuadPart-now.QuadPart)*1000/frequency.QuadPart)); return; }
        LARGE_INTEGER due;
        due.QuadPart=-(std::max)(1ll,(next.QuadPart-now.QuadPart)*10000000/frequency.QuadPart);
        if (SetWaitableTimer(timer.value,&due,0,nullptr,nullptr,FALSE)) WaitForSingleObject(timer.value,1000);
    }
};
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR arguments, int)
{
    try {
        bool red = std::wcsstr(arguments, L"red") != nullptr;
        bool independent = std::wcsstr(arguments, L"--independent") != nullptr;
        bool delay = std::wcsstr(arguments, L"--delay") != nullptr;
        bool benchmark4k = std::wcsstr(arguments,L"--benchmark4k")!=nullptr;
        bool benchmark = benchmark4k||std::wcsstr(arguments,L"--benchmark1080")!=nullptr;
        const UINT width=benchmark4k?3840:benchmark?1920:Width;
        const UINT height=benchmark4k?2160:benchmark?1080:Height;
        if (benchmark&&!independent) return 6;
        if (benchmark) SetThreadDpiAwarenessContext(DPI_AWARENESS_CONTEXT_PER_MONITOR_AWARE_V2);
        WNDCLASSW cls{};
        cls.lpfnWndProc = WindowProc; cls.hInstance = instance; cls.lpszClassName = L"SnapRecD3D12Sample";
        if (!RegisterClassW(&cls)) return 1;
        const DWORD style = benchmark4k ? WS_POPUP : WS_OVERLAPPED | WS_CAPTION | WS_SYSMENU | WS_MINIMIZEBOX;
        RECT size{0,0,static_cast<LONG>(width),static_cast<LONG>(height)};
        AdjustWindowRect(&size, style, FALSE);
        HWND window = CreateWindowW(cls.lpszClassName, red ? L"D3D12 Sample Red" : L"D3D12 Sample Blue",
            style, benchmark4k ? 0 : red ? 70 : 130, benchmark4k ? 0 : red ? 100 : 160, size.right - size.left, size.bottom - size.top,
            nullptr, nullptr, instance, nullptr);
        if (!window) return 2;
        ShowWindow(window, SW_SHOWNOACTIVATE);
        if (delay) {
            auto deadline = GetTickCount64() + 4500;
            while (GetTickCount64() < deadline) {
                if (!PumpMessages()) return 0;
                Sleep(10);
            }
        }
        if (std::wcsstr(arguments,L"--load-hook")) {
            HMODULE hook=LoadLibraryExW(L"D3D12CaptureHook.dll",nullptr,LOAD_LIBRARY_SEARCH_APPLICATION_DIR);
            if (!hook) return 4;
            using InstallHook=BOOL (WINAPI*)();
            auto install=reinterpret_cast<InstallHook>(GetProcAddress(hook,"SnapRecInstallD3D12"));
            if (!install||!install()) return 5;
        }
        bool reportRendering=std::wcsstr(arguments,L"--report-rendering")!=nullptr;
        Renderer renderer(window,std::wcsstr(arguments,L"--multi-queue")!=nullptr,width,height);
        renderer.resizeVia1=std::wcsstr(arguments,L"--resize1")!=nullptr;renderer.earlyFenceResize=std::wcsstr(arguments,L"--early-fence-resize")!=nullptr;
        auto publisher = independent ? nullptr : std::make_unique<Publisher>(window);
        BenchmarkClock clock(benchmark);
        for (;;) {
            if (!PumpMessages()) return 0;
            if (IsIconic(window)) { Sleep(25); continue; }
            if (resizeRequested) {
                resizeRequested=false;
                if (independent) renderer.Resize();
            }
            renderer.Render(publisher.get(), red,benchmark);
            if (reportRendering) MarkThreadProbe(L"rendering");
            clock.Wait();
        }
    } catch (HRESULT error) {
        wchar_t message[96];swprintf_s(message,L"D3D12 sample failed: 0x%08X",static_cast<unsigned>(error));
        OutputDebugStringW(message);return 3;
    } catch (const std::exception& error) {
        OutputDebugStringA(error.what());
        return 3;
    }
}


