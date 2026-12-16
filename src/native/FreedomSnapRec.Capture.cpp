#include <windows.h>
#include <roapi.h>
#include <d3d11.h>
#include <d3d11_4.h>
#include <dxgi1_2.h>
#include <windows.graphics.capture.interop.h>
#include <windows.graphics.directx.direct3d11.interop.h>
#include <winrt/Windows.Foundation.h>
#include <winrt/Windows.Graphics.Capture.h>
#include <winrt/Windows.Graphics.DirectX.h>
#include <winrt/Windows.Graphics.DirectX.Direct3D11.h>
#include <cstring>
#include <memory>
#include <vector>
#include <wincodec.h>
#include <dwmapi.h>
#include "WindowClientBounds.h"
#include "CursorFrameClock.h"
#include "DesktopPointerShape.h"
using namespace winrt;
using namespace winrt::Windows::Graphics::Capture;
using namespace winrt::Windows::Graphics::DirectX;
using namespace winrt::Windows::Graphics::DirectX::Direct3D11;
using ::Windows::Graphics::DirectX::Direct3D11::IDirect3DDxgiInterfaceAccess;
thread_local int stage=0;

// Windows Imaging Component supplies PNG/JPEG; no FFmpeg or extra image tools.
extern "C" __declspec(dllexport) int __cdecl rr_save_image(const wchar_t* path,const unsigned char* pixels,int width,int height,int length,int jpeg,int quality,int sampling){
    if(!path||!pixels||width<=0||height<=0||width>16384||height>16384||(long long)width*height*4>length)return E_INVALIDARG;
    HRESULT initialized=CoInitializeEx(nullptr,COINIT_MULTITHREADED);
    if(FAILED(initialized)&&initialized!=RPC_E_CHANGED_MODE)return initialized;
    HRESULT result=S_OK;
    try{
        com_ptr<IWICImagingFactory> factory;check_hresult(CoCreateInstance(CLSID_WICImagingFactory,nullptr,CLSCTX_INPROC_SERVER,__uuidof(IWICImagingFactory),factory.put_void()));
        com_ptr<IWICStream> stream;check_hresult(factory->CreateStream(stream.put()));check_hresult(stream->InitializeFromFilename(path,GENERIC_WRITE));
        com_ptr<IWICBitmapEncoder> encoder;check_hresult(factory->CreateEncoder(jpeg?GUID_ContainerFormatJpeg:GUID_ContainerFormatPng,nullptr,encoder.put()));check_hresult(encoder->Initialize(stream.get(),WICBitmapEncoderNoCache));
        com_ptr<IWICBitmapFrameEncode> frame;com_ptr<IPropertyBag2> properties;check_hresult(encoder->CreateNewFrame(frame.put(),properties.put()));
        if(jpeg){
            if(quality<1||quality>100||(sampling!=444&&sampling!=422&&sampling!=420))throw hresult_error(E_INVALIDARG);
            PROPBAG2 keys[2]{};keys[0].pstrName=const_cast<wchar_t*>(L"ImageQuality");keys[1].pstrName=const_cast<wchar_t*>(L"JpegYCrCbSubsampling");
            VARIANT values[2]{};values[0].vt=VT_R4;values[0].fltVal=quality/100.0f;values[1].vt=VT_UI1;values[1].bVal=sampling==444?WICJpegYCrCbSubsampling444:sampling==422?WICJpegYCrCbSubsampling422:WICJpegYCrCbSubsampling420;
            check_hresult(properties->Write(2,keys,values));
        }else{
            PROPBAG2 key{};key.pstrName=const_cast<wchar_t*>(L"InterlaceOption");VARIANT value{};value.vt=VT_BOOL;value.boolVal=VARIANT_FALSE;check_hresult(properties->Write(1,&key,&value));
        }
        check_hresult(frame->Initialize(properties.get()));check_hresult(frame->SetSize(width,height));check_hresult(frame->SetResolution(96,96));
        WICPixelFormatGUID format=GUID_WICPixelFormat24bppBGR;check_hresult(frame->SetPixelFormat(&format));if(format!=GUID_WICPixelFormat24bppBGR)throw hresult_error(WINCODEC_ERR_UNSUPPORTEDPIXELFORMAT);
        com_ptr<IWICBitmap> bitmap;check_hresult(factory->CreateBitmapFromMemory(width,height,GUID_WICPixelFormat32bppBGRA,width*4,length,const_cast<BYTE*>(pixels),bitmap.put()));
        com_ptr<IWICFormatConverter> converter;check_hresult(factory->CreateFormatConverter(converter.put()));check_hresult(converter->Initialize(bitmap.get(),format,WICBitmapDitherTypeNone,nullptr,0,WICBitmapPaletteTypeCustom));
        check_hresult(frame->WriteSource(converter.get(),nullptr));check_hresult(frame->Commit());check_hresult(encoder->Commit());
    }catch(hresult_error const& e){result=e.code();}catch(...){result=E_FAIL;}
    if(SUCCEEDED(initialized))CoUninitialize();return result;
}

struct CaptureResumeTime {
    long long qpc=0,wgc=0;
    void set(long long timestamp){
        LARGE_INTEGER frequency{};check_bool(QueryPerformanceFrequency(&frequency));
        constexpr long long ticksPerSecond=10000000;
        auto rate=frequency.QuadPart;
        qpc=timestamp;
        wgc=(timestamp/rate)*ticksPerSecond+((timestamp%rate)*ticksPerSecond+rate-1)/rate;
    }
};

#include "DesktopCursorInk.h"

// The first frame after a resize still uses the previous pool textures.
// Preserve the initial window extent, without retaining later peak sizes.
// Copy and crop against the actual ContentSize before computing this extent.
static auto recordingPoolSize(winrt::Windows::Graphics::SizeInt32 content,
                              winrt::Windows::Graphics::SizeInt32 initial) noexcept {
    content.Width=(std::max)(content.Width,initial.Width);
    content.Height=(std::max)(content.Height,initial.Height);
    return content;
}

using CaptureSize = winrt::Windows::Graphics::SizeInt32;

// WGC exposes a mirrored window in its own surface coordinates. Only
// translate the crop here; physical desktop and DirectDraw bounds stay intact.
static LONG surfaceLeft(HWND window,RECT frame,LONG x,RECT inside){
    return (GetWindowLongW(window,GWL_EXSTYLE)&WS_EX_LAYOUTRTL)
        ?frame.right-x-(inside.right-inside.left):x-frame.left;
}
static RECT clientInCapture(HWND window){
    RECT frame{},inside{};POINT origin{};
    if((FAILED(DwmGetWindowAttribute(window,DWMWA_EXTENDED_FRAME_BOUNDS,&frame,sizeof(frame)))&&!GetWindowRect(window,&frame))||
       !QueryCaptureClientBounds(window,&inside,&origin))
        throw hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE));
    OffsetRect(&inside,surfaceLeft(window,frame,origin.x,inside),origin.y-frame.top);
    return inside;
}

