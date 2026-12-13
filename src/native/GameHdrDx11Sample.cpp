#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <dxgi1_4.h>
#include <wrl/client.h>
#include <string>
#include <cstdio>
#include <cstring>
using Microsoft::WRL::ComPtr;
namespace {
void Check(HRESULT hr){if(FAILED(hr))throw hr;}
struct State {UINT magic,bytes;UINT64 window;UINT status,format,colorSpace,support;LONG setHr,presentHr;UINT64 frames;UINT width,height;LONG command,completed;UINT reserved[4];UINT fullscreen,rate,windowMode;LONG controlHr;};
static_assert(sizeof(State)==96&&offsetof(State,frames)==40&&offsetof(State,command)==56);
LRESULT CALLBACK WindowProc(HWND w,UINT m,WPARAM a,LPARAM b){if(m==WM_CLOSE){DestroyWindow(w);return 0;}if(m==WM_DESTROY){PostQuitMessage(0);return 0;}return DefWindowProcW(w,m,a,b);}
struct Scene {
    HWND window;State* state;std::wstring mode;UINT vendor;bool repeatSpace=true,alphaZero=false;UINT width=318,height=190;DXGI_COLOR_SPACE_TYPE space{};
    ComPtr<ID3D11Device> device;ComPtr<ID3D11DeviceContext> context;ComPtr<IDXGISwapChain3> swap;ComPtr<ID3D11RenderTargetView> view;
    ComPtr<ID3D11VertexShader> vs;ComPtr<ID3D11PixelShader> ps;ComPtr<ID3D11Buffer> data;
    Scene(HWND w,State* s,const std::wstring& m,UINT v):window(w),state(s),mode(m),vendor(v){Create();}
    void Create(){
        ComPtr<IDXGIFactory2> factory;Check(CreateDXGIFactory1(IID_PPV_ARGS(&factory)));ComPtr<IDXGIAdapter1> selected;
        if(vendor)for(UINT i=0;;i++){ComPtr<IDXGIAdapter1> candidate;if(factory->EnumAdapters1(i,&candidate)==DXGI_ERROR_NOT_FOUND)break;DXGI_ADAPTER_DESC1 desc{};Check(candidate->GetDesc1(&desc));if(desc.VendorId==vendor){selected=candidate;break;}}
        if(vendor&&!selected)throw DXGI_ERROR_NOT_FOUND;
        Check(D3D11CreateDevice(selected.Get(),selected?D3D_DRIVER_TYPE_UNKNOWN:D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,&device,nullptr,&context));
        ComPtr<IDXGIDevice> dxgi;ComPtr<IDXGIAdapter> adapter;DXGI_ADAPTER_DESC gpu{};Check(device.As(&dxgi));Check(dxgi->GetAdapter(&adapter));Check(adapter->GetDesc(&gpu));state->reserved[0]=gpu.VendorId;state->reserved[1]=gpu.DeviceId;state->reserved[2]=gpu.AdapterLuid.LowPart;state->reserved[3]=UINT(gpu.AdapterLuid.HighPart);
        Check(factory->MakeWindowAssociation(window,DXGI_MWA_NO_ALT_ENTER));
        DXGI_SWAP_CHAIN_DESC1 desc{};desc.Width=width;desc.Height=height;desc.Format=mode==L"fp16"?DXGI_FORMAT_R16G16B16A16_FLOAT:(mode==L"pq"||mode==L"sdr10")?DXGI_FORMAT_R10G10B10A2_UNORM:DXGI_FORMAT_R8G8B8A8_UNORM;
        desc.Flags=DXGI_SWAP_CHAIN_FLAG_ALLOW_MODE_SWITCH;desc.SampleDesc.Count=1;desc.BufferCount=2;desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD;desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.AlphaMode=DXGI_ALPHA_MODE_IGNORE;
        ComPtr<IDXGISwapChain1> created;Check(factory->CreateSwapChainForHwnd(device.Get(),window,&desc,nullptr,nullptr,&created));Check(created.As(&swap));state->format=desc.Format;
        space=mode==L"fp16"?DXGI_COLOR_SPACE_RGB_FULL_G10_NONE_P709:mode==L"pq"?DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020:DXGI_COLOR_SPACE_RGB_FULL_G22_NONE_P709;
        state->colorSpace=space;state->support=0;Check(swap->CheckColorSpaceSupport(space,&state->support));state->setHr=swap->SetColorSpace1(space);Check(state->setHr);
        const char* vertex="float4 main(uint n:SV_VertexID):SV_Position{float2 p[3]={float2(-1,-1),float2(-1,3),float2(3,-1)};return float4(p[n],0,1);}";
        const char* pixel="cbuffer C:register(b0){float4 c[4];uint frame;uint width;uint height;uint pad;};float4 main(float4 p:SV_Position):SV_Target{if(p.y<16&&p.x<256){float v=((frame>>uint(p.x/16))&1)?c[3].x:0;return float4(v,v,v,1);}return c[(p.x>=width/2?1:0)+(p.y>=height/2?2:0)];}";
        ComPtr<ID3DBlob> v,p,error;Check(D3DCompile(vertex,strlen(vertex),nullptr,nullptr,nullptr,"main","vs_4_0",0,0,&v,&error));Check(D3DCompile(pixel,strlen(pixel),nullptr,nullptr,nullptr,"main","ps_4_0",0,0,&p,&error));
        Check(device->CreateVertexShader(v->GetBufferPointer(),v->GetBufferSize(),nullptr,&vs));Check(device->CreatePixelShader(p->GetBufferPointer(),p->GetBufferSize(),nullptr,&ps));
        D3D11_BUFFER_DESC cb{};cb.ByteWidth=80;cb.BindFlags=D3D11_BIND_CONSTANT_BUFFER;Check(device->CreateBuffer(&cb,nullptr,&data));state->width=width;state->height=height;
    }
    void Resize(UINT w=0,UINT h=0){view.Reset();context->ClearState();width=w?w:(width==318?320:318);height=h?h:(width==320?192:190);Check(swap->ResizeBuffers(2,width,height,DXGI_FORMAT_UNKNOWN,DXGI_SWAP_CHAIN_FLAG_ALLOW_MODE_SWITCH));state->width=width;state->height=height;}
    void Recreate(){view.Reset();context->ClearState();swap.Reset();context->Flush();data.Reset();vs.Reset();ps.Reset();context.Reset();device.Reset();Create();}
    void Frame(){
        if(repeatSpace){state->setHr=swap->SetColorSpace1(space);Check(state->setHr);}
        if(!view){ComPtr<ID3D11Texture2D> back;Check(swap->GetBuffer(0,IID_PPV_ARGS(&back)));Check(device->CreateRenderTargetView(back.Get(),nullptr,&view));}
        struct Data {float colors[16];UINT frame,width,height,pad;} values{};
        if(mode==L"fp16"){float c[16]{12.5f,12.5f,12.5f,1,4,1,.25f,1,-.125f,.5f,2,1,4,4,4,1};memcpy(values.colors,c,sizeof(c));}
        else{float c[16]{768.f/1023,768.f/1023,768.f/1023,1,800.f/1023,500.f/1023,200.f/1023,1,200.f/1023,500.f/1023,800.f/1023,1,768.f/1023,768.f/1023,768.f/1023,1};memcpy(values.colors,c,sizeof(c));}
        if(alphaZero)for(unsigned i=3;i<16;i+=4)values.colors[i]=0;
        values.frame=UINT(state->frames+1);values.width=width;values.height=height;context->UpdateSubresource(data.Get(),0,nullptr,&values,0,0);
        ID3D11RenderTargetView* rt=view.Get();context->OMSetRenderTargets(1,&rt,nullptr);D3D11_VIEWPORT vp{0,0,float(width),float(height),0,1};context->RSSetViewports(1,&vp);
        context->IASetPrimitiveTopology(D3D11_PRIMITIVE_TOPOLOGY_TRIANGLELIST);context->VSSetShader(vs.Get(),nullptr,0);context->PSSetShader(ps.Get(),nullptr,0);ID3D11Buffer* cb=data.Get();context->PSSetConstantBuffers(0,1,&cb);
        context->Draw(3,0);state->presentHr=swap->Present(0,0);Check(state->presentHr);state->frames=values.frame;
    }
};
}
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,LPWSTR args,int){
    SetErrorMode(SEM_FAILCRITICALERRORS|SEM_NOGPFAULTERRORBOX|SEM_NOOPENFILEERRORBOX);
    wchar_t name[100];swprintf_s(name,L"Local\\SnapRec.HdrDx11.State.%lu",GetCurrentProcessId());HANDLE map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(State),name);
    State* state=map?static_cast<State*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(State))):nullptr;if(!state)return 2;*state={};state->magic=0x32445248;state->bytes=sizeof(State);
    HWND window{};int result=0;HANDLE pacing=CreateWaitableTimerExW(nullptr,nullptr,CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,TIMER_ALL_ACCESS);LARGE_INTEGER clockFrequency{};QueryPerformanceFrequency(&clockFrequency);
    try{
        std::wstring arguments=args;bool once=arguments.find(L"once")!=std::wstring::npos;UINT vendor=arguments.find(L"AMD")!=std::wstring::npos?0x1002:arguments.find(L"NVIDIA")!=std::wstring::npos?0x10de:0;std::wstring mode=arguments.substr(0,arguments.find(L' '));if(mode!=L"fp16"&&mode!=L"pq"&&mode!=L"sdr"&&mode!=L"sdr10")throw E_INVALIDARG;
        WNDCLASSW cls{};cls.lpfnWndProc=WindowProc;cls.hInstance=instance;cls.lpszClassName=L"SnapRecHdrDx11Fixture";RegisterClassW(&cls);
        RECT rect{0,0,318,190};AdjustWindowRect(&rect,WS_OVERLAPPEDWINDOW,FALSE);window=CreateWindowW(cls.lpszClassName,L"SnapRec DX11 HDR fixture",WS_OVERLAPPEDWINDOW,100,100,rect.right-rect.left,rect.bottom-rect.top,nullptr,nullptr,instance,nullptr);if(!window)throw E_FAIL;
        state->window=reinterpret_cast<uintptr_t>(window);Scene scene(window,state,mode,vendor);state->rate=10;scene.repeatSpace=!once;scene.alphaZero=arguments.find(L"alpha0")!=std::wstring::npos;state->status=1;ShowWindow(window,SW_SHOWNOACTIVATE);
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
