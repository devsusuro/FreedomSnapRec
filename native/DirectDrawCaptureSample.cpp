#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <ddraw.h>
#include <d3d.h>
#include <wrl/client.h>
#include <string>
#include <vector>
using Microsoft::WRL::ComPtr;
struct DrawStats {DWORD magic,bytes;UINT64 window;LONG status,hr,version,renderer;UINT64 frames,calls,failures,cycles;DWORD changed,reserved;};
static_assert(sizeof(DrawStats)==72);
static DrawStats* stats{};
using FixtureBlt=HRESULT(STDMETHODCALLTYPE*)(void*,RECT*,void*,RECT*,DWORD,DDBLTFX*);
static FixtureBlt overlayNext{};static void** overlayTable{};static thread_local unsigned overlayDepth{};
static HRESULT STDMETHODCALLTYPE OverlayBlt(void* d,RECT* dr,void* s,RECT* sr,DWORD flags,DDBLTFX* fx){
    if(stats)++stats->calls;if(++overlayDepth>8){if(stats)++stats->cycles;--overlayDepth;return E_FAIL;}
    HRESULT hr=overlayNext(d,dr,s,sr,flags,fx);--overlayDepth;if(FAILED(hr)&&stats){++stats->failures;stats->hr=hr;}return hr;
}
struct DrawFixture {
    HANDLE map{};DrawFixture(){wchar_t name[120];swprintf_s(name,L"Local\\SnapRec.DrawFixture.%lu",GetCurrentProcessId());map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(DrawStats),name);
        if(map)stats=static_cast<DrawStats*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(DrawStats)));if(stats){*stats={};stats->magic=0x44465831;stats->bytes=sizeof(DrawStats);}}
    ~DrawFixture(){if(overlayTable){DWORD old{};if(VirtualProtect(overlayTable+5,sizeof(void*),PAGE_READWRITE,&old)){if(overlayTable[5]==reinterpret_cast<void*>(&OverlayBlt))overlayTable[5]=reinterpret_cast<void*>(overlayNext);DWORD ignored;VirtualProtect(overlayTable+5,sizeof(void*),old,&ignored);}}
        if(stats)UnmapViewOfFile(stats);stats=nullptr;if(map)CloseHandle(map);}
};
static void InstallOverlay(void* primary){
    if(!GetEnvironmentVariableW(L"SNAPREC_TEST_OVERLAY",nullptr,0)||!primary)return;overlayTable=*reinterpret_cast<void***>(primary);overlayNext=reinterpret_cast<FixtureBlt>(overlayTable[5]);
    DWORD old{};if(!VirtualProtect(overlayTable+5,sizeof(void*),PAGE_READWRITE,&old))return;overlayTable[5]=reinterpret_cast<void*>(&OverlayBlt);DWORD ignored;VirtualProtect(overlayTable+5,sizeof(void*),old,&ignored);
}
static bool resizeRequested=false;
static LRESULT CALLBACK WindowProc(HWND w,UINT m,WPARAM a,LPARAM b){
    if(m==WM_APP+29){resizeRequested=true;return 0;}
    if(m==WM_CLOSE){DestroyWindow(w);return 0;}
    if(m==WM_DESTROY){PostQuitMessage(0);return 0;}
    return DefWindowProcW(w,m,a,b);
}
struct Renderer {
    HWND window{};int version=7;bool red=false,threeD=false;UINT width=640,height=360;
    ComPtr<IDirectDraw> draw1;ComPtr<IDirectDraw2> draw2;ComPtr<IDirectDraw4> draw4;ComPtr<IDirectDraw7> draw7;
    ComPtr<IDirectDrawSurface> primary1,back1;
    ComPtr<IDirectDrawSurface2> primary2,back2;ComPtr<IDirectDrawSurface3> primary3,back3;
    ComPtr<IDirectDrawSurface4> primary4,back4;ComPtr<IDirectDrawSurface7> primary7,back7;
    ComPtr<IDirectDrawClipper> clipper;
    std::wstring originalMode;HMODULE video{};HANDLE draw{};
    bool Original(HDC dc,RECT area){
        if(originalMode.empty())return false;constexpr int w=320,h=240;BITMAPINFO info{};info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);info.bmiHeader.biWidth=w;info.bmiHeader.biHeight=(originalMode==L"bottom"||originalMode==L"drawdib")?h:-h;info.bmiHeader.biPlanes=1;info.bmiHeader.biBitCount=originalMode==L"rgb24"?24:32;std::vector<BYTE> pixels(w*h*(info.bmiHeader.biBitCount/8));
        for(int y=0;y<h;y++)for(int x=0;x<w;x++){auto p=pixels.data()+(y*w+x)*(info.bmiHeader.biBitCount/8);p[0]=red?26:230;p[1]=38;p[2]=red?230:26;if(info.bmiHeader.biBitCount==32)p[3]=255;if(originalMode==L"pattern"){p[0]=(x&1)?230:26;p[2]=(x&1)?26:230;}}
        int dw=originalMode==L"small"?64:area.right-area.left,dh=originalMode==L"small"?48:area.bottom-area.top;int sw=originalMode==L"clipped"?160:w;
        if(originalMode==L"memory"){
            HDC memory=CreateCompatibleDC(dc);void* bits{};auto bitmap=CreateDIBSection(dc,&info,DIB_RGB_COLORS,&bits,nullptr,0);auto previous=SelectObject(memory,bitmap);memcpy(bits,pixels.data(),pixels.size());StretchBlt(dc,area.left,area.top,dw,dh,memory,0,0,w,h,SRCCOPY);SelectObject(memory,previous);DeleteObject(bitmap);DeleteDC(memory);
        }else if(originalMode==L"drawdib"){
            auto function=reinterpret_cast<BOOL(WINAPI*)(HANDLE,HDC,int,int,int,int,LPBITMAPINFOHEADER,LPVOID,int,int,int,int,UINT)>(GetProcAddress(video,"DrawDibDraw"));if(function)function(draw,dc,area.left,area.top,dw,dh,&info.bmiHeader,pixels.data(),0,0,w,h,0);
        }else StretchDIBits(dc,area.left,area.top,dw,dh,0,0,sw,h,pixels.data(),&info,DIB_RGB_COLORS,SRCCOPY);
        return true;
    }
    ComPtr<IDirect3D7> d3d7;ComPtr<IDirect3DDevice7> device7;
    ComPtr<IDirect3D3> d3d3;ComPtr<IDirect3DDevice3> device3;ComPtr<IDirect3DViewport3> viewport3;
    ComPtr<IDirect3D2> d3d2;ComPtr<IDirect3DDevice2> device2;ComPtr<IDirect3DViewport2> viewport2;ComPtr<IDirect3DMaterial2> material2;
    ComPtr<IDirect3D> d3d1;ComPtr<IDirect3DDevice> device1;ComPtr<IDirect3DViewport> viewport1;ComPtr<IDirect3DMaterial> material1;
    ~Renderer(){
        if(draw&&video){auto close=reinterpret_cast<BOOL(WINAPI*)(HANDLE)>(GetProcAddress(video,"DrawDibClose"));if(close)close(draw);}if(video)FreeLibrary(video);
        if(device3&&viewport3)device3->DeleteViewport(viewport3.Get());
        if(device2&&viewport2)device2->DeleteViewport(viewport2.Get());
        if(device1&&viewport1)device1->DeleteViewport(viewport1.Get());
    }
    HRESULT Init(HWND w,int v,bool color,bool use3d){
        window=w;version=v;red=color;threeD=use3d;HRESULT hr;
        wchar_t mode[32]{};GetEnvironmentVariableW(L"SNAPREC_ORIGINAL_MODE",mode,32);originalMode=mode;
        if(originalMode==L"drawdib"){video=LoadLibraryW(L"msvfw32.dll");if(video){auto open=reinterpret_cast<HANDLE(WINAPI*)()>(GetProcAddress(video,"DrawDibOpen"));if(open)draw=open();}}
        if(version==7){hr=DirectDrawCreateEx(nullptr,reinterpret_cast<void**>(draw7.GetAddressOf()),IID_IDirectDraw7,nullptr);
            if(FAILED(hr)||FAILED(hr=draw7->SetCooperativeLevel(w,DDSCL_NORMAL)))return hr;
            DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);desc.dwFlags=DDSD_CAPS;desc.ddsCaps.dwCaps=DDSCAPS_PRIMARYSURFACE;
            if(FAILED(hr=draw7->CreateSurface(&desc,&primary7,nullptr)))return hr;
            hr=draw7->CreateClipper(0,&clipper,nullptr);
        }else{
            hr=DirectDrawCreate(nullptr,&draw1,nullptr);if(FAILED(hr)||FAILED(hr=draw1->SetCooperativeLevel(w,DDSCL_NORMAL)))return hr;
            if(version==6){if(FAILED(hr=draw1->QueryInterface(IID_IDirectDraw4,&draw4)))return hr;
                DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);desc.dwFlags=DDSD_CAPS;desc.ddsCaps.dwCaps=DDSCAPS_PRIMARYSURFACE;
                hr=draw4->CreateSurface(&desc,&primary4,nullptr);
            }else{
                DDSURFACEDESC desc{};desc.dwSize=sizeof(desc);desc.dwFlags=DDSD_CAPS;desc.ddsCaps.dwCaps=DDSCAPS_PRIMARYSURFACE;
                if(version!=1){if(FAILED(hr=draw1->QueryInterface(IID_IDirectDraw2,&draw2)))return hr;hr=draw2->CreateSurface(&desc,&primary1,nullptr);}
                else hr=draw1->CreateSurface(&desc,&primary1,nullptr);
                if(SUCCEEDED(hr)&&version==5)hr=primary1->QueryInterface(IID_IDirectDrawSurface3,&primary3);
                if(SUCCEEDED(hr)&&version==3)hr=primary1->QueryInterface(IID_IDirectDrawSurface2,&primary2);
            }
            if(FAILED(hr))return hr;hr=draw1->CreateClipper(0,&clipper,nullptr);
        }
        if(FAILED(hr)||FAILED(hr=clipper->SetHWnd(0,w)))return hr;
        if(primary7)hr=primary7->SetClipper(clipper.Get());else if(primary4)hr=primary4->SetClipper(clipper.Get());else hr=primary1->SetClipper(clipper.Get());
        return FAILED(hr)?hr:CreateBack();
    }
    HRESULT CreateBack(){
        if(device3&&viewport3)device3->DeleteViewport(viewport3.Get());
        if(device2&&viewport2)device2->DeleteViewport(viewport2.Get());
        if(device1&&viewport1)device1->DeleteViewport(viewport1.Get());
        viewport3.Reset();viewport2.Reset();material2.Reset();device7.Reset();device3.Reset();device2.Reset();d3d7.Reset();d3d3.Reset();d3d2.Reset();
        viewport1.Reset();material1.Reset();device1.Reset();d3d1.Reset();
        back7.Reset();back4.Reset();back3.Reset();back2.Reset();back1.Reset();HRESULT hr;
        DWORD caps=DDSCAPS_OFFSCREENPLAIN|(threeD?DDSCAPS_3DDEVICE:DDSCAPS_SYSTEMMEMORY);
        if(version==7){DDSURFACEDESC2 d{};d.dwSize=sizeof(d);d.dwFlags=DDSD_CAPS|DDSD_WIDTH|DDSD_HEIGHT;
            d.dwWidth=width;d.dwHeight=height;d.ddsCaps.dwCaps=caps;hr=draw7->CreateSurface(&d,&back7,nullptr);
        }else if(version==6){DDSURFACEDESC2 d{};d.dwSize=sizeof(d);d.dwFlags=DDSD_CAPS|DDSD_WIDTH|DDSD_HEIGHT;
            d.dwWidth=width;d.dwHeight=height;d.ddsCaps.dwCaps=caps;hr=draw4->CreateSurface(&d,&back4,nullptr);
        }else{DDSURFACEDESC d{};d.dwSize=sizeof(d);d.dwFlags=DDSD_CAPS|DDSD_WIDTH|DDSD_HEIGHT;
            d.dwWidth=width;d.dwHeight=height;d.ddsCaps.dwCaps=caps;
            hr=draw2?draw2->CreateSurface(&d,&back1,nullptr):draw1->CreateSurface(&d,&back1,nullptr);
            if(SUCCEEDED(hr)&&version==5)hr=back1->QueryInterface(IID_IDirectDrawSurface3,&back3);
            if(SUCCEEDED(hr)&&version==3)hr=back1->QueryInterface(IID_IDirectDrawSurface2,&back2);
        }
        if(FAILED(hr)||!threeD)return hr;
        if(version==7){
            if(FAILED(hr=draw7->QueryInterface(IID_IDirect3D7,&d3d7))||FAILED(hr=d3d7->CreateDevice(IID_IDirect3DHALDevice,back7.Get(),&device7)))return hr;
            D3DVIEWPORT7 viewport{0,0,width,height,0,1};return device7->SetViewport(&viewport);
        }
        D3DVIEWPORT2 viewport{};viewport.dwSize=sizeof(viewport);viewport.dwWidth=width;viewport.dwHeight=height;
        viewport.dvClipX=-1;viewport.dvClipY=1;viewport.dvClipWidth=2;viewport.dvClipHeight=2;viewport.dvMaxZ=1;
        if(version==6){
            if(FAILED(hr=draw4->QueryInterface(IID_IDirect3D3,&d3d3))||FAILED(hr=d3d3->CreateDevice(IID_IDirect3DHALDevice,back4.Get(),&device3,nullptr))||
                FAILED(hr=d3d3->CreateViewport(&viewport3,nullptr))||FAILED(hr=device3->AddViewport(viewport3.Get()))||
                FAILED(hr=viewport3->SetViewport2(&viewport)))return hr;
            return device3->SetCurrentViewport(viewport3.Get());
        }
        if(version==5){
            if(FAILED(hr=draw2->QueryInterface(IID_IDirect3D2,&d3d2))||FAILED(hr=d3d2->CreateDevice(IID_IDirect3DHALDevice,back1.Get(),&device2))||
                FAILED(hr=d3d2->CreateViewport(&viewport2,nullptr))||FAILED(hr=device2->AddViewport(viewport2.Get()))||
                FAILED(hr=viewport2->SetViewport2(&viewport))||FAILED(hr=device2->SetCurrentViewport(viewport2.Get()))||
                FAILED(hr=d3d2->CreateMaterial(&material2,nullptr)))return hr;
            D3DMATERIAL material{};material.dwSize=sizeof(material);material.diffuse.r=red?.9f:.1f;material.diffuse.g=.15f;
            material.diffuse.b=red?.1f:.9f;material.diffuse.a=1;
            D3DMATERIALHANDLE handle{};
            if(FAILED(hr=material2->SetMaterial(&material))||FAILED(hr=material2->GetHandle(device2.Get(),&handle)))return hr;
            return viewport2->SetBackground(handle);
        }
        if(version==2||version==3){
            if(FAILED(hr=draw1->QueryInterface(IID_IDirect3D,&d3d1))||FAILED(hr=back1->QueryInterface(IID_IDirect3DHALDevice,&device1))||
                FAILED(hr=d3d1->CreateViewport(&viewport1,nullptr))||FAILED(hr=device1->AddViewport(viewport1.Get()))||
                FAILED(hr=d3d1->CreateMaterial(&material1,nullptr)))return hr;
            D3DVIEWPORT old{};old.dwSize=sizeof(old);old.dwWidth=width;old.dwHeight=height;
            old.dvScaleX=width/2.f;old.dvScaleY=height/2.f;old.dvMaxX=1;old.dvMaxY=1;old.dvMaxZ=1;
            if(FAILED(hr=viewport1->SetViewport(&old)))return hr;
            D3DMATERIAL material{};material.dwSize=sizeof(material);material.diffuse.r=red?.9f:.1f;material.diffuse.g=.15f;
            material.diffuse.b=red?.1f:.9f;material.diffuse.a=1;D3DMATERIALHANDLE handle{};
            if(FAILED(hr=material1->SetMaterial(&material))||FAILED(hr=material1->GetHandle(device1.Get(),&handle)))return hr;
            return viewport1->SetBackground(handle);
        }
        return E_NOTIMPL;
    }
    HRESULT Frame(){
        DWORD color=red?0x00e6261a:0x001a26e6;HRESULT hr;
        if(stats&&(stats->reserved&64)){
            HDC dc{};
            if(primary7)hr=primary7->GetDC(&dc);else if(primary4)hr=primary4->GetDC(&dc);else if(primary3)hr=primary3->GetDC(&dc);else if(primary2)hr=primary2->GetDC(&dc);else hr=primary1->GetDC(&dc);
            if(FAILED(hr))return hr;RECT area{};GetClientRect(window,&area);POINT origin{};ClientToScreen(window,&origin);OffsetRect(&area,origin.x,origin.y);
            HBRUSH brush=CreateSolidBrush((stats->reserved&128)?RGB(255,0,255):red?RGB(230,38,26):RGB(26,38,230));FillRect(dc,&area,brush);DeleteObject(brush);
            if(!(stats->reserved&256))Original(dc,area);
            if(primary7)return primary7->ReleaseDC(dc);if(primary4)return primary4->ReleaseDC(dc);if(primary3)return primary3->ReleaseDC(dc);if(primary2)return primary2->ReleaseDC(dc);return primary1->ReleaseDC(dc);
        }
        D3DRECT clearRect{0,0,static_cast<LONG>(width),static_cast<LONG>(height)};
        if(device7){device7->BeginScene();hr=device7->Clear(0,nullptr,D3DCLEAR_TARGET,color,1,0);device7->EndScene();}
        else if(device3){device3->BeginScene();hr=viewport3->Clear2(1,&clearRect,D3DCLEAR_TARGET,color,1,0);device3->EndScene();}
        else if(device2){device2->BeginScene();hr=viewport2->Clear(1,&clearRect,D3DCLEAR_TARGET);device2->EndScene();}
        else if(device1){device1->BeginScene();hr=viewport1->Clear(1,&clearRect,D3DCLEAR_TARGET);device1->EndScene();}
        else{DDBLTFX fill{};fill.dwSize=sizeof(fill);fill.dwFillColor=color;
            if(back7)hr=back7->Blt(nullptr,nullptr,nullptr,DDBLT_COLORFILL|DDBLT_WAIT,&fill);
            else if(back4)hr=back4->Blt(nullptr,nullptr,nullptr,DDBLT_COLORFILL|DDBLT_WAIT,&fill);
            else if(back3)hr=back3->Blt(nullptr,nullptr,nullptr,DDBLT_COLORFILL|DDBLT_WAIT,&fill);
            else if(back2)hr=back2->Blt(nullptr,nullptr,nullptr,DDBLT_COLORFILL|DDBLT_WAIT,&fill);
            else hr=back1->Blt(nullptr,nullptr,nullptr,DDBLT_COLORFILL|DDBLT_WAIT,&fill);
        }
        if(FAILED(hr))return hr;RECT client{};GetClientRect(window,&client);POINT point{};ClientToScreen(window,&point);
        OffsetRect(&client,point.x,point.y);
        if(stats&&(stats->reserved&16)&&primary7){DDBLTFX clear{};clear.dwSize=sizeof(clear);clear.dwFillColor=0x00ff00ff;primary7->Blt(&client,nullptr,nullptr,DDBLT_COLORFILL|DDBLT_WAIT,&clear);Sleep(3);}
        if(primary7)return primary7->Blt(&client,back7.Get(),nullptr,DDBLT_WAIT,nullptr);
        if(primary4)return primary4->Blt(&client,back4.Get(),nullptr,DDBLT_WAIT,nullptr);
        if(primary3)return primary3->Blt(&client,back3.Get(),nullptr,DDBLT_WAIT,nullptr);
        if(primary2)return primary2->Blt(&client,back2.Get(),nullptr,DDBLT_WAIT,nullptr);
        return primary1->Blt(&client,back1.Get(),nullptr,DDBLT_WAIT,nullptr);
    }
};
int WINAPI wWinMain(HINSTANCE instance,HINSTANCE,LPWSTR args,int){
    DrawFixture fixture;wchar_t api[32]{};GetEnvironmentVariableW(L"SNAPREC_DRAW_API",api,32);int version=_wtoi(api);if(!version)version=7;
    bool red=wcsstr(args,L"red")!=nullptr,threeD=wcsstr(api,L"3d")!=nullptr;
    WNDCLASSW cls{};cls.lpfnWndProc=WindowProc;cls.hInstance=instance;cls.lpszClassName=L"SnapRecDirectDrawSample";RegisterClassW(&cls);
    RECT rect{0,0,640,360};AdjustWindowRect(&rect,WS_OVERLAPPEDWINDOW,FALSE);
    std::wstring title=L"SnapRec DirectDraw "+std::to_wstring(version)+(red?L" RED":L" BLUE");
    HWND window=CreateWindowW(cls.lpszClassName,title.c_str(),WS_OVERLAPPEDWINDOW,40,60,rect.right-rect.left,rect.bottom-rect.top,nullptr,nullptr,instance,nullptr);
    if(!window)return 1;Renderer renderer;HRESULT hr=renderer.Init(window,version,red,threeD);
    if(stats){stats->window=reinterpret_cast<UINT64>(window);stats->version=version;stats->renderer=renderer.device7?7:renderer.device3?3:renderer.device2?2:renderer.device1?1:0;stats->hr=hr;stats->status=SUCCEEDED(hr)?1:-1;}
    if(FAILED(hr)){Sleep(600);wchar_t msg[100];swprintf_s(msg,L"DirectDraw sample initialization failed 0x%08lX\n",hr);OutputDebugStringW(msg);return 10;}
    InstallOverlay(renderer.primary7?static_cast<void*>(renderer.primary7.Get()):renderer.primary4?static_cast<void*>(renderer.primary4.Get()):renderer.primary3?static_cast<void*>(renderer.primary3.Get()):renderer.primary2?static_cast<void*>(renderer.primary2.Get()):static_cast<void*>(renderer.primary1.Get()));
    ShowWindow(window,SW_SHOWNOACTIVATE);MSG message{};bool running=true;
    // Fixture-only shared flags: 1=no message pump, 2=no new render frames,
    // 4=force a test color, 8=red (otherwise blue). Never used by production.
    while(running){DWORD control=stats?static_cast<DWORD>(InterlockedCompareExchange(reinterpret_cast<volatile LONG*>(&stats->reserved),0,0)):0;
        if(control&32)break; // fixture: return without WM_DESTROY, retain a live hook lease
        while(!(control&1)&&PeekMessageW(&message,GetEnvironmentVariableW(L"SNAPREC_SAMPLE_FILTERED_MESSAGES",nullptr,0)?window:nullptr,0,0,PM_REMOVE)){if(message.message==WM_QUIT){running=false;break;}TranslateMessage(&message);DispatchMessageW(&message);}
        if(!running)break;if(IsIconic(window)){Sleep(20);continue;}
        if(control&2){Sleep(16);continue;}
        if(control&4)renderer.red=(control&8)!=0;
        if(resizeRequested){resizeRequested=false;renderer.width=800;renderer.height=448;if(FAILED(renderer.CreateBack()))return 11;}
        if(overlayTable&&overlayTable[5]!=reinterpret_cast<void*>(&OverlayBlt)&&stats)stats->changed=1;HRESULT frame=renderer.Frame();if(stats){stats->hr=frame;if(SUCCEEDED(frame))++stats->frames;}if(FAILED(frame))return 12;Sleep(16);
    }
    return 0;
}