// WGC can retain the old non-client alignment across a frame style change.
// Only replace capture resources. The encoder and its last valid frame survive.
struct WindowCaptureLayout {
    struct Layout {
        ULONGLONG flags;
        bool menu;
        LONG clientLeft,clientTop;
        LONG clientWidth=0,clientHeight=0; // for coverage only, excluded from equality
        bool operator==(const Layout& other)const{
            return flags==other.flags&&menu==other.menu&&clientLeft==other.clientLeft&&clientTop==other.clientTop;
        }
        bool scrollOutside(const Layout& next,RECT output)const{
            constexpr ULONGLONG vertical=ULONGLONG(WS_VSCROLL)<<32;
            constexpr ULONGLONG horizontal=ULONGLONG(WS_HSCROLL)<<32;
            auto delta=flags^next.flags;
            if(!delta||(delta&~(vertical|horizontal))||menu||next.menu||(flags&WS_EX_LAYOUTRTL)||
               clientLeft!=next.clientLeft||clientTop!=next.clientTop)return false;
            // A client exactly at the output edge may still be midway through
            // a compensating resize. Require spare room on each changed axis.
            LONG w=output.right-output.left,h=output.bottom-output.top;
            LONG minW=(std::min)(clientWidth,next.clientWidth);
            LONG minH=(std::min)(clientHeight,next.clientHeight);
            return minW>=w&&minH>=h&&(!(delta&vertical)||minW>w)&&(!(delta&horizontal)||minH>h);
        }
        bool operator!=(const Layout& other)const{return !(*this==other);}
    };
    Layout style{},pendingStyle{};
    bool changing=false;
    bool burst=false;
    ULONGLONG insetStart=0;
    ULONGLONG retryAt=0;
    int failures=0;
    // Keep style namespaces separate: WS_EX_APPWINDOW and WS_THICKFRAME overlap.
    static Layout current(HWND window,bool client){
        // Use one snapshot for both the style and the physical client inset.
        // Only the origin relative to the window matters, not its position or size.
        WINDOWINFO info{sizeof(info)};
        bool valid=client&&GetWindowInfo(window,&info);
        auto frame=(valid?info.dwStyle:DWORD(GetWindowLongW(window,GWL_STYLE)))&(WS_CAPTION|WS_THICKFRAME);
        auto ex=(valid?info.dwExStyle:DWORD(GetWindowLongW(window,GWL_EXSTYLE)))&(WS_EX_TOOLWINDOW|WS_EX_CLIENTEDGE|
            WS_EX_STATICEDGE|WS_EX_WINDOWEDGE|WS_EX_DLGMODALFRAME|WS_EX_APPWINDOW|WS_EX_LAYOUTRTL);
        // Showing a scrollbar can briefly shrink the client before the
        // application resizes its window, even if the leading inset is fixed.
        if(valid)frame|=info.dwStyle&(WS_VSCROLL|WS_HSCROLL);
        Layout value{(ULONGLONG(frame)<<32)|ex,client&&GetMenu(window)!=nullptr,0,0};
        if(valid){
            value.clientLeft=(ex&WS_EX_LAYOUTRTL)?info.rcWindow.right-info.rcClient.right:
                                                    info.rcClient.left-info.rcWindow.left;
            value.clientTop=info.rcClient.top-info.rcWindow.top;
            value.clientWidth=info.rcClient.right-info.rcClient.left;
            value.clientHeight=info.rcClient.bottom-info.rcClient.top;
        }
        return value;
    }
    // During a burst the polled WGC surface can precede the live inset.
    // Only reuse a crop observed for exactly this surface and output size.
    struct Sample { LONG width,height; RECT crop; ULONGLONG time; };
    Sample recent[8]{};
    unsigned head=0;
    void sample(HWND window,RECT output,ULONGLONG now){
        RECT outer{},inside{};POINT origin{};
        if(!GetWindowRect(window,&outer)||!QueryCaptureClientBounds(window,&inside,&origin))return;
        if(inside.right-inside.left!=output.right-output.left||
           inside.bottom-inside.top!=output.bottom-output.top)return;
        OffsetRect(&inside,surfaceLeft(window,outer,origin.x,inside)-sessionInset.x,origin.y-outer.top-sessionInset.y);
        const LONG w=outer.right-outer.left-hidden.x,h=outer.bottom-outer.top-hidden.y;
        auto& last=recent[(head-1)%8];
        if(head&&last.width==w&&last.height==h&&EqualRect(&last.crop,&inside)){last.time=now;return;}
        recent[head++%8]={w,h,inside,now};
    }
    RECT frameBounds(HWND window,CaptureSize size){
        auto live=clientBounds(window);
        if(!burst||IsRectEmpty(&live))return live;
        auto now=GetTickCount64();
        for(unsigned i=1;i<=8;++i){
            const auto& r=recent[(head-i)%8];
            if(r.time<insetStart||now-r.time>160)break;
            if(r.width==size.Width&&r.height==size.Height)return r.crop;
        }
        return live;
    }
    CaptureSize targetSize(CaptureSize size,CaptureSize initial,CaptureSize pool)const{
        size=recordingPoolSize(size,initial);
        if(!burst)return size;
        // Avoid reallocating on every step. The settled session resets the floor.
        auto grow=[](int need,int current){return need<=current?current:(std::min)(16384,need+48);};
        return {grow(size.Width,pool.Width),grow(size.Height,pool.Height)};
    }
    bool clipped=false;
    void observe(RECT client,RECT output,CaptureSize size,ID3D11Texture2D* texture){
        if(!retained){clipped=false;return;}
        D3D11_TEXTURE2D_DESC surface{};
        texture->GetDesc(&surface);
        size.Width=(std::min)(size.Width,int(surface.Width));
        size.Height=(std::min)(size.Height,int(surface.Height));
        // Only flag pixels the client actually contains and the output requests.
        LONG right=(std::min)(client.right,client.left+(output.right-output.left));
        LONG bottom=(std::min)(client.bottom,client.top+(output.bottom-output.top));
        clipped=!IsRectEmpty(&client)&&
            (client.left<0||client.top<0||right>size.Width||bottom>size.Height);
    }
    POINT sessionInset{},hidden{};
    bool retained=false;
    void begin(HWND window,bool client){
        style=current(window,client);
        rememberInset(window);
    }
    void rememberInset(HWND window){
        RECT outer{},visible{};
        retained=false;
        sessionInset={};hidden={};
        if(GetWindowRect(window,&outer)&&SUCCEEDED(DwmGetWindowAttribute(window,DWMWA_EXTENDED_FRAME_BOUNDS,&visible,sizeof(visible))))
        {
            sessionInset={visible.left-outer.left,visible.top-outer.top};
            hidden={outer.right-visible.right+sessionInset.x,outer.bottom-visible.bottom+sessionInset.y};
        }
    }
    RECT clientBounds(HWND window) const {
        if(!retained)return clientInCapture(window);
        // A retained WGC session still starts at its original non-client inset.
        RECT outer{},inside{};POINT origin{};
        if(!GetWindowRect(window,&outer)||!QueryCaptureClientBounds(window,&inside,&origin))
            throw hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE));
        OffsetRect(&inside,surfaceLeft(window,outer,origin.x,inside)-sessionInset.x,origin.y-outer.top-sessionInset.y);
        return inside;
    }
    static CaptureSize extent(RECT offset,RECT output,CaptureSize size){
        return recordingPoolSize(size,{output.right-output.left+(std::max)(0L,offset.left),
                                       output.bottom-output.top+(std::max)(0L,offset.top)});
    }
    template<class T,class Commit>
    bool refresh(T& c,bool client,RECT output,DirectXPixelFormat format,Commit commit){
        const auto next=current(c.window,client);
        if(!changing&&(next==style||(client&&!retained&&style.scrollOutside(next,output)))){
            // Remember size-only changes for the next coverage check.
            style=next;
            return false;
        }
        auto now=GetTickCount64();
        const bool insetOnly=client&&!retained&&!style.menu&&!next.menu&&style.flags==next.flags;
        if(!changing||pendingStyle!=next){
            if(!changing||!insetOnly||pendingStyle.menu||pendingStyle.flags!=next.flags){
                insetStart=now;
                burst=false;
            }
            pendingStyle=next;
            changing=true;
            retryAt=now+50;
        }

        if(insetOnly&&now<retryAt)sample(c.window,output,now);
        // A non-menu inset animation can run indefinitely. Limit the hold,
        // keep consuming from the existing pool, and settle once it stops.
        if(now<retryAt){
            if(insetOnly&&!failures&&now-insetStart>=80)burst=true;
            // On a return to the original inset, stale frames can still
            // carry the last expanded border. Resume if the animation continues.
            return !burst||next==style;
        }
        burst=false;
        Direct3D11CaptureFramePool replacement{nullptr};
        GraphicsCaptureSession capture{nullptr};
        try{
            auto offset=client?clientInCapture(c.window):RECT{};
            if(client&&IsRectEmpty(&offset)){
                // Wait for useful geometry without consuming a session retry.
                retryAt=now+16;
                return true;
            }
            GraphicsCaptureItem item{nullptr};
            auto interop=get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
            auto hr=interop->CreateForWindow(c.window,guid_of<GraphicsCaptureItem>(),put_abi(item));
            // Some owned tool windows reject creation of a second WGC item.
            // Keep the live capture instead of destroying it or ending the recording.
            if(hr==E_INVALIDARG&&(next.flags&WS_EX_TOOLWINDOW)&&IsWindow(c.window)){
                retained=true;
                if(client){
                    auto bounds=clientBounds(c.window);
                    if(IsRectEmpty(&bounds)){retryAt=now+16;return true;}
                    // The original item keeps its inset. Reserve space for the
                    // output at that origin before accepting the next surface.
                    auto minimum=extent(bounds,output,c.initialPoolSize);
                    auto target=recordingPoolSize(c.poolSize,minimum);
                    LARGE_INTEGER cutoff{};
                    check_bool(QueryPerformanceCounter(&cutoff));
                    if(target.Width!=c.poolSize.Width||target.Height!=c.poolSize.Height){
                        c.pool.Recreate(c.winDevice,format,2,target);
                        c.poolSize=target;
                    }
                    c.initialPoolSize=minimum;
                    // Recreate may still deliver frames queued under the old style.
                    if(cutoff.QuadPart>c.resume.qpc)c.resume.set(cutoff.QuadPart);
                }
                style=next;changing=false;failures=0;
                return true;
            }
            check_hresult(hr);
            auto size=extent(offset,output,item.Size());
            replacement=Direct3D11CaptureFramePool::CreateFreeThreaded(c.winDevice,format,2,size);
            capture=replacement.CreateCaptureSession(item);
            capture.IsCursorCaptureEnabled(c.session.IsCursorCaptureEnabled());
            capture.StartCapture();
            // A second transition can race StartCapture. Discard this session
            // without disturbing the previous capture or its notification token.
            if(current(c.window,client)!=next){
                capture.Close();
                replacement.Close();
                retryAt=GetTickCount64()+50;
                return true;
            }
            commit(replacement);
            c.initialPoolSize=c.poolSize=size;
        }catch(...){
            try{if(capture)capture.Close();}catch(...){}
            try{if(replacement)replacement.Close();}catch(...){}
            if(++failures>=3||!IsWindow(c.window))throw;
            retryAt=GetTickCount64()+100;
            return true;
        }
        rememberInset(c.window);
        std::swap(c.session,capture);
        std::swap(c.pool,replacement);
        style=next;changing=false;failures=0;
        try{capture.Close();}catch(...){}
        try{replacement.Close();}catch(...){}
        return true;
    }
};

