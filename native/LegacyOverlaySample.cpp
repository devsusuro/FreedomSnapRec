#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <d3d11.h>
#include <d3d10_1.h>
#include <d3d9.h>
#include <wrl/client.h>
#include <string>
#include <cwctype>
#include "D3D8Abi.h"
using Microsoft::WRL::ComPtr;
static bool resizeRequested=false;
static LRESULT CALLBACK WindowProc(HWND w,UINT m,WPARAM a,LPARAM b){
    if(m==WM_APP+29){resizeRequested=true;return 0;}
    if(m==WM_CLOSE){DestroyWindow(w);return 0;}
    if(m==WM_DESTROY){PostQuitMessage(0);return 0;}
    return DefWindowProcW(w,m,a,b);
}

struct ProbeState {UINT magic,bytes;UINT64 window;LONG status,api,format,lastHr;LONG64 frames,calls,cycles,failures;UINT changed,reserved;};
static_assert(sizeof(ProbeState)==72);
ProbeState* probe;using PresentFn=HRESULT(STDMETHODCALLTYPE*)(void*,const RECT*,const RECT*,HWND,const RGNDATA*);
using PresentExFn=HRESULT(STDMETHODCALLTYPE*)(void*,const RECT*,const RECT*,HWND,const RGNDATA*,DWORD);
PresentFn next;PresentExFn nextEx;thread_local unsigned depth;
HRESULT STDMETHODCALLTYPE Overlay(void* d,const RECT* a,const RECT* b,HWND w,const RGNDATA* r){
    if(++depth>8){++probe->cycles;--depth;return E_FAIL;}++probe->calls;auto hr=next(d,a,b,w,r);if(FAILED(hr))++probe->failures;probe->lastHr=hr;--depth;return hr;
}
HRESULT STDMETHODCALLTYPE OverlayEx(void* d,const RECT* a,const RECT* b,HWND w,const RGNDATA* r,DWORD flags){
    if(++depth>8){++probe->cycles;--depth;return E_FAIL;}++probe->calls;auto hr=nextEx(d,a,b,w,r,flags);if(FAILED(hr))++probe->failures;probe->lastHr=hr;--depth;return hr;
}
void PatchOverlay(void** entry,void* callback){DWORD old;if(!VirtualProtect(entry,sizeof(void*),PAGE_READWRITE,&old))return;InterlockedExchangePointer(entry,callback);DWORD ignored;VirtualProtect(entry,sizeof(void*),old,&ignored);}
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,LPWSTR args,int){
    wchar_t apiText[32]{};GetEnvironmentVariableW(L"SNAPREC_LEGACY_API",apiText,32);
    std::wstring api=apiText; if(api.empty())api=L"11";for(auto& c:api)c=static_cast<wchar_t>(std::towlower(c));
    bool red=wcsstr(args,L"red")!=nullptr;
    std::wstring title=L"SnapRec DX"+api+(red?L" RED":L" BLUE");
    WNDCLASSW cls{};cls.lpfnWndProc=WindowProc;cls.hInstance=instance;cls.lpszClassName=L"SnapRecLegacySample";
    RegisterClassW(&cls);RECT r{0,0,640,360};AdjustWindowRect(&r,WS_OVERLAPPEDWINDOW,FALSE);
    HWND w=CreateWindowW(cls.lpszClassName,title.c_str(),WS_OVERLAPPEDWINDOW,40,60,r.right-r.left,r.bottom-r.top,
        nullptr,nullptr,instance,nullptr);if(!w)return 1;
    auto name=L"Local\\SnapRec.LegacyFixture."+std::to_wstring(GetCurrentProcessId());HANDLE map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(ProbeState),name.c_str());
    probe=static_cast<ProbeState*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(ProbeState)));if(!probe)return 12;*probe={0x4c465831,sizeof(ProbeState),reinterpret_cast<UINT64>(w)};
    ComPtr<IDXGISwapChain> swap;ComPtr<ID3D11Device> d11;ComPtr<ID3D11DeviceContext> context;
    ComPtr<ID3D10Device> d10;ComPtr<IDirect3D9> api9;ComPtr<IDirect3D9Ex> api9ex;
    ComPtr<IDirect3DDevice9> d9;ComPtr<IDirect3DDevice9Ex> d9ex;
    ComPtr<ID3D11RenderTargetView> target11;ComPtr<ID3D10RenderTargetView> target10;
    void* a8{};void* d8{};
    D3DPRESENT_PARAMETERS p9{};p9.BackBufferWidth=640;p9.BackBufferHeight=360;p9.BackBufferFormat=D3DFMT_X8R8G8B8;
    p9.BackBufferCount=1;p9.SwapEffect=D3DSWAPEFFECT_DISCARD;p9.hDeviceWindow=w;p9.Windowed=TRUE;
    p9.PresentationInterval=D3DPRESENT_INTERVAL_IMMEDIATE;
    dx8::PresentParameters p8{640,360,22,1,0,1,w,TRUE,FALSE,0,0,0,0};
    wchar_t formatText[32]{};if(GetEnvironmentVariableW(L"SNAPREC_BACKBUFFER_FORMAT",formatText,32)){p9.BackBufferFormat=static_cast<D3DFORMAT>(_wtoi(formatText));p8.format=_wtoi(formatText);}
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
        desc.BufferDesc.Format=DXGI_FORMAT_R8G8B8A8_UNORM;desc.SampleDesc.Count=1;desc.BufferCount=1;
        desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.OutputWindow=w;desc.Windowed=TRUE;
        if(api==L"11")hr=D3D11CreateDeviceAndSwapChain(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,
            D3D11_SDK_VERSION,&desc,&swap,&d11,nullptr,&context);
        else if(api==L"10.1"){
            ComPtr<ID3D10Device1> device;hr=D3D10CreateDeviceAndSwapChain1(nullptr,D3D10_DRIVER_TYPE_HARDWARE,nullptr,0,
                D3D10_FEATURE_LEVEL_10_1,D3D10_1_SDK_VERSION,&desc,&swap,&device);d10=device;
        }else hr=D3D10CreateDeviceAndSwapChain(nullptr,D3D10_DRIVER_TYPE_HARDWARE,nullptr,0,D3D10_SDK_VERSION,&desc,&swap,&d10);
    }
    if(FAILED(hr)){probe->lastHr=hr;probe->status=-1;Sleep(600);return 10;}
    probe->api=d8?8:d9ex?91:d9?9:d11?11:api==L"10.1"?101:10;
    if(d9){ComPtr<IDirect3DSurface9> source;D3DSURFACE_DESC desc{};if(SUCCEEDED(d9->GetBackBuffer(0,0,D3DBACKBUFFER_TYPE_MONO,&source))&&SUCCEEDED(source->GetDesc(&desc)))probe->format=desc.Format;}
    if(d8){void* source{};dx8::SurfaceDesc desc{};if(SUCCEEDED(dx8::Call(d8,16,UINT(0),int(0),&source))){if(SUCCEEDED(dx8::Call(source,8,&desc)))probe->format=desc.format;dx8::Release(source);}}
    bool overlay=GetEnvironmentVariableW(L"SNAPREC_TEST_OVERLAY",nullptr,0)>0;
    void** entry{};void** exEntry{};
    if(overlay&&(d8||d9)){auto object=d8?d8:static_cast<void*>(d9.Get());entry=*reinterpret_cast<void***>(object)+(d8?15:17);next=reinterpret_cast<PresentFn>(*entry);PatchOverlay(entry,reinterpret_cast<void*>(&Overlay));
        if(d9ex){exEntry=*reinterpret_cast<void***>(d9ex.Get())+121;nextEx=reinterpret_cast<PresentExFn>(*exEntry);PatchOverlay(exEntry,reinterpret_cast<void*>(&OverlayEx));}}
    probe->status=1;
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
        if(entry&&*entry!=reinterpret_cast<void*>(&Overlay)){probe->changed=1;next=reinterpret_cast<PresentFn>(*entry);}
        if(exEntry&&*exEntry!=reinterpret_cast<void*>(&OverlayEx)){probe->changed=1;nextEx=reinterpret_cast<PresentExFn>(*exEntry);}
        ++probe->frames;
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
