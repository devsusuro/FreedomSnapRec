#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d12.h>
#include <d3dcompiler.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <string>
#include <cstdio>
#include <cstring>
using Microsoft::WRL::ComPtr;
namespace {
void Check(HRESULT hr){if(FAILED(hr))throw hr;}
struct State {UINT magic,bytes;UINT64 window;UINT status,format,colorSpace,support;LONG setHr,presentHr;UINT64 frames;UINT width,height;LONG command,completed;UINT reserved[4];UINT fullscreen,rate,windowMode;LONG controlHr;UINT64 overlayCalls,overlayCycles;UINT overlayChanged,overlayFailures;};
static_assert(sizeof(State)==120&&offsetof(State,frames)==40&&offsetof(State,command)==56);
using OverlayNext=HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*,UINT,UINT);
OverlayNext overlayNext{};State* overlayState{};thread_local unsigned overlayDepth{};
HRESULT STDMETHODCALLTYPE OverlayPresent(IDXGISwapChain* swap,UINT interval,UINT flags){
    if(++overlayDepth>8){++overlayState->overlayCycles;--overlayDepth;return E_FAIL;}
    ++overlayState->overlayCalls;auto hr=overlayNext(swap,interval,flags);if(FAILED(hr))++overlayState->overlayFailures;--overlayDepth;return hr;
}
LRESULT CALLBACK WindowProc(HWND w,UINT m,WPARAM a,LPARAM b){if(m==WM_CLOSE){DestroyWindow(w);return 0;}if(m==WM_DESTROY){PostQuitMessage(0);return 0;}return DefWindowProcW(w,m,a,b);}
struct Scene {
    HWND window;State* state;std::wstring mode;UINT vendor;bool repeatSpace=true,alphaZero=false,useOverlay=false;UINT width=318,height=190;DXGI_COLOR_SPACE_TYPE space{};
    ComPtr<ID3D12Device> device;ComPtr<ID3D12CommandQueue> queue;ComPtr<IDXGISwapChain3> swap;
    ComPtr<ID3D12DescriptorHeap> views;ComPtr<ID3D12Resource> buffers[2];ComPtr<ID3D12CommandAllocator> allocator;
    ComPtr<ID3D12GraphicsCommandList> commands;ComPtr<ID3D12Fence> fence;HANDLE event{};UINT stride{};UINT64 serial{};
    Scene(HWND w,State* s,const std::wstring& m,UINT v,bool overlay=false):window(w),state(s),mode(m),vendor(v),useOverlay(overlay){Create();}
    ~Scene(){if(event)CloseHandle(event);}
    void Wait(){Check(queue->Signal(fence.Get(),++serial));Check(fence->SetEventOnCompletion(serial,event));if(WaitForSingleObject(event,5000)!=WAIT_OBJECT_0)throw E_FAIL;}
    D3D12_CPU_DESCRIPTOR_HANDLE View(UINT i){auto h=views->GetCPUDescriptorHandleForHeapStart();h.ptr+=SIZE_T(i)*stride;return h;}
    void Buffers(){for(UINT i=0;i<2;i++){Check(swap->GetBuffer(i,IID_PPV_ARGS(&buffers[i])));device->CreateRenderTargetView(buffers[i].Get(),nullptr,View(i));}}
    void Create(){
        ComPtr<IDXGIFactory4> factory;Check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)));ComPtr<IDXGIAdapter1> selected;
        for(UINT i=0;;i++){ComPtr<IDXGIAdapter1> candidate;if(factory->EnumAdapters1(i,&candidate)==DXGI_ERROR_NOT_FOUND)break;DXGI_ADAPTER_DESC1 desc{};Check(candidate->GetDesc1(&desc));if(desc.VendorId==vendor){selected=candidate;state->reserved[0]=desc.VendorId;state->reserved[1]=desc.DeviceId;state->reserved[2]=desc.AdapterLuid.LowPart;state->reserved[3]=UINT(desc.AdapterLuid.HighPart);break;}}
        if(!selected)throw DXGI_ERROR_NOT_FOUND;Check(D3D12CreateDevice(selected.Get(),D3D_FEATURE_LEVEL_11_0,IID_PPV_ARGS(&device)));
        D3D12_COMMAND_QUEUE_DESC q{};Check(device->CreateCommandQueue(&q,IID_PPV_ARGS(&queue)));
        Check(device->CreateCommandAllocator(D3D12_COMMAND_LIST_TYPE_DIRECT,IID_PPV_ARGS(&allocator)));Check(device->CreateCommandList(0,D3D12_COMMAND_LIST_TYPE_DIRECT,allocator.Get(),nullptr,IID_PPV_ARGS(&commands)));Check(commands->Close());
        Check(device->CreateFence(0,D3D12_FENCE_FLAG_NONE,IID_PPV_ARGS(&fence)));event=CreateEventW(nullptr,FALSE,FALSE,nullptr);if(!event)throw E_FAIL;serial=0;
        DXGI_SWAP_CHAIN_DESC1 desc{};desc.Width=width;desc.Height=height;desc.Format=mode==L"fp16"?DXGI_FORMAT_R16G16B16A16_FLOAT:(mode==L"pq"||mode==L"sdr10")?DXGI_FORMAT_R10G10B10A2_UNORM:DXGI_FORMAT_R8G8B8A8_UNORM;
        desc.Flags=DXGI_SWAP_CHAIN_FLAG_ALLOW_MODE_SWITCH;desc.SampleDesc.Count=1;desc.BufferCount=2;desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD;desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.AlphaMode=DXGI_ALPHA_MODE_IGNORE;
        ComPtr<IDXGISwapChain1> created;Check(factory->CreateSwapChainForHwnd(queue.Get(),window,&desc,nullptr,nullptr,&created));Check(created.As(&swap));Check(factory->MakeWindowAssociation(window,DXGI_MWA_NO_ALT_ENTER));state->format=desc.Format;
        space=mode==L"fp16"?DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709:mode==L"pq"?DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020:DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709;
        state->colorSpace=space;state->support=0;Check(swap->CheckColorSpaceSupport(space,&state->support));state->setHr=swap->SetColorSpace1(space);Check(state->setHr);
        D3D12_DESCRIPTOR_HEAP_DESC heap{};heap.Type=D3D12_DESCRIPTOR_HEAP_TYPE_RTV;heap.NumDescriptors=2;Check(device->CreateDescriptorHeap(&heap,IID_PPV_ARGS(&views)));stride=device->GetDescriptorHandleIncrementSize(heap.Type);Buffers();state->width=width;state->height=height;
        if(useOverlay){overlayState=state;auto entry=*reinterpret_cast<void***>(swap.Get())+8;if(*entry!=reinterpret_cast<void*>(&OverlayPresent)){
            overlayNext=reinterpret_cast<OverlayNext>(*entry);DWORD old;if(!VirtualProtect(entry,sizeof(void*),PAGE_READWRITE,&old))throw E_FAIL;
            InterlockedExchangePointer(entry,reinterpret_cast<void*>(&OverlayPresent));DWORD ignored;VirtualProtect(entry,sizeof(void*),old,&ignored);}}
    }
    void Resize(UINT w=0,UINT h=0){Wait();for(auto& b:buffers)b.Reset();width=w?w:(width==318?320:318);height=h?h:(width==320?192:190);Check(swap->ResizeBuffers(2,width,height,DXGI_FORMAT_UNKNOWN,DXGI_SWAP_CHAIN_FLAG_ALLOW_MODE_SWITCH));Buffers();state->width=width;state->height=height;}
    void Recreate(){Wait();for(auto& b:buffers)b.Reset();views.Reset();swap.Reset();commands.Reset();allocator.Reset();queue.Reset();fence.Reset();device.Reset();CloseHandle(event);event=nullptr;Create();}
    void Frame(){
        if(useOverlay){auto entry=*reinterpret_cast<void***>(swap.Get())+8;if(*entry!=reinterpret_cast<void*>(&OverlayPresent)){state->overlayChanged=1;overlayNext=reinterpret_cast<OverlayNext>(*entry);}}
        if(repeatSpace){state->setHr=swap->SetColorSpace1(space);Check(state->setHr);}
        UINT index=swap->GetCurrentBackBufferIndex();Check(allocator->Reset());Check(commands->Reset(allocator.Get(),nullptr));
        D3D12_RESOURCE_BARRIER barrier{};barrier.Type=D3D12_RESOURCE_BARRIER_TYPE_TRANSITION;barrier.Transition={buffers[index].Get(),D3D12_RESOURCE_BARRIER_ALL_SUBRESOURCES,D3D12_RESOURCE_STATE_PRESENT,D3D12_RESOURCE_STATE_RENDER_TARGET};commands->ResourceBarrier(1,&barrier);
        float colors[4][4]{{12.5f,12.5f,12.5f,1},{4,1,.25f,1},{-.125f,.5f,2,1},{4,4,4,1}};
        if(mode!=L"fp16"){float c[4][4]{{768.f/1023,768.f/1023,768.f/1023,1},{800.f/1023,500.f/1023,200.f/1023,1},{200.f/1023,500.f/1023,800.f/1023,1},{768.f/1023,768.f/1023,768.f/1023,1}};memcpy(colors,c,sizeof(c));}
        if(alphaZero)for(auto& c:colors)c[3]=0;
        for(int i=0;i<4;i++){D3D12_RECT rect{(i&1)?LONG(width/2):0,(i&2)?LONG(height/2):0,(i&1)?LONG(width):LONG(width/2),(i&2)?LONG(height):LONG(height/2)};commands->ClearRenderTargetView(View(index),colors[i],1,&rect);}
        UINT frame=UINT(state->frames+1);for(int bit=0;bit<16;bit++){float v=(frame&(1u<<bit))?colors[3][0]:0;float c[]{v,v,v,1};D3D12_RECT rect{bit*16,0,bit*16+16,16};commands->ClearRenderTargetView(View(index),c,1,&rect);}
        std::swap(barrier.Transition.StateBefore,barrier.Transition.StateAfter);commands->ResourceBarrier(1,&barrier);Check(commands->Close());ID3D12CommandList* lists[]{commands.Get()};queue->ExecuteCommandLists(1,lists);
        state->presentHr=swap->Present(0,0);if(!useOverlay)Check(state->presentHr);Wait();state->frames=frame;
    }
};
}
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,LPWSTR args,int){
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX|SEM_NOOPENFILEERRORBOX);
    wchar_t name[100];swprintf_s(name,L"Local\\SnapRec.HdrDx12.State.%lu",GetCurrentProcessId());HANDLE map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(State),name);
    State* state=map?static_cast<State*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(State))):nullptr;if(!state)return 2;*state={};state->magic=0x32445248;state->bytes=sizeof(State);
    HWND window{};int result=0;HANDLE pacing=CreateWaitableTimerExW(nullptr,nullptr,CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,TIMER_ALL_ACCESS);LARGE_INTEGER clockFrequency{};QueryPerformanceFrequency(&clockFrequency);
    try{
        std::wstring arguments=args;bool once=arguments.find(L"once")!=std::wstring::npos;UINT vendor=arguments.find(L"AMD")!=std::wstring::npos?0x1002:arguments.find(L"NVIDIA")!=std::wstring::npos?0x10de:0;std::wstring mode=arguments.substr(0,arguments.find(L' '));if(mode!=L"fp16"&&mode!=L"pq"&&mode!=L"sdr"&&mode!=L"sdr10")throw E_INVALIDARG;
        WNDCLASSW cls{};cls.lpfnWndProc=WindowProc;cls.hInstance=instance;cls.lpszClassName=L"SnapRecHdrDx12Fixture";RegisterClassW(&cls);
        RECT rect{0,0,318,190};AdjustWindowRect(&rect,WS_OVERLAPPEDWINDOW,FALSE);window=CreateWindowW(cls.lpszClassName,L"SnapRec DX12 HDR fixture",WS_OVERLAPPEDWINDOW,100,100,rect.right-rect.left,rect.bottom-rect.top,nullptr,nullptr,instance,nullptr);if(!window)throw E_FAIL;
        state->window=reinterpret_cast<uintptr_t>(window);Scene scene(window,state,mode,vendor,arguments.find(L"overlay")!=std::wstring::npos);state->rate=10;scene.repeatSpace=!once;scene.alphaZero=arguments.find(L"alpha0")!=std::wstring::npos;state->status=1;ShowWindow(window,SW_SHOWNOACTIVATE);
        MSG msg{};bool run=true;auto started=GetTickCount64();
        while(run&&GetTickCount64()-started<600000){while(PeekMessageW(&msg,nullptr,0,0,PM_REMOVE)){if(msg.message==WM_QUIT){run=false;break;}TranslateMessage(&msg);DispatchMessageW(&msg);}if(!run)break;
            LONG cmd=InterlockedExchange(&state->command,0);if(cmd){switch(cmd){case 1:scene.Resize();break;case 2:scene.Recreate();break;case 3:scene.repeatSpace=false;Check(scene.swap->SetColorSpace1(DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709));break;case 4:run=false;break;case 5:scene.repeatSpace=false;break;case 6:scene.repeatSpace=true;break;case 7:Check(scene.swap->SetColorSpace1(scene.space));break;
            case 8:state->controlHr=scene.swap->SetFullscreenState(TRUE,nullptr);if(SUCCEEDED(state->controlHr))scene.Resize(scene.width,scene.height);break;
            case 9:state->controlHr=scene.swap->SetFullscreenState(FALSE,nullptr);if(SUCCEEDED(state->controlHr))scene.Resize(scene.width,scene.height);break;
            case 10:{MONITORINFO info{sizeof(info)};GetMonitorInfoW(MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST),&info);SetWindowLongPtrW(window,GWL_STYLE,WS_POPUP|WS_VISIBLE);SetWindowPos(window,HWND_TOP,info.rcMonitor.left,info.rcMonitor.top,info.rcMonitor.right-info.rcMonitor.left,info.rcMonitor.bottom-info.rcMonitor.top,SWP_FRAMECHANGED|SWP_SHOWWINDOW);state->windowMode=1;break;}
            case 11:SetWindowLongPtrW(window,GWL_STYLE,WS_OVERLAPPEDWINDOW|WS_VISIBLE);SetWindowPos(window,HWND_TOP,100,100,660,420,SWP_FRAMECHANGED|SWP_SHOWWINDOW);state->windowMode=0;break;
            case 12:ShowWindow(window,SW_MINIMIZE);break;
            case 13:ShowWindow(window,SW_RESTORE);SetForegroundWindow(window);break;
            case 14:scene.Resize(1280,720);break;
            case 15:scene.Resize(1920,1080);break;
            case 16:scene.Resize(3840,2160);break;
            case 17:state->rate=60;break;case 18:state->rate=30;break;
            case 20:scene.mode=L"sdr";scene.Recreate();break;case 21:scene.mode=L"sdr10";scene.Recreate();break;case 22:scene.mode=L"pq";scene.Recreate();break;case 23:scene.mode=L"fp16";scene.Recreate();break;
            case 24:scene.repeatSpace=false;state->colorSpace=DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020;Check(scene.swap->SetColorSpace1(DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020));break;
            default:throw E_INVALIDARG;}InterlockedIncrement(&state->completed);}
            if(!run)break;LARGE_INTEGER frameStarted{},frameEnded{};QueryPerformanceCounter(&frameStarted);BOOL full=FALSE;scene.swap->GetFullscreenState(&full,nullptr);state->fullscreen=full?1:0;if(!IsIconic(window))scene.Frame();QueryPerformanceCounter(&frameEnded);LONGLONG remaining=static_cast<LONGLONG>(10000000.0/(state->rate?state->rate:10)-double(frameEnded.QuadPart-frameStarted.QuadPart)*10000000.0/clockFrequency.QuadPart);if(remaining>0){LARGE_INTEGER due{};due.QuadPart=-remaining;if(pacing&&SetWaitableTimer(pacing,&due,0,nullptr,nullptr,FALSE))WaitForSingleObject(pacing,1000);else Sleep(DWORD(remaining/10000));}else SwitchToThread();
        }scene.swap->SetFullscreenState(FALSE,nullptr);state->status=2;
    }catch(HRESULT hr){state->presentHr=hr;state->status=UINT(-1);result=1;}catch(...){state->presentHr=E_FAIL;state->status=UINT(-1);result=1;}
    if(pacing)CloseHandle(pacing);if(window&&IsWindow(window))DestroyWindow(window);UnmapViewOfFile(state);CloseHandle(map);return result;
}