struct Capture : DesktopCursorDetector {
    CursorFrameClock cursorClock;
    HCURSOR animatedImage=nullptr;
    bool separatePointer=true,drawnPointer=false;
    bool pointerPositionKnown=false;
    POINT pointerPosition{};
    DesktopPointerShape pointerShape;
    bool deferPointer=false,refreshPointer=false;
    long long pointerTime=0,shapeTime=0,desktopTime=0;
    DesktopCursorInk ink,priorInk;
    RECT embeddedCursor{},visibleCrop{};
    RECT visibleRegion()const{
        RECT r{};
        if(IsRectEmpty(&visibleCrop))return region;
        IntersectRect(&r,&region,&visibleCrop);return r;
    }
    struct CursorBacking {
        bool valid=false;
        RECT rect{};
        std::vector<unsigned char> background;
        void transfer(unsigned char* frame,RECT region,bool save){
            int bytes=(rect.right-rect.left)*4;
            if(!bytes)return;
            if(save)background.resize(size_t(bytes)*(rect.bottom-rect.top));
            for(int y=rect.top;y<rect.bottom;++y){
                auto row=frame+4*(size_t(y-region.top)*(region.right-region.left)+rect.left-region.left);
                auto saved=background.data()+size_t(y-rect.top)*bytes;
                if(save)memcpy(saved,row,bytes);else memcpy(row,saved,bytes);
            }
        }
    } backing[2];
    int recordingSlot=-1;
    // The caller identifies the two retained recording arrays by identity.
    // No managed pointer is held between calls; all other readers do a full copy.
    void invalidateBacking(){for(auto& entry:backing)entry.valid=false;}

