#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <d3d10_1.h>
#include <d3d9.h>
#include <wrl/client.h>
#include <string>
#include "D3D8Abi.h"
using Microsoft::WRL::ComPtr;
static bool resizeRequested=false;
static LRESULT CALLBACK WindowProc(HWND w,UINT m,WPARAM a,LPARAM b){
    if(m==WM_APP+29){resizeRequested=true;return 0;}
    if(m==WM_CLOSE){DestroyWindow(w);return 0;}
    if(m==WM_DESTROY){PostQuitMessage(0);return 0;}
    return DefWindowProcW(w,m,a,b);
}

// Isolated overlay simulation; no injection into an actual game is performed here.
struct OverlayState {UINT magic,bytes;UINT64 window;LONG64 frames,calls,cycles;LONG changed;};
OverlayState* overlayState;using OverlayNext=HRESULT(STDMETHODCALLTYPE*)(IDXGISwapChain*,UINT,UINT);
OverlayNext overlayNext;thread_local int overlayDepth;
static HRESULT STDMETHODCALLTYPE OverlayPresent(IDXGISwapChain* swap,UINT interval,UINT flags){
    if(++overlayDepth>8){InterlockedIncrement64(&overlayState->cycles);--overlayDepth;return E_FAIL;}
    InterlockedIncrement64(&overlayState->calls);auto hr=overlayNext(swap,interval,flags);--overlayDepth;return hr;
}
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,LPWSTR args,int){
    wchar_t apiText[32]{};GetEnvironmentVariableW(L"SNAPREC_LEGACY_API",apiText,32);
    std::wstring api=apiText; if(api.empty())api=L"11";
    bool red=wcsstr(args,L"red")!=nullptr;
    bool tenbit=GetEnvironmentVariableW(L"SNAPREC_LEGACY_TENBIT",nullptr,0)>0;
    std::wstring title=L"SnapRec DX"+api+(red?L" RED":L" BLUE");
    WNDCLASSW cls{};cls.lpfnWndProc=WindowProc;cls.hInstance=instance;cls.lpszClassName=L"SnapRecLegacySample";
    RegisterClassW(&cls);RECT r{0,0,640,360};AdjustWindowRect(&r,WS_OVERLAPPEDWINDOW,FALSE);
    HWND w=CreateWindowW(cls.lpszClassName,title.c_str(),WS_OVERLAPPEDWINDOW,40,60,r.right-r.left,r.bottom-r.top,
        nullptr,nullptr,instance,nullptr);if(!w)return 1;
    ComPtr<IDXGISwapChain> swap;ComPtr<ID3D11Device> d11;ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D10Device> d10;ComPtr<IDirect3D9> api9;ComPtr<IDirect3D9Ex> api9ex;
    ComPtr<IDirect3DDevice9> d9;ComPtr<IDirect3DDevice9Ex> d9ex;
    ComPtr<ID3D11RenderTargetView> target11;ComPtr<ID3D10RenderTargetView> target10;
    void* a8{};void* d8{};
    D3DPRESENT_PARAMETERS p9{};p9.BackBufferWidth=640;p9.BackBufferHeight=360;p9.BackBufferFormat=D3DFMT_X8R8G8B8;
    p9.BackBufferCount=1;p9.SwapEffect=D3DSWAPEFFECT_DISCARD;p9.hDeviceWindow=w;p9.Windowed=TRUE;
    p9.PresentationInterval=D3DPRESENT_INTERVAL_IMMEDIATE;
    dx8::PresentParameters p8{640,360,22,1,0,1,w,TRUE,FALSE,0,0,0,0};
    HRESULT hr=E_FAIL;
    if(api==L"8"){
        HMODULE dll=LoadLibraryW(L"d3d8.dll");if(!dll)return 8;
        auto create=reinterpret_cast<void*(WINAPI*)(UINT)>(GetProcAddress(dll,"Direct3DCreate8"));
        if(create)a8=create(220);
        if(a8)hr=dx8::Call(a8,dx8::CreateDevice,UINT(0),int(1),w,DWORD(0x20),&p8,&d8);
    }else if(api==L"9"||api==L"9ex"){
        if(api==L"9ex"){
            hr=Direct3DCreate9Ex(D3D_SDK_VERSION,&api9ex);
            if(SUCCEEDED(hr))hr=api9ex->CreateDeviceEx(0,D3DDEVTYPE_HAL,w,D3DCREATE_SOFTWARE_VERTEXPROCESSING,&p9,nullptr,&d9ex);
            if(SUCCEEDED(hr))d9=d9ex;
        }else{api9.Attach(Direct3DCreate9(D3D_SDK_VERSION));if(api9)
            hr=api9->CreateDevice(0,D3DDEVTYPE_HAL,w,D3DCREATE_SOFTWARE_VERTEXPROCESSING,&p9,&d9);}
    }else{
        DXGI_SWAP_CHAIN_DESC desc{};desc.BufferDesc.Width=640;desc.BufferDesc.Height=360;
        desc.BufferDesc.Format=tenbit?DXGI_FORMAT_R10G10B10A2_UNORM:DXGI_FORMAT_R8G8B8A8_UNORM;desc.SampleDesc.Count=1;desc.BufferCount=1;
        desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.OutputWindow=w;desc.Windowed=TRUE;
        if(api==L"11")hr=D3D11CreateDeviceAndSwapChain(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,
            D3D11_SDK_VERSION,&desc,&swap,&d11,nullptr,&context);
        else if(api==L"10.1"){
            ComPtr<ID3D10Device1> device;hr=D3D10CreateDeviceAndSwapChain1(nullptr,D3D10_DRIVER_TYPE_HARDWARE,nullptr,0,
                D3D10_FEATURE_LEVEL_10_1,D3D10_1_SDK_VERSION,&desc,&swap,&device);d10=device;
        }else hr=D3D10CreateDeviceAndSwapChain(nullptr,D3D10_DRIVER_TYPE_HARDWARE,nullptr,0,D3D10_SDK_VERSION,&desc,&swap,&d10);
    }
    if(FAILED(hr)){wchar_t text[80];swprintf_s(text,L"Sample initialization failed 0x%08lX\n",hr);OutputDebugStringW(text);return 10;}

    if(!swap)return 11;
    auto name=L"Local\\SnapRec.OverlayFixture."+std::to_wstring(GetCurrentProcessId());
    HANDLE map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(OverlayState),name.c_str());
    overlayState=static_cast<OverlayState*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(OverlayState)));if(!overlayState)return 12;
    *overlayState={0x4f564c59,sizeof(OverlayState),reinterpret_cast<UINT64>(w)};
    auto entry=*reinterpret_cast<void***>(swap.Get())+8;overlayNext=reinterpret_cast<OverlayNext>(*entry);
    DWORD protection;if(!VirtualProtect(entry,sizeof(void*),PAGE_READWRITE,&protection))return 13;
    InterlockedExchangePointer(entry,reinterpret_cast<void*>(&OverlayPresent));DWORD ignored;VirtualProtect(entry,sizeof(void*),protection,&ignored);
    ShowWindow(w,SW_SHOWNOACTIVATE);
    MSG message{};bool running=true;
    while(running){
        while(PeekMessageW(&message,nullptr,0,0,PM_REMOVE)){if(message.message==WM_QUIT){running=false;break;}
            TranslateMessage(&message);DispatchMessageW(&message);}
        if(!running)break;if(IsIconic(w)){Sleep(20);continue;}
        if(resizeRequested){resizeRequested=false;target11.Reset();target10.Reset();
            if(swap){if(context)context->ClearState();if(d10)d10->ClearState();swap->ResizeBuffers(0,800,448,DXGI_FORMAT_UNKNOWN,0);}
            if(d9){p9.BackBufferWidth=800;p9.BackBufferHeight=448;if(d9ex)d9ex->ResetEx(&p9,nullptr);else d9->Reset(&p9);}
            if(d8){p8.width=800;p8.height=448;dx8::Call(d8,14,&p8);}
        }
        if(*entry!=reinterpret_cast<void*>(&OverlayPresent)){overlayState->changed=1;overlayNext=reinterpret_cast<OverlayNext>(*entry);}
        InterlockedIncrement64(&overlayState->frames);
        float color[4]{red?.9f:.1f,.15f,red?.1f:.9f,1};
        if(d11){if(!target11){ComPtr<ID3D11Texture2D> back;swap->GetBuffer(0,IID_PPV_ARGS(&back));d11->CreateRenderTargetView(back.Get(),nullptr,&target11);}
            context->ClearRenderTargetView(target11.Get(),color);swap->Present(0,0);
        }else if(d10){if(!target10){ComPtr<ID3D10Texture2D> back;swap->GetBuffer(0,IID_PPV_ARGS(&back));d10->CreateRenderTargetView(back.Get(),nullptr,&target10);}
            d10->ClearRenderTargetView(target10.Get(),color);swap->Present(0,0);
        }else if(d9){d9->Clear(0,nullptr,D3DCLEAR_TARGET,red?D3DCOLOR_XRGB(230,38,26):D3DCOLOR_XRGB(26,38,230),1,0);
            if(d9ex)d9ex->PresentEx(nullptr,nullptr,nullptr,nullptr,0);else d9->Present(nullptr,nullptr,nullptr,nullptr);
        }else if(d8){dx8::Call(d8,36,DWORD(0),static_cast<const RECT*>(nullptr),DWORD(1),DWORD(red?0xffe6261a:0xff1a26e6),float(1),DWORD(0));
            dx8::Call(d8,15,static_cast<const RECT*>(nullptr),static_cast<const RECT*>(nullptr),static_cast<HWND>(nullptr),static_cast<const RGNDATA*>(nullptr));}
        Sleep(16);
    }
    dx8::Release(d8);dx8::Release(a8);return 0;
}