    com_ptr<ID3D11Texture2D> priorDesktop;
    long long priorDesktopTime=0;
    bool replacedDesktop=false,priorDrawn=false;
    HCURSOR priorAnimated=nullptr;
    unsigned pointerShapeVersion=0;
    bool reusableStage=false;
    D3D11_BOX lastCopyBox{};
    HWND window=nullptr;int contentWidth=0,contentHeight=0;
    IDirect3DDevice winDevice{nullptr};winrt::Windows::Graphics::SizeInt32 poolSize{},initialPoolSize{};
    WindowCaptureLayout layout;
    RECT region{}, monitorRect{}; bool dxgi=false, cursor=false, apartment=false;
    DXGI_MODE_ROTATION rotation=DXGI_MODE_ROTATION_IDENTITY;
    com_ptr<ID3D11Device> device; com_ptr<ID3D11DeviceContext> context;
    com_ptr<ID3D11Texture2D> staging,fringeStaging,latest; com_ptr<IDXGIOutputDuplication> duplication;bool moved=false;
    Direct3D11CaptureFramePool pool{nullptr}; GraphicsCaptureSession session{nullptr};
    CaptureResumeTime resume;
    // Used only by the recording thread. No callbacks can race pool recreation or shutdown.
    Direct3D11CaptureFrame pendingWindow{nullptr};
    void releasePending(){
        if(pendingWindow){auto frame=std::move(pendingWindow);frame.Close();}
    }
    bool refreshWindow(){
        // Invalidate the polled surface before either replacing or resizing the pool.
        if(layout.changing&&(!layout.burst||GetTickCount64()>=layout.retryAt))releasePending();
        return layout.refresh(*this,windowClientOnly,region,DirectXPixelFormat::B8G8R8A8UIntNormalized,[&](auto&){releasePending();});
    }
    int pollWindow(){
        if(!window||dxgi)return E_INVALIDARG;
        if(!IsWindow(window))return HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);
        if(IsIconic(window)||refreshWindow())return 0;
        auto frame=pool.TryGetNextFrame();
        if(frame){
            releasePending();
            if(frame.SystemRelativeTime().count()<resume.wgc)frame.Close();
            else pendingWindow=std::move(frame);
        }
        return 0;
    }
    ~Capture(){try{releasePending();}catch(...){}try{if(session)session.Close();}catch(...){}try{if(pool)pool.Close();}catch(...){}session=nullptr;pool=nullptr;winDevice=nullptr;duplication=nullptr;latest=nullptr;priorDesktop=nullptr;staging=nullptr;fringeStaging=nullptr;context=nullptr;device=nullptr;if(apartment)RoUninitialize();}
    int width()const{return region.right-region.left;} int height()const{return region.bottom-region.top;}
    void setCursor(bool enabled){
        if(enabled==cursor)return;
        if(dxgi){
            invalidateBacking();cursor=enabled;
            if(deferPointer)refreshPointer=true;
            else moved=true;
        }
        else{session.IsCursorCaptureEnabled(enabled);cursor=enabled;}
    }
    void init(int x,int y,int w,int h,int method,bool withCursor,HWND targetWindow=nullptr,bool itemFirst=false){
        if(w<16||h<16||w>16384||h>16384||(targetWindow&&!IsWindow(targetWindow)))throw hresult_error(E_INVALIDARG);
        window=targetWindow;
        stage=1;HRESULT init=RoInitialize(RO_INIT_MULTITHREADED);check_hresult(init);apartment=true;
        region={x,y,x+w,y+h};cursor=withCursor;dxgi=!window&&method==1;
        HMONITOR monitor=MonitorFromRect(&region,MONITOR_DEFAULTTONULL);if(!monitor)throw hresult_error(E_INVALIDARG);
        MONITORINFO info{sizeof(info)};if(!GetMonitorInfo(monitor,&info))throw hresult_error(HRESULT_FROM_WIN32(GetLastError()));
        monitorRect=info.rcMonitor;
        if(!window&&(x<monitorRect.left||y<monitorRect.top||x+w>monitorRect.right||y+h>monitorRect.bottom))throw hresult_error(E_INVALIDARG);
        GraphicsCaptureItem item{nullptr};
        auto openItem=[&](){
            // Actual factory/session creation gives the actionable HRESULT. Some desktop
            // environments fail the optional IsSupported query before capture is attempted.
            stage=7;auto interop=get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
            if(window)layout.begin(window,windowClientOnly);
            stage=8;
            if(window)check_hresult(interop->CreateForWindow(window,guid_of<GraphicsCaptureItem>(),put_abi(item)));else check_hresult(interop->CreateForMonitor(monitor,guid_of<GraphicsCaptureItem>(),put_abi(item)));
        };
        // Only a repeated client screenshot can request this order. Never skip
        // CreateForWindow, even when the previous request fell back to printing.
        if(itemFirst&&window&&windowClientOnly)openItem();
        com_ptr<IDXGIAdapter1> adapter;com_ptr<IDXGIOutput> selectedOutput;
        if(dxgi){
            com_ptr<IDXGIFactory1> factory;check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory1),factory.put_void()));
            for(UINT a=0;!selectedOutput;++a){com_ptr<IDXGIAdapter1> candidate;if(factory->EnumAdapters1(a,candidate.put())==DXGI_ERROR_NOT_FOUND)break;
                for(UINT o=0;;++o){com_ptr<IDXGIOutput> output;if(candidate->EnumOutputs(o,output.put())==DXGI_ERROR_NOT_FOUND)break;
                    DXGI_OUTPUT_DESC desc{};check_hresult(output->GetDesc(&desc));if(desc.Monitor==monitor){adapter=candidate;selectedOutput=output;rotation=desc.Rotation;break;}}
            }
            if(!selectedOutput)throw hresult_error(DXGI_ERROR_NOT_FOUND);
        }
        stage=3;check_hresult(D3D11CreateDevice(adapter.get(),adapter?D3D_DRIVER_TYPE_UNKNOWN:D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,device.put(),nullptr,context.put()));
        context.as<ID3D11Multithread>()->SetMultithreadProtected(TRUE);
        bool quarter=dxgi&&(rotation==DXGI_MODE_ROTATION_ROTATE90||rotation==DXGI_MODE_ROTATION_ROTATE270);
        D3D11_TEXTURE2D_DESC desc{};desc.Width=quarter?h:w;desc.Height=quarter?w:h;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        stage=4;check_hresult(device->CreateTexture2D(&desc,nullptr,staging.put()));
        if(dxgi){
            stage=5;check_hresult(selectedOutput.as<IDXGIOutput1>()->DuplicateOutput(device.get(),duplication.put()));
            DXGI_OUTDUPL_DESC outputDesc{};duplication->GetDesc(&outputDesc);rotation=outputDesc.Rotation;
        }else{
            if(!item)openItem();
            stage=9;
            com_ptr<IInspectable> inspectable;check_hresult(CreateDirect3D11DeviceFromDXGIDevice(device.as<IDXGIDevice>().get(),inspectable.put()));
            winDevice=inspectable.as<IDirect3DDevice>();initialPoolSize=poolSize=item.Size();
            if(window)initialPoolSize=poolSize=layout.extent(windowClientOnly?layout.clientBounds(window):RECT{},region,poolSize);
            
            pool=Direct3D11CaptureFramePool::CreateFreeThreaded(winDevice,DirectXPixelFormat::B8G8R8A8UIntNormalized,2,poolSize);
            stage=10;session=pool.CreateCaptureSession(item);session.IsCursorCaptureEnabled(cursor);stage=11;session.StartCapture();
        }
    }
    bool windowClientOnly=false;
    struct PointerSample {
        CURSORINFO icon{sizeof(CURSORINFO)};
        bool visible=false,nativeShape=false;
        HCURSOR image=nullptr;
        bool animated=false,measured=false;
        RECT bounds{};
    };
    void measureCursor(PointerSample& sample,unsigned long long jiffy){
        sample.image=cursorClock.image(sample.icon.hCursor,jiffy,sample.animated);
        sample.measured=CursorFrameClock::bounds(sample.image,sample.icon.ptScreenPos,pointerPositionKnown,sample.bounds);
        RECT clip{};
        sample.visible=!sample.measured||IntersectRect(&clip,&region,&sample.bounds);
    }
    PointerSample samplePointer(){
        PointerSample sample;
        if(!dxgi||!cursor||!separatePointer)return sample;
        RECT overlap{};
        if(IntersectRect(&overlap,&region,&embeddedCursor))return sample;
        if(pointerPositionKnown&&pointerShape.valid()){
            RECT clip{},bounds=pointerShape.bounds(pointerPosition);
            sample.visible=IntersectRect(&clip,&region,&bounds)!=FALSE;
            sample.nativeShape=true;
        }else if(GetCursorInfo(&sample.icon)&&(sample.icon.flags&CURSOR_SHOWING)){
            if(pointerPositionKnown)sample.icon.ptScreenPos=pointerPosition;
            measureCursor(sample,CursorFrameClock::now());
        }
        return sample;
    }
    void drawWin32Pointer(unsigned char* dest,PointerSample sample){
        auto jiffy=CursorFrameClock::now();
        if(!sample.image)measureCursor(sample,jiffy);
        RECT clip=region;
        if(sample.measured&&!IntersectRect(&clip,&region,&sample.bounds))return;
        int w=clip.right-clip.left,h=clip.bottom-clip.top;
        prepareCursorSurface(w,h);
        auto row=dest+4*(size_t(clip.top-region.top)*width()+clip.left-region.left);
        auto dib=static_cast<unsigned char*>(pixels);
        for(int y=0;y<h;++y)memcpy(dib+size_t(y)*dibSize.cx*4,row+size_t(y)*width()*4,w*4);
        if(sample.measured){
            if(DrawIconEx(dc,sample.bounds.left-clip.left,sample.bounds.top-clip.top,sample.image,0,0,0,nullptr,DI_NORMAL)&&sample.animated)
                animatedImage=sample.image;
        }else{
            animatedImage=cursorClock.draw(dc,sample.icon,clip,jiffy,pointerPositionKnown);
        }
        GdiFlush();
        for(int y=0;y<h;++y)memcpy(row+size_t(y)*width()*4,dib+size_t(y)*dibSize.cx*4,w*4);
    }
    void copyBackground(ID3D11Texture2D* texture,unsigned char* dest,RECT region,const RECT* bounds=nullptr){
        int w=region.right-region.left,h=region.bottom-region.top;
        D3D11_TEXTURE2D_DESC actual{};texture->GetDesc(&actual);
        UINT left=window?0:region.left-monitorRect.left,top=window?0:region.top-monitorRect.top;
        UINT copyWidth=w,copyHeight=h;
        if(window){
            auto clear=[&]{memset(dest,0,static_cast<size_t>(w)*h*4);};
            UINT availableWidth=contentWidth>0?min(actual.Width,(UINT)contentWidth):actual.Width;
            UINT availableHeight=contentHeight>0?min(actual.Height,(UINT)contentHeight):actual.Height;
            if(windowClientOnly){
                const RECT client=bounds?*bounds:layout.clientBounds(window);
                left=(UINT)max(0L,client.left);
                top=(UINT)max(0L,client.top);
                copyWidth=min(copyWidth,(UINT)max(0L,client.right-client.left));
                copyHeight=min(copyHeight,(UINT)max(0L,client.bottom-client.top));
            }
            if(left>=availableWidth||top>=availableHeight){clear();return;}
            copyWidth=min(copyWidth,availableWidth-left);
            copyHeight=min(copyHeight,availableHeight-top);
            if(copyWidth!=(UINT)w||copyHeight!=(UINT)h)clear();
            if(!copyWidth||!copyHeight)return;
        }
        auto turn=dxgi?rotation:DXGI_MODE_ROTATION_IDENTITY;
        bool quarter=turn==DXGI_MODE_ROTATION_ROTATE90||turn==DXGI_MODE_ROTATION_ROTATE270;
        UINT logicalWidth=quarter?actual.Height:actual.Width,logicalHeight=quarter?actual.Width:actual.Height;
        if(actual.Format!=DXGI_FORMAT_B8G8R8A8_UNORM||copyWidth>logicalWidth||copyHeight>logicalHeight||left>logicalWidth-copyWidth||top>logicalHeight-copyHeight)throw hresult_error(E_INVALIDARG);
        D3D11_BOX box{left,top,0,left+copyWidth,top+copyHeight,1};
        switch(turn){
            case DXGI_MODE_ROTATION_ROTATE90:box={top,actual.Height-left-copyWidth,0,top+copyHeight,actual.Height-left,1};break;
            case DXGI_MODE_ROTATION_ROTATE180:box={actual.Width-left-copyWidth,actual.Height-top-copyHeight,0,actual.Width-left,actual.Height-top,1};break;
            case DXGI_MODE_ROTATION_ROTATE270:box={actual.Width-top-copyHeight,left,0,actual.Width-top,left+copyWidth,1};break;
        }
        UINT sourceWidth=box.right-box.left,sourceHeight=box.bottom-box.top;
        D3D11_TEXTURE2D_DESC cached{};if(staging)staging->GetDesc(&cached);
        if(!staging||cached.Width!=sourceWidth||cached.Height!=sourceHeight){
            D3D11_TEXTURE2D_DESC desc{};desc.Width=sourceWidth;desc.Height=sourceHeight;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
            com_ptr<ID3D11Texture2D> next;check_hresult(device->CreateTexture2D(&desc,nullptr,next.put()));staging=std::move(next);
            reusableStage=false;
        }
        bool cacheable=dxgi&&texture==latest.get();
        if(!cacheable||!reusableStage||memcmp(&lastCopyBox,&box,sizeof(box))){
            context->CopySubresourceRegion(staging.get(),0,0,0,0,texture,0,&box);
            reusableStage=cacheable;lastCopyBox=box;
        }
        D3D11_MAPPED_SUBRESOURCE map{};check_hresult(context->Map(staging.get(),0,D3D11_MAP_READ,0,&map));
        auto input=(const unsigned char*)map.pData;
        if(turn==DXGI_MODE_ROTATION_IDENTITY||turn==DXGI_MODE_ROTATION_UNSPECIFIED){
            for(UINT y=0;y<copyHeight;++y)memcpy(dest+y*w*4,input+y*map.RowPitch,copyWidth*4);
        }else{
            // Rotate only the selected GPU-cropped rectangle. Small tiles keep
            // transposed reads cache-friendly; the full monitor is never read back.
            for(UINT by=0;by<copyHeight;by+=32)for(UINT bx=0;bx<copyWidth;bx+=32)
                for(UINT y=by;y<min(by+32,copyHeight);++y)for(UINT x=bx;x<min(bx+32,copyWidth);++x){
                    UINT sx=0,sy=0;
                    switch(turn){
                        case DXGI_MODE_ROTATION_ROTATE90:sx=y;sy=copyWidth-1-x;break;
                        case DXGI_MODE_ROTATION_ROTATE180:sx=copyWidth-1-x;sy=copyHeight-1-y;break;
                        case DXGI_MODE_ROTATION_ROTATE270:sx=copyHeight-1-y;sy=x;break;
                    }
                    memcpy(dest+(y*w+x)*4,input+sy*map.RowPitch+sx*4,4);
                }
        }
        context->Unmap(staging.get(),0);
    }
    void copy(ID3D11Texture2D* texture,unsigned char* dest,const PointerSample* sampled=nullptr,const RECT* bounds=nullptr){
        const auto pointer=deferPointer?PointerSample{}:sampled?*sampled:samplePointer();
        bool useDib=pointer.visible&&!pointer.nativeShape;
        auto entry=recordingSlot>=0&&dxgi&&!deferPointer?&backing[recordingSlot]:nullptr;
        bool restore=entry&&entry->valid&&!moved&&!useDib;
        if(entry)entry->valid=false;
        if(restore)entry->transfer(dest,region,false);
        else copyBackground(texture,dest,region,bounds);
        if(entry&&!useDib){
            entry->rect={};
            if(pointer.visible){
                auto bounds=pointerShape.bounds(pointerPosition);
                IntersectRect(&entry->rect,&region,&bounds);
            }
            entry->transfer(dest,region,true);
            entry->valid=true;
        }
        animatedImage=nullptr;drawnPointer=pointer.visible;
        if(useDib)drawWin32Pointer(dest,pointer);
        else if(pointer.visible)pointerShape.draw(dest,region,pointerPosition);
    }
    void cache(ID3D11Texture2D* texture){
        invalidateBacking();
        reusableStage=false;
        D3D11_TEXTURE2D_DESC desc{};texture->GetDesc(&desc);
        D3D11_TEXTURE2D_DESC previous{};if(latest)latest->GetDesc(&previous);
        if(!latest||previous.Width!=desc.Width||previous.Height!=desc.Height||previous.Format!=desc.Format){latest=nullptr;desc.Usage=D3D11_USAGE_DEFAULT;desc.CPUAccessFlags=0;desc.BindFlags=0;desc.MiscFlags=0;check_hresult(device->CreateTexture2D(&desc,nullptr,latest.put()));}
        context->CopyResource(latest.get(),texture);
    }
    void copyWgcFrame(ID3D11Texture2D* texture,unsigned char* dest,const RECT* bounds=nullptr){
        if(window){copy(texture,dest,nullptr,bounds);return;}
        cache(texture);
        copy(latest.get(),dest);
    }
    int held(unsigned char* dest){
        if(!moved&&latest&&dxgi&&cursor&&animatedImage){
            const auto pointer=samplePointer();
            if(!pointer.visible||pointer.nativeShape||pointer.image!=animatedImage){
                copy(latest.get(),dest,&pointer);return 1;
            }
        }
        if(moved&&latest){copy(latest.get(),dest);moved=false;return 1;}return 0;
    }
    // A neighbouring output can report the pointer as non-separate even when
    // its own pixels are clean. Check the part of the icon crossing this edge.
    RECT embeddedPointerBounds(const unsigned char* desktop,LONGLONG presented=0){
        std::vector<unsigned char> patch;
        ink=separatePointer?DesktopCursorInk{}:observe(monitorRect,[&](RECT clip)->DesktopCursorPatch{
            RECT common{};
            if(IntersectRect(&common,&region,&clip)&&EqualRect(&common,&clip))return {desktop,region};
            if(!latest)return {};
            auto box=lastCopyBox;bool valid=reusableStage;
            patch.resize(size_t(clip.right-clip.left)*(clip.bottom-clip.top)*4);
            std::swap(staging,fringeStaging);reusableStage=false;
            try{copyBackground(latest.get(),patch.data(),clip);}
            catch(...){std::swap(staging,fringeStaging);lastCopyBox=box;reusableStage=valid;throw;}
            std::swap(staging,fringeStaging);lastCopyBox=box;reusableStage=valid;
            return {patch.data(),clip};
        },presented,&region);
        return ink.in(visibleRegion());
    }
    int desktopFrame(ID3D11Texture2D* texture,const DXGI_OUTDUPL_FRAME_INFO& info,unsigned char* dest,bool screenshot){
        if(info.LastMouseUpdateTime.QuadPart!=0){
            pointerTime=info.LastMouseUpdateTime.QuadPart;
            separatePointer=info.PointerPosition.Visible!=FALSE;
            if(separatePointer){
                pointerPositionKnown=true;
                pointerPosition={monitorRect.left+info.PointerPosition.Position.x,monitorRect.top+info.PointerPosition.Position.y};
            }
        }
        if(info.PointerShapeBufferSize){
            shapeChanged();
            pointerShape.update(duplication.get(),info.PointerShapeBufferSize);
            ++pointerShapeVersion;
            shapeTime=info.LastMouseUpdateTime.QuadPart?info.LastMouseUpdateTime.QuadPart:info.LastPresentTime.QuadPart;
        }
        // Pointer-only updates do not contain a newly presented desktop image.
        // Wait for a valid desktop before starting either recording or a still.
        // After initialization, redraw the cursor from the cached desktop only.
        if(info.LastPresentTime.QuadPart==0){
            // The compositor can still own a committed background after resume
            // discarded an in-flight native texture. needPixels pins moved
            // until a full tile has been delivered for the current layout.
            if(deferPointer&&!screenshot&&!moved&&(info.LastMouseUpdateTime.QuadPart||info.PointerShapeBufferSize))
                return 2;
            if(!latest)return 0;
            if(!screenshot&&!deferPointer&&info.LastMouseUpdateTime.QuadPart&&info.LastMouseUpdateTime.QuadPart<resume.qpc)return 0;
            if(!screenshot&&!cursor)return held(dest);
            const auto pointer=deferPointer?PointerSample{}:samplePointer();
            if(!screenshot&&!moved&&!drawnPointer&&!pointer.visible)return 0;
            copy(latest.get(),dest,&pointer);moved=false;return 1;
        }
        if(!screenshot&&info.LastPresentTime.QuadPart<resume.qpc)return 0;
        if(!screenshot&&!deferPointer){
            // A single-output recording adopts this read only after checking
            // its pause epoch. Keep the preceding desktop and its cursor bounds.
            std::swap(latest,priorDesktop);priorDesktopTime=desktopTime;
            priorInk=std::move(ink);replacedDesktop=true;
        }
        embeddedCursor={};
        cache(texture);copy(latest.get(),dest);
        embeddedCursor=embeddedPointerBounds(dest,info.LastPresentTime.QuadPart);
        desktopTime=info.LastPresentTime.QuadPart;moved=false;return 1;
    }
    int read(unsigned char* dest,bool screenshot=false){
        if(window){if(!IsWindow(window))throw hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE));if(IsIconic(window))return held(dest);if(!screenshot&&refreshWindow())return 0;}
        if(dxgi){if(!latest||!separatePointer)beginDesktopRead();else beforeTime=0;
            DXGI_OUTDUPL_FRAME_INFO info{};com_ptr<IDXGIResource> resource;HRESULT hr=duplication->AcquireNextFrame(screenshot?100:0,&info,resource.put());if(hr==DXGI_ERROR_WAIT_TIMEOUT)return held(dest);check_hresult(hr);int result=0;
            try{com_ptr<ID3D11Texture2D> texture;if(info.LastPresentTime.QuadPart!=0)texture=resource.as<ID3D11Texture2D>();result=desktopFrame(texture.get(),info,dest,screenshot);}catch(...){duplication->ReleaseFrame();throw;}check_hresult(duplication->ReleaseFrame());return result;
        }
        auto frame=pool.TryGetNextFrame();
        if(!screenshot&&pendingWindow){
            if(frame)releasePending();
            else frame=std::move(pendingWindow);
        }
        if(!frame)return held(dest);
        if(!screenshot&&frame.SystemRelativeTime().count()<resume.wgc){frame.Close();return 0;}
        auto size=frame.ContentSize();if(window){contentWidth=size.Width;contentHeight=size.Height;if(size.Width<1||size.Height<1){frame.Close();return 0;}}
        if(window&&!screenshot&&layout.burst&&(size.Width>poolSize.Width||size.Height>poolSize.Height)){
            frame.Close();
            size=layout.targetSize(size,initialPoolSize,poolSize);
            pool.Recreate(winDevice,DirectXPixelFormat::B8G8R8A8UIntNormalized,2,size);
            poolSize=size;
            return 0;
        }
        try{
            RECT bounds{};
            if(window&&windowClientOnly&&!screenshot){
                bounds=layout.frameBounds(window,size);
                if(IsRectEmpty(&bounds)){frame.Close();return 0;}
            }
            com_ptr<ID3D11Texture2D> texture;check_hresult(frame.Surface().as<IDirect3DDxgiInterfaceAccess>()->GetInterface(__uuidof(ID3D11Texture2D),texture.put_void()));
            if(window&&windowClientOnly&&!screenshot)layout.observe(bounds,region,size,texture.get());
            copyWgcFrame(texture.get(),dest,screenshot?nullptr:&bounds);moved=false;
        }catch(...){frame.Close();throw;}
        frame.Close();
        if(window&&!screenshot)size=layout.targetSize(size,initialPoolSize,poolSize);
        if(window&&(size.Width!=poolSize.Width||size.Height!=poolSize.Height)){
            pool.Recreate(winDevice,DirectXPixelFormat::B8G8R8A8UIntNormalized,2,size);
            poolSize=size;
        }
        return 1;
    }
    // Separate still-image path. Recording and normal screenshot behavior stay unchanged.
    int readFast(unsigned char* dest,int waitMs,long long after){
        if(window&&(!IsWindow(window)||IsIconic(window)))throw hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE));
        if(dxgi){
            DXGI_OUTDUPL_FRAME_INFO info{};com_ptr<IDXGIResource> resource;
            if(!latest||!separatePointer)beginDesktopRead();else beforeTime=0;
            HRESULT hr=duplication->AcquireNextFrame(waitMs,&info,resource.put());
            if(hr==DXGI_ERROR_WAIT_TIMEOUT)return 0;check_hresult(hr);int result=0;
            try{com_ptr<ID3D11Texture2D> texture;if(info.LastPresentTime.QuadPart!=0)texture=resource.as<ID3D11Texture2D>();result=desktopFrame(texture.get(),info,dest,true);}
            catch(...){duplication->ReleaseFrame();throw;}
            check_hresult(duplication->ReleaseFrame());return result;
        }
        Direct3D11CaptureFrame selected{nullptr};
        // A retained frame pool can contain old frames. Never return an earlier screenshot.
        for(int i=0;i<8;i++){
            auto frame=pool.TryGetNextFrame();if(!frame)break;
            if(frame.SystemRelativeTime().count()<after){frame.Close();continue;}
            if(selected)selected.Close();selected=frame;
        }
        if(!selected)return 0;
        auto size=selected.ContentSize();
        if(window){contentWidth=size.Width;contentHeight=size.Height;if(size.Width<1||size.Height<1){selected.Close();return 0;}}
        try{com_ptr<ID3D11Texture2D> texture;check_hresult(selected.Surface().as<IDirect3DDxgiInterfaceAccess>()->GetInterface(__uuidof(ID3D11Texture2D),texture.put_void()));copyWgcFrame(texture.get(),dest);}
        catch(...){selected.Close();throw;}
        selected.Close();if(window&&(size.Width!=poolSize.Width||size.Height!=poolSize.Height)){poolSize=size;pool.Recreate(winDevice,DirectXPixelFormat::B8G8R8A8UIntNormalized,2,poolSize);}return 1;
    }
};
extern "C" __declspec(dllexport) int __cdecl rr_open(int x,int y,int w,int h,int method,int cursor,Capture** result){
    *result=nullptr;Capture* capture=new Capture();try{capture->init(x,y,w,h,method,cursor!=0);*result=capture;return 0;}catch(...){int hr=to_hresult();delete capture;return hr;}
}
static int openWindowClient(HWND window,int x,int y,int w,int h,int cursor,Capture** result,bool itemFirst){
    stage=0;*result=nullptr;if(!window)return E_INVALIDARG;
    Capture* capture=new Capture();capture->windowClientOnly=true;
    try{capture->init(x,y,w,h,0,cursor!=0,window,itemFirst);*result=capture;return S_OK;}
    catch(...){int hr=to_hresult();delete capture;return hr;}
}
extern "C" __declspec(dllexport) int __cdecl rr_open_window_client(HWND window,int x,int y,int w,int h,int cursor,Capture** result){
    return openWindowClient(window,x,y,w,h,cursor,result,false);
}
extern "C" __declspec(dllexport) int __cdecl rr_open_window_client_shot(HWND window,int x,int y,int w,int h,int cursor,Capture** result){
    return openWindowClient(window,x,y,w,h,cursor,result,true);
}
extern "C" __declspec(dllexport) int __cdecl rr_open_window(HWND window,int x,int y,int w,int h,int cursor,Capture** result){
    stage=0;*result=nullptr;if(!window)return E_INVALIDARG;Capture* capture=new Capture();try{capture->init(x,y,w,h,0,cursor!=0,window);*result=capture;return S_OK;}catch(...){int hr=to_hresult();delete capture;return hr;}
}
extern "C" __declspec(dllexport) int __cdecl rr_poll_window(Capture* capture){
    if(!capture)return E_INVALIDARG;
    try{return capture->pollWindow();}catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_read(Capture* capture,unsigned char* dest,int length){
    if(!capture||length<capture->width()*capture->height()*4)return E_INVALIDARG;
    if(capture->recordingSlot<0)capture->invalidateBacking();
    if(capture->deferPointer){capture->deferPointer=false;capture->moved=true;}
    capture->replacedDesktop=false;capture->priorDrawn=capture->drawnPointer;capture->priorAnimated=capture->animatedImage;
    try{return capture->read(dest);}catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) void __cdecl rr_set_visible_crop(Capture* capture,int x,int y,int w,int h){
    RECT crop{x,y,x+w,y+h};
    if(!EqualRect(&crop,&capture->visibleCrop)){
        if(!IsRectEmpty(&capture->ink.area)){capture->moved=true;capture->invalidateBacking();}
        capture->visibleCrop=crop;
        capture->embeddedCursor=capture->ink.in(capture->visibleRegion());
    }
}
struct DesktopPointerInfo {
    long long time;
    int x,y,visible,type,width,height,pitch,size;
    unsigned version;
};
extern "C" __declspec(dllexport) int __cdecl rr_read_desktop_tile_timed(Capture* capture,unsigned char* dest,int length,DesktopPointerInfo* pointer,long long* shapeTime,int needPixels){
    if(!capture||!pointer||!shapeTime||length<capture->width()*capture->height()*4)return E_INVALIDARG;
    capture->invalidateBacking();
    if(!capture->deferPointer){capture->priorDesktop=nullptr;capture->deferPointer=true;capture->moved=true;}
    if(needPixels)capture->moved=true;
    try{
        const auto previousDesktopTime=capture->desktopTime;
        int result=capture->read(dest);
        auto& shape=capture->pointerShape;
        if(!capture->moved&&capture->refreshPointer){
            if(result==0)result=2;
            capture->refreshPointer=false;
        }
        // DXGI timestamps the desktop and mouse independently. A new desktop
        // confirms the held mouse state even if its last change was during pause.
        bool freshDesktop=result==1&&capture->latest&&capture->desktopTime!=previousDesktopTime&&capture->desktopTime>=capture->resume.qpc;
        auto time=freshDesktop||capture->pointerTime>=capture->resume.qpc?capture->pointerTime:0;
        // Keep a shape received during pause locally until this output also
        // confirms its position or desktop. A newer shape-only update is valid.
        bool publishShape=time!=0||freshDesktop||capture->shapeTime>=capture->resume.qpc;
        *pointer={time,capture->pointerPosition.x,capture->pointerPosition.y,
            capture->separatePointer&&capture->pointerPositionKnown,
            (int)shape.info.Type,(int)shape.info.Width,(int)shape.info.Height,(int)shape.info.Pitch,
            publishShape&&shape.valid()?(int)shape.bytes.size():0,capture->pointerShapeVersion};
        *shapeTime=publishShape?capture->shapeTime:0;
        return result;
    }catch(...){return to_hresult();}
}
struct DesktopArea {int x,y,width,height;};
static DesktopArea embeddedArea(const Capture& capture){
    const RECT& r=capture.embeddedCursor;
    return {r.left,r.top,r.right-r.left,r.bottom-r.top};
}
extern "C" __declspec(dllexport) int __cdecl rr_recording_read(Capture* capture,unsigned char* dest,int length,int slot,int reset,DesktopArea* embedded){
    if(!capture||!embedded||slot<0||slot>=2)return E_INVALIDARG;
    if(reset)capture->backing[slot].valid=false;
    capture->recordingSlot=slot;
    int result=rr_read(capture,dest,length);
    capture->recordingSlot=-1;
    *embedded=embeddedArea(*capture);
    return result;
}
extern "C" __declspec(dllexport) int __cdecl rr_read_state(Capture* capture,unsigned char* dest,int length,DesktopArea* embedded){
    if(!embedded)return E_INVALIDARG;
    int result=rr_read(capture,dest,length);
    if(result>=0)*embedded=embeddedArea(*capture);
    return result;
}
extern "C" __declspec(dllexport) int __cdecl rr_read_desktop_tile_state(Capture* capture,unsigned char* dest,int length,DesktopPointerInfo* pointer,long long* shapeTime,int needPixels,DesktopArea* embedded){
    if(!embedded)return E_INVALIDARG;
    int result=rr_read_desktop_tile_timed(capture,dest,length,pointer,shapeTime,needPixels);
    if(result>=0)*embedded=embeddedArea(*capture);
    return result;
}
extern "C" __declspec(dllexport) int __cdecl rr_read_desktop_tile(Capture* capture,unsigned char* dest,int length,DesktopPointerInfo* pointer){
    long long unused=0;
    int result=rr_read_desktop_tile_timed(capture,dest,length,pointer,&unused,0);
    if(result<0)return result;
    if(!capture->cursor||!pointer->size)pointer->visible=0;
    if(result!=2)return result;
    if(!capture->cursor||!capture->latest)return 0;
    try{capture->copy(capture->latest.get(),dest);return 1;}catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_desktop_tile_pointer_shape(Capture* capture,unsigned char* bytes,int length){
    if(!capture||!bytes||length<0||(size_t)length!=capture->pointerShape.bytes.size())return E_INVALIDARG;
    memcpy(bytes,capture->pointerShape.bytes.data(),length);
    return S_OK;
}
extern "C" __declspec(dllexport) void __cdecl rr_draw_desktop_pointer(unsigned char* dest,int x,int y,int width,int height,
    const DesktopPointerInfo* pointer,const unsigned char* shape){
    DesktopPointerShape raster;
    raster.info.Type=pointer->type;raster.info.Width=pointer->width;raster.info.Height=pointer->height;raster.info.Pitch=pointer->pitch;
    raster.draw(dest,{x,y,x+width,y+height},{pointer->x,pointer->y},shape);
}
extern "C" __declspec(dllexport) int __cdecl rr_capture_resume(Capture* capture,long long timestamp,int discardCached){
    if(!capture||timestamp<0)return E_INVALIDARG;
    try{
        capture->invalidateBacking();
        capture->releasePending();
        capture->resume.set(timestamp);
        if(discardCached){
            if(capture->dxgi&&!capture->deferPointer){
                if(capture->replacedDesktop){
                    std::swap(capture->latest,capture->priorDesktop);
                    capture->desktopTime=capture->priorDesktopTime;capture->ink=std::move(capture->priorInk);
                    capture->embeddedCursor=capture->ink.in(capture->visibleRegion());
                    capture->replacedDesktop=false;
                }
                capture->drawnPointer=capture->priorDrawn;capture->animatedImage=capture->priorAnimated;
            }else capture->latest=nullptr;
            capture->reusableStage=false;
        }
        return S_OK;
    }catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_set_cursor(Capture* capture,int enabled){
    if(!capture)return E_INVALIDARG;
    try{capture->setCursor(enabled!=0);return S_OK;}catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_read_screenshot(Capture* capture,unsigned char* dest,int length){
    if(!capture||length<capture->width()*capture->height()*4)return E_INVALIDARG;
    try{return capture->read(dest,true);}catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_read_screenshot_fast(Capture* capture,unsigned char* dest,int length,int waitMs,long long after){
    if(!capture||waitMs<0||waitMs>100||length<capture->width()*capture->height()*4)return E_INVALIDARG;
    try{return capture->readFast(dest,waitMs,after);}catch(...){return to_hresult();}
}
// Still-image fallback when a static desktop supplies no new DXGI image.
extern "C" __declspec(dllexport) int __cdecl rr_snapshot_screen(int x,int y,int w,int h,int cursor,unsigned char* dest,int length){
    if(!dest||w<1||h<1||w>16384||h>16384||(long long)w*h*4>length)return E_INVALIDARG;
    HDC screen=GetDC(nullptr);if(!screen){DWORD error=GetLastError();return error?HRESULT_FROM_WIN32(error):E_FAIL;}
    HDC dc=CreateCompatibleDC(screen);if(!dc){ReleaseDC(nullptr,screen);return E_OUTOFMEMORY;}
    BITMAPINFO info{};info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);info.bmiHeader.biWidth=w;info.bmiHeader.biHeight=-h;info.bmiHeader.biPlanes=1;info.bmiHeader.biBitCount=32;info.bmiHeader.biCompression=BI_RGB;
    void* pixels=nullptr;HBITMAP bitmap=CreateDIBSection(screen,&info,DIB_RGB_COLORS,&pixels,nullptr,0);HRESULT result=S_OK;
    if(!bitmap){DeleteDC(dc);ReleaseDC(nullptr,screen);return E_OUTOFMEMORY;}
    HGDIOBJ previous=SelectObject(dc,bitmap);
    if(!previous||previous==HGDI_ERROR){DeleteObject(bitmap);DeleteDC(dc);ReleaseDC(nullptr,screen);return E_FAIL;}
    if(!BitBlt(dc,0,0,w,h,screen,x,y,SRCCOPY|CAPTUREBLT)){DWORD error=GetLastError();result=error?HRESULT_FROM_WIN32(error):E_FAIL;}
    else{
        if(cursor){CURSORINFO ci{sizeof(ci)};if(GetCursorInfo(&ci)&&(ci.flags&CURSOR_SHOWING)){CursorFrameClock clock;clock.draw(dc,ci,{x,y,x+w,y+h},CursorFrameClock::now());}}
        GdiFlush();memcpy(dest,pixels,w*h*4);
    }
    SelectObject(dc,previous);DeleteObject(bitmap);DeleteDC(dc);ReleaseDC(nullptr,screen);return result;
}
static int snapshotWindow(HWND window,int w,int h,int cursor,unsigned char* dest,int length,
        int x0,int y0,int cropWidth,int cropHeight,DWORD clientPid=0,int clientX=0,int clientY=0){
    if(x0<0||y0<0||cropWidth<1||cropHeight<1||(long long)x0+cropWidth>w||(long long)y0+cropHeight>h)return E_INVALIDARG;
    if(!window||!IsWindow(window)||!IsWindowVisible(window)||IsIconic(window)||IsHungAppWindow(window))return HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);
    if(!dest||w<1||h<1||w>16384||h>16384||(long long)w*h*4>length)return E_INVALIDARG;
    RECT outer{},visible{};if(!GetWindowRect(window,&outer))return E_FAIL;
    if(FAILED(DwmGetWindowAttribute(window,DWMWA_EXTENDED_FRAME_BOUNDS,&visible,sizeof(visible))))visible=outer;
    int width=outer.right-outer.left,height=outer.bottom-outer.top,left=visible.left-outer.left,top=visible.top-outer.top;
    if(clientPid){
        // Print the window at its native size, then copy just the validated
        // client rectangle into the already reserved screenshot buffer.
        DWORD owner=0;RECT inside{};POINT origin{};
        if(!GetWindowThreadProcessId(window,&owner)||owner!=clientPid)return HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);
        if(!QueryCaptureClientBounds(window,&inside,&origin)||inside.right!=w||inside.bottom!=h||
           origin.x-visible.left!=clientX||origin.y-visible.top!=clientY||
           clientX<0||clientY<0||(long long)clientX+w>visible.right-visible.left||
           (long long)clientY+h>visible.bottom-visible.top)return HRESULT_FROM_WIN32(ERROR_RETRY);
        left+=clientX;top+=clientY;
    }else if(visible.right-visible.left!=w||visible.bottom-visible.top!=h)return HRESULT_FROM_WIN32(ERROR_RETRY);
    if(left<0||top<0||left+w>width||top+h>height||width>16384||height>16384)return HRESULT_FROM_WIN32(ERROR_RETRY);
    HDC dc=CreateCompatibleDC(nullptr);if(!dc)return E_OUTOFMEMORY;
    BITMAPINFO info{};info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);info.bmiHeader.biWidth=width;info.bmiHeader.biHeight=-height;info.bmiHeader.biPlanes=1;info.bmiHeader.biBitCount=32;
    void* pixels=nullptr;HBITMAP bitmap=CreateDIBSection(dc,&info,DIB_RGB_COLORS,&pixels,nullptr,0);if(!bitmap){DeleteDC(dc);return E_OUTOFMEMORY;}
    HGDIOBJ previous=SelectObject(dc,bitmap);if(!previous||previous==HGDI_ERROR){DeleteObject(bitmap);DeleteDC(dc);return E_FAIL;}
    memset(pixels,0,(size_t)width*height*4);HRESULT result=E_FAIL;
    if(PrintWindow(window,dc,2 /* PW_RENDERFULLCONTENT */)){
        GdiFlush();for(int y=0;y<h;y++)memcpy(dest+y*w*4,(unsigned char*)pixels+((y+top)*width+left)*4,w*4);
        // PrintWindow may succeed before the first composition after ShowWindow.
        // Both success codes return a complete image. Ignore alpha and the cursor.
        // Only test the part requested by the caller. A painted title bar
        // does not imply that DWM has composed the client area yet.
        result=S_FALSE;
        for(int y=y0;y<y0+cropHeight && result==S_FALSE;++y){
            auto p=dest+(y*w+x0)*4;
            for(int x=0;x<cropWidth;++x,p+=4){
                if(p[0]|p[1]|p[2]){result=S_OK;break;}
            }
        }
        if(cursor){CURSORINFO ci{sizeof(ci)};if(GetCursorInfo(&ci)&&(ci.flags&CURSOR_SHOWING)&&PtInRect(&visible,ci.ptScreenPos)){
            CursorFrameClock clock;clock.draw(dc,ci,outer,CursorFrameClock::now());GdiFlush();
            for(int y=0;y<h;y++)memcpy(dest+y*w*4,(unsigned char*)pixels+((y+top)*width+left)*4,w*4);}}
    }
    SelectObject(dc,previous);DeleteObject(bitmap);DeleteDC(dc);return result;
}
extern "C" __declspec(dllexport) int __cdecl rr_snapshot_window_client(HWND window,int w,int h,int cursor,unsigned char* dest,int length,
        int pid,int x,int y){
    if(pid<=0||x<0||y<0)return E_INVALIDARG;
    return snapshotWindow(window,w,h,cursor,dest,length,0,0,w,h,(DWORD)pid,x,y);
}
extern "C" __declspec(dllexport) int __cdecl rr_snapshot_window_crop(HWND window,int w,int h,int cursor,unsigned char* dest,int length,
        int x0,int y0,int cropWidth,int cropHeight){
    return snapshotWindow(window,w,h,cursor,dest,length,x0,y0,cropWidth,cropHeight);
}
extern "C" __declspec(dllexport) int __cdecl rr_snapshot_window(HWND window,int w,int h,int cursor,unsigned char* dest,int length){
    return rr_snapshot_window_crop(window,w,h,cursor,dest,length,0,0,w,h);
}
extern "C" __declspec(dllexport) void __cdecl rr_close(Capture* capture){delete capture;}
extern "C" __declspec(dllexport) int __cdecl rr_stage(){return stage;}
extern "C" __declspec(dllexport) int __cdecl rr_move(Capture* capture,int x,int y){
    if(!capture||capture->window)return E_INVALIDARG;int w=capture->width(),h=capture->height();
    if(x<capture->monitorRect.left||y<capture->monitorRect.top||x+w>capture->monitorRect.right||y+h>capture->monitorRect.bottom)return E_INVALIDARG;
    if(capture->region.left!=x||capture->region.top!=y)capture->moved=true;
    capture->invalidateBacking();
    capture->region={x,y,x+w,y+h};
    capture->embeddedCursor=capture->ink.in(capture->visibleRegion());
    return S_OK;
}
// Synthetic, pixel-exact GPU regression for all orientations, non-square crops,
// negative desktop origins and movement of a retained desktop frame.
extern "C" __declspec(dllexport) int __cdecl rr_test_rotations(){
    try{
        for(auto turn:{DXGI_MODE_ROTATION_IDENTITY,DXGI_MODE_ROTATION_ROTATE90,DXGI_MODE_ROTATION_ROTATE180,DXGI_MODE_ROTATION_ROTATE270}){
            Capture capture;capture.dxgi=true;capture.rotation=turn;capture.monitorRect={-100,50,-36,98};capture.region={-93,61,-74,78};
            check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,capture.device.put(),nullptr,capture.context.put()));
            bool quarter=turn==DXGI_MODE_ROTATION_ROTATE90||turn==DXGI_MODE_ROTATION_ROTATE270;UINT rw=quarter?48:64,rh=quarter?64:48;
            std::vector<unsigned char> raw(rw*rh*4),logical(64*48*4),result(19*17*4);
            for(UINT y=0;y<rh;++y)for(UINT x=0;x<rw;++x){
                UINT dx=x,dy=y;
                switch(turn){case DXGI_MODE_ROTATION_ROTATE90:dx=rh-1-y;dy=x;break;case DXGI_MODE_ROTATION_ROTATE180:dx=rw-1-x;dy=rh-1-y;break;case DXGI_MODE_ROTATION_ROTATE270:dx=y;dy=rw-1-x;break;}
                auto p=&raw[(y*rw+x)*4];p[0]=(unsigned char)(x*3);p[1]=(unsigned char)(y*5);p[2]=(unsigned char)(x+y);p[3]=255;memcpy(&logical[(dy*64+dx)*4],p,4);
            }
            D3D11_TEXTURE2D_DESC desc{};desc.Width=rw;desc.Height=rh;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
            D3D11_SUBRESOURCE_DATA data{raw.data(),rw*4,0};com_ptr<ID3D11Texture2D> texture;check_hresult(capture.device->CreateTexture2D(&desc,&data,texture.put()));capture.cache(texture.get());
            for(auto point:{POINT{-93,61},POINT{-100,50},POINT{-55,81},POINT{-70,70}}){
                check_hresult(rr_move(&capture,point.x,point.y));capture.copy(capture.latest.get(),result.data());
                for(int y=0;y<17;y++)if(memcmp(result.data()+y*19*4,logical.data()+((point.y-50+y)*64+point.x+100)*4,19*4)!=0)return E_FAIL;
            }
            if(rr_move(&capture,-54,81)!=E_INVALIDARG)return E_FAIL;
        }
        return S_OK;
    }catch(...){return to_hresult();}
}
// GPU-only regression: verifies cached-frame cropping after movement without
// requiring desktop-capture access or touching another application's UI.
extern "C" __declspec(dllexport) int __cdecl rr_test_movement(){
    try{
        Capture capture;capture.monitorRect={-64,100,0,116};capture.region={-64,100,-48,116};
        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,capture.device.put(),nullptr,capture.context.put()));
        D3D11_TEXTURE2D_DESC desc{};desc.Width=64;desc.Height=16;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
        unsigned char pixels[64*16*4];for(int y=0;y<16;y++)for(int x=0;x<64;x++){int p=(y*64+x)*4;pixels[p]=x<32?0:255;pixels[p+1]=0;pixels[p+2]=x<32?255:0;pixels[p+3]=255;}
        D3D11_SUBRESOURCE_DATA data{pixels,64*4,0};com_ptr<ID3D11Texture2D> source;check_hresult(capture.device->CreateTexture2D(&desc,&data,source.put()));
        desc.Width=16;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;check_hresult(capture.device->CreateTexture2D(&desc,nullptr,capture.staging.put()));
        unsigned char result[16*16*4];capture.cache(source.get());capture.copy(capture.latest.get(),result);if(result[2]!=255||result[0]!=0)return E_FAIL;
        check_hresult(rr_move(&capture,-32,100));if(capture.held(result)!=1||result[0]!=255||result[2]!=0)return E_FAIL;
        if(rr_move(&capture,1,100)!=E_INVALIDARG||capture.region.left!=-32)return E_FAIL;return S_OK;
    }catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_test_window_crop(){
    try{
        Capture capture;capture.window=(HWND)1;capture.region={0,0,32,32};
        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,capture.device.put(),nullptr,capture.context.put()));
        D3D11_TEXTURE2D_DESC desc{};desc.Width=16;desc.Height=16;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
        unsigned char pixels[16*16*4];for(int i=0;i<16*16;i++){pixels[4*i]=0;pixels[4*i+1]=255;pixels[4*i+2]=0;pixels[4*i+3]=255;}
        D3D11_SUBRESOURCE_DATA data{pixels,16*4,0};com_ptr<ID3D11Texture2D> source;check_hresult(capture.device->CreateTexture2D(&desc,&data,source.put()));
        desc.Width=32;desc.Height=32;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;check_hresult(capture.device->CreateTexture2D(&desc,nullptr,capture.staging.put()));
        unsigned char result[32*32*4];capture.copy(source.get(),result);
        if(result[1]!=255||result[(15*32+15)*4+1]!=255||result[(16*32+16)*4+1]!=0)return E_FAIL;
        if(rr_move(&capture,1,1)!=E_INVALIDARG)return E_FAIL;return S_OK;
    }catch(...){return to_hresult();}
}
// Exercise pointer-only first updates without requiring desktop access.
extern "C" __declspec(dllexport) int __cdecl rr_test_screenshot_frames(){
    try{
        Capture capture;capture.dxgi=true;capture.region={0,0,16,16};capture.monitorRect=capture.region;
        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,capture.device.put(),nullptr,capture.context.put()));
        D3D11_TEXTURE2D_DESC desc{};desc.Width=16;desc.Height=16;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;
        unsigned char pixels[16*16*4];memset(pixels,123,sizeof(pixels));
        D3D11_SUBRESOURCE_DATA data{pixels,16*4,0};com_ptr<ID3D11Texture2D> source;check_hresult(capture.device->CreateTexture2D(&desc,&data,source.put()));
        desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;check_hresult(capture.device->CreateTexture2D(&desc,nullptr,capture.staging.put()));
        unsigned char result[16*16*4];memset(result,77,sizeof(result));DXGI_OUTDUPL_FRAME_INFO info{};
        if(capture.desktopFrame(nullptr,info,result,true)!=0||capture.latest||result[0]!=77)return E_FAIL;
        info.LastPresentTime.QuadPart=1;if(capture.desktopFrame(source.get(),info,result,true)!=1||result[0]!=123)return E_FAIL;
        info.LastPresentTime.QuadPart=0;if(capture.desktopFrame(nullptr,info,result,true)!=1||result[0]!=123)return E_FAIL;
        memset(pixels,0,sizeof(pixels));capture.context->UpdateSubresource(source.get(),0,nullptr,pixels,16*4,0);
        info.LastPresentTime.QuadPart=2;if(capture.desktopFrame(source.get(),info,result,true)!=1||result[0]!=0)return E_FAIL;
        // With cursor capture off, a pointer-only VFR update has no new picture.
        info.LastPresentTime.QuadPart=0;if(capture.desktopFrame(source.get(),info,result,false)!=0)return E_FAIL;
        capture.cursor=true;
        info.LastMouseUpdateTime.QuadPart=3;info.PointerPosition.Visible=FALSE;
        if(capture.desktopFrame(nullptr,info,result,false)!=0)return E_FAIL;
        if(capture.desktopFrame(nullptr,info,result,true)!=1)return E_FAIL;
        return S_OK;
    }catch(...){return to_hresult();}
}

#include "HdrCapture.h"
#include "HdrGpuConvert.h"
#include "HlgInput.h"
#include "GpuVideoPipeline.h"

// Queried on the capture owner thread immediately after a successful window read.
extern "C" __declspec(dllexport) int __cdecl rr_window_clipped(Capture* c){return c&&c->layout.clipped;}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_window_clipped(HdrCapture* c){return c&&c->layout.clipped;}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_window_clipped(GpuVideoPipeline* p){return p&&p->capture&&p->capture->layout.clipped;}
