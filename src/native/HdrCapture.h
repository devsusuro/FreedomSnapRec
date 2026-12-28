#include <dxgi1_6.h>
#include <algorithm>
#include <cstdint>
#include <emmintrin.h>
#include <memory>
// Independent FP16 path. Existing BGRA capture and screenshot entry points stay unchanged.
extern "C" __declspec(dllexport) int __cdecl rr_hdr_white_level(int,int,double*);
struct HdrCapture {
    DesktopCursorDetector cursorDetector;
    DesktopCursorInk latestInk;
    bool separatePointer=true;
    float scRgbWhite=1;
    ULONGLONG nextWhiteCheck=0;
    com_ptr<ID3D11Texture2D> inkStaging;
    std::vector<unsigned char> inkPixels;
    CaptureResumeTime resume;
    RECT area{},monitorRect{};HMONITOR monitor=nullptr;bool dxgi=false,apartment=false,allowSdr=false,moved=false;
    HWND window=nullptr;bool clientOnly=false;
    winrt::Windows::Graphics::SizeInt32 poolSize{},initialPoolSize{};
    WindowCaptureLayout layout;
    DXGI_MODE_ROTATION rotation=DXGI_MODE_ROTATION_IDENTITY;DXGI_OUTPUT_DESC1 outputInfo{};
    com_ptr<IDXGIOutput6> output;com_ptr<ID3D11Device> device;com_ptr<ID3D11DeviceContext> context;
    com_ptr<IDXGIOutputDuplication> duplication;com_ptr<ID3D11Texture2D> staging,latest;
    IDirect3DDevice winDevice{nullptr};Direct3D11CaptureFramePool pool{nullptr};GraphicsCaptureSession session{nullptr};
    ULONGLONG nextCheck=0;
    bool hasWindowFrame=false;
    ~HdrCapture(){try{if(session)session.Close();}catch(...){}try{if(pool)pool.Close();}catch(...){}session=nullptr;pool=nullptr;winDevice=nullptr;duplication=nullptr;latest=nullptr;staging=nullptr;context=nullptr;device=nullptr;output=nullptr;if(apartment)RoUninitialize();}
    int width()const{return area.right-area.left;}int height()const{return area.bottom-area.top;}
    void checkWindowMonitor() const {
        if(window&&MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST)!=monitor)throw hresult_error(DXGI_ERROR_ACCESS_LOST);
    }
    void checkDisplay(){
        check_hresult(output->GetDesc1(&outputInfo));MONITORINFO info{sizeof(info)};
        if(!GetMonitorInfo(monitor,&info)||memcmp(&info.rcMonitor,&monitorRect,sizeof(RECT)))throw hresult_error(DXGI_ERROR_ACCESS_LOST);
        // HDR must be active, not merely supported by the GPU. No SDR-to-HDR fallback.
        if(!allowSdr&&outputInfo.ColorSpace!=DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020)throw hresult_error(HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED));
    }
    void init(int x,int y,int w,int h,int method,bool cursor,bool permitSdr,HWND target=nullptr,bool onlyClient=false){
        if(w<16||h<16||w>16384||h>16384||(long long)w*h*8>INT_MAX||(method!=0&&method!=1))throw hresult_error(E_INVALIDARG);
        window=target;clientOnly=onlyClient;
        if(window&&!IsWindow(window))throw hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE));
        dxgi=method==1;allowSdr=permitSdr;if(dxgi&&cursor)throw hresult_error(HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED));
        stage=101;check_hresult(RoInitialize(RO_INIT_MULTITHREADED));apartment=true;area={x,y,x+w,y+h};
        monitor=window?MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST):MonitorFromRect(&area,MONITOR_DEFAULTTONULL);
        MONITORINFO info{sizeof(info)};
        if(!monitor||!GetMonitorInfo(monitor,&info))throw hresult_error(E_INVALIDARG);monitorRect=info.rcMonitor;
        if(!window&&(x<monitorRect.left||y<monitorRect.top||x+w>monitorRect.right||y+h>monitorRect.bottom))throw hresult_error(E_INVALIDARG);
        com_ptr<IDXGIAdapter1> selected;com_ptr<IDXGIFactory1> factory;check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory1),factory.put_void()));
        for(UINT a=0;!output;++a){com_ptr<IDXGIAdapter1> adapter;HRESULT hr=factory->EnumAdapters1(a,adapter.put());if(hr==DXGI_ERROR_NOT_FOUND)break;check_hresult(hr);
            for(UINT o=0;;++o){com_ptr<IDXGIOutput> candidate;hr=adapter->EnumOutputs(o,candidate.put());if(hr==DXGI_ERROR_NOT_FOUND)break;check_hresult(hr);DXGI_OUTPUT_DESC desc{};check_hresult(candidate->GetDesc(&desc));if(desc.Monitor==monitor){selected=adapter;output=candidate.as<IDXGIOutput6>();rotation=desc.Rotation;break;}}}
        if(!output)throw hresult_error(DXGI_ERROR_NOT_FOUND);stage=102;checkWindowMonitor();checkDisplay();
        stage=103;check_hresult(D3D11CreateDevice(selected.get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,device.put(),nullptr,context.put()));
        context.as<ID3D11Multithread>()->SetMultithreadProtected(TRUE);
        if(dxgi){stage=104;DXGI_FORMAT formats[]={DXGI_FORMAT_R16G16B16A16_FLOAT,DXGI_FORMAT_B8G8R8A8_UNORM};check_hresult(output->DuplicateOutput1(device.get(),0,2,formats,duplication.put()));DXGI_OUTDUPL_DESC desc{};duplication->GetDesc(&desc);rotation=desc.Rotation;}
        else{
            stage=105;GraphicsCaptureItem item{nullptr};auto interop=get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();
            if(window)layout.begin(window,clientOnly);
            if(window)check_hresult(interop->CreateForWindow(window,guid_of<GraphicsCaptureItem>(),put_abi(item)));
            else check_hresult(interop->CreateForMonitor(monitor,guid_of<GraphicsCaptureItem>(),put_abi(item)));
            com_ptr<IInspectable> inspectable;check_hresult(CreateDirect3D11DeviceFromDXGIDevice(device.as<IDXGIDevice>().get(),inspectable.put()));winDevice=inspectable.as<IDirect3DDevice>();
            initialPoolSize=poolSize=item.Size();
            if(window)initialPoolSize=poolSize=layout.extent(clientOnly?layout.clientBounds(window):RECT{},area,poolSize);
            
            stage=106;pool=Direct3D11CaptureFramePool::CreateFreeThreaded(winDevice,DirectXPixelFormat::R16G16B16A16Float,2,poolSize);stage=107;session=pool.CreateCaptureSession(item);session.IsCursorCaptureEnabled(cursor);stage=108;session.StartCapture();
        }
    }
    void copy(ID3D11Texture2D* texture,unsigned char* dest,const RECT* windowContent=nullptr,const RECT* patch=nullptr){
        D3D11_TEXTURE2D_DESC actual{};texture->GetDesc(&actual);
        if(actual.Format!=DXGI_FORMAT_R16G16B16A16_FLOAT)throw hresult_error(HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED));
        const RECT& crop=patch?*patch:area;
        UINT left=crop.left-monitorRect.left,top=crop.top-monitorRect.top,w=crop.right-crop.left,h=crop.bottom-crop.top;
        const UINT stride=w;auto turn=dxgi?rotation:DXGI_MODE_ROTATION_IDENTITY;
        if(windowContent){
            const UINT canvasHeight=h;
            left=windowContent->left;top=windowContent->top;
            w=left<actual.Width?min(w,min(actual.Width-left,(UINT)(windowContent->right-windowContent->left))):0;
            h=top<actual.Height?min(h,min(actual.Height-top,(UINT)(windowContent->bottom-windowContent->top))):0;
            if(w!=stride||h!=canvasHeight)
                std::fill_n(reinterpret_cast<uint64_t*>(dest),size_t(stride)*canvasHeight,UINT64_C(0x3c00000000000000));
            if(!w||!h)return;
        }
        bool quarter=turn==DXGI_MODE_ROTATION_ROTATE90||turn==DXGI_MODE_ROTATION_ROTATE270;UINT lw=quarter?actual.Height:actual.Width,lh=quarter?actual.Width:actual.Height;
        if(w>lw||h>lh||left>lw-w||top>lh-h)throw hresult_error(E_INVALIDARG);
        D3D11_BOX box{left,top,0,left+w,top+h,1};
        switch(turn){case DXGI_MODE_ROTATION_ROTATE90:box={top,actual.Height-left-w,0,top+h,actual.Height-left,1};break;case DXGI_MODE_ROTATION_ROTATE180:box={actual.Width-left-w,actual.Height-top-h,0,actual.Width-left,actual.Height-top,1};break;case DXGI_MODE_ROTATION_ROTATE270:box={actual.Width-top-h,left,0,actual.Width-top,left+w,1};break;}
        D3D11_TEXTURE2D_DESC cached{};if(staging)staging->GetDesc(&cached);
        if(!staging||cached.Width!=box.right-box.left||cached.Height!=box.bottom-box.top){D3D11_TEXTURE2D_DESC d{};d.Width=box.right-box.left;d.Height=box.bottom-box.top;d.MipLevels=d.ArraySize=1;d.Format=actual.Format;d.SampleDesc.Count=1;d.Usage=D3D11_USAGE_STAGING;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;staging=nullptr;check_hresult(device->CreateTexture2D(&d,nullptr,staging.put()));}
        context->CopySubresourceRegion(staging.get(),0,0,0,0,texture,0,&box);D3D11_MAPPED_SUBRESOURCE map{};check_hresult(context->Map(staging.get(),0,D3D11_MAP_READ,0,&map));
        if(turn==DXGI_MODE_ROTATION_IDENTITY||turn==DXGI_MODE_ROTATION_UNSPECIFIED){
            const __m128i rgb=_mm_set_epi16(0,-1,-1,-1,0,-1,-1,-1);
            const __m128i alpha=_mm_set_epi16(0x3c00,0,0,0,0x3c00,0,0,0);
            for(UINT y=0;y<h;++y){
                auto src=static_cast<const BYTE*>(map.pData)+size_t(y)*map.RowPitch;
                auto row=dest+size_t(y)*stride*8;
                UINT x=0;
                for(;x+1<w;x+=2){
                    auto pair=_mm_loadu_si128(reinterpret_cast<const __m128i*>(src+size_t(x)*8));
                    _mm_storeu_si128(reinterpret_cast<__m128i*>(row+size_t(x)*8),_mm_or_si128(_mm_and_si128(pair,rgb),alpha));
                }
                if(x<w){
                    const unsigned short opaque=0x3c00;
                    memcpy(row+size_t(x)*8,src+size_t(x)*8,6);
                    memcpy(row+size_t(x)*8+6,&opaque,2);
                }
            }
        }else if(quarter){
            const bool clockwise=turn==DXGI_MODE_ROTATION_ROTATE90;
            constexpr UINT tileSize=16;
            for(UINT topRow=0;topRow<h;topRow+=tileSize){
                for(UINT leftColumn=0;leftColumn<w;leftColumn+=tileSize){
                    const UINT rowEnd=min(h,topRow+tileSize),columnEnd=min(w,leftColumn+tileSize);
                    for(UINT y=topRow;y<rowEnd;++y){
                        const UINT sourceX=clockwise?y:h-1-y;
                        const auto column=static_cast<const BYTE*>(map.pData)+size_t(sourceX)*8;
                        auto pixel=dest+(size_t(y)*stride+leftColumn)*8;
                        for(UINT x=leftColumn;x<columnEnd;++x,pixel+=8){
                            const UINT sourceY=clockwise?w-1-x:x;
                            uint64_t rgba;
                            memcpy(&rgba,column+size_t(sourceY)*map.RowPitch,sizeof(rgba));
                            rgba=(rgba&UINT64_C(0x0000ffffffffffff))|UINT64_C(0x3c00000000000000);
                            memcpy(pixel,&rgba,sizeof(rgba));
                        }
                    }
                }
            }
        }else{
            for(UINT y=0;y<h;++y){
                const auto row=static_cast<const BYTE*>(map.pData)+size_t(h-1-y)*map.RowPitch;
                for(UINT x=0;x<w;++x){
                    auto pixel=dest+(size_t(y)*stride+x)*8;
                    memcpy(pixel,row+size_t(w-1-x)*8,6);
                    const uint16_t opaque=0x3c00;
                    memcpy(pixel+6,&opaque,sizeof(opaque));
                }
            }
        }
        context->Unmap(staging.get(),0);
    }
    bool windowCrop(winrt::Windows::Graphics::SizeInt32 size,RECT& content,ID3D11Texture2D* texture){
        content={0,0,size.Width,size.Height};
        if(!clientOnly)return size.Width>0&&size.Height>0;
        auto client=layout.frameBounds(window,size);
        layout.observe(client,area,size,texture);
        content.left=max(0L,client.left);content.top=max(0L,client.top);
        content.right=min(content.right,client.right);
        content.bottom=min(content.bottom,client.bottom);
        return content.right>content.left&&content.bottom>content.top;
    }
    void cache(ID3D11Texture2D* texture){D3D11_TEXTURE2D_DESC d{};texture->GetDesc(&d);if(d.Format!=DXGI_FORMAT_R16G16B16A16_FLOAT)throw hresult_error(HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED));D3D11_TEXTURE2D_DESC old{};if(latest)latest->GetDesc(&old);if(!latest||old.Width!=d.Width||old.Height!=d.Height){latest=nullptr;d.Usage=D3D11_USAGE_DEFAULT;d.CPUAccessFlags=d.BindFlags=d.MiscFlags=0;check_hresult(device->CreateTexture2D(&d,nullptr,latest.put()));}context->CopyResource(latest.get(),texture);}
    void observeCursor(const unsigned char* desktop,LONGLONG presented){
        latestInk=separatePointer?DesktopCursorInk{}:cursorDetector.observe(monitorRect,[&](RECT clip)->DesktopCursorPatch{
            if(GetTickCount64()>=nextWhiteCheck){
                double nits=0;
                if(SUCCEEDED(rr_hdr_white_level(monitorRect.left,monitorRect.top,&nits)))scRgbWhite=float(nits/80);
                nextWhiteCheck=GetTickCount64()+1000;
            }
            RECT overlap{};
            if(IntersectRect(&overlap,&area,&clip)&&EqualRect(&overlap,&clip))return {desktop,area,scRgbWhite};
            inkPixels.resize(size_t(clip.right-clip.left)*(clip.bottom-clip.top)*8);
            std::swap(staging,inkStaging);
            try{copy(latest.get(),inkPixels.data(),nullptr,&clip);}
            catch(...){std::swap(staging,inkStaging);throw;}
            std::swap(staging,inkStaging);
            return {inkPixels.data(),clip,scRgbWhite};
        },presented,&area);
    }
    int read(unsigned char* dest){
        if(window&&!IsWindow(window))throw hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE));
        checkWindowMonitor();
        if(GetTickCount64()>=nextCheck){checkDisplay();nextCheck=GetTickCount64()+500;}
        if(window&&IsIconic(window))return 0;
        if(dxgi){if(!latest||!separatePointer)cursorDetector.beginDesktopRead();else cursorDetector.beforeTime=0;
            DXGI_OUTDUPL_FRAME_INFO info{};com_ptr<IDXGIResource> resource;HRESULT hr=duplication->AcquireNextFrame(0,&info,resource.put());if(hr==DXGI_ERROR_WAIT_TIMEOUT){if(moved&&latest){copy(latest.get(),dest);moved=false;return 1;}return 0;}check_hresult(hr);int result=0;
            if(info.LastMouseUpdateTime.QuadPart)separatePointer=info.PointerPosition.Visible!=FALSE;
            if(info.PointerShapeBufferSize)cursorDetector.shapeChanged();
            try{if(info.LastPresentTime.QuadPart!=0){if(resume.reached()){cache(resource.as<ID3D11Texture2D>().get());copy(latest.get(),dest);observeCursor(dest,info.LastPresentTime.QuadPart);moved=false;result=1;}}else if(moved&&latest){copy(latest.get(),dest);moved=false;result=1;}}
            catch(...){duplication->ReleaseFrame();throw;}check_hresult(duplication->ReleaseFrame());return result;
        }
        if(window&&layout.refresh(*this,clientOnly,area,DirectXPixelFormat::R16G16B16A16Float,[](auto&){}))return 0;
        auto frame=pool.TryGetNextFrame();if(!frame){if(moved&&latest){copy(latest.get(),dest);moved=false;return 1;}return 0;}
        if(frame.SystemRelativeTime().count()<resume.wgc){frame.Close();return 0;}
        auto size=frame.ContentSize();int result=0;
        try{
            if(!window&&(size.Width!=monitorRect.right-monitorRect.left||size.Height!=monitorRect.bottom-monitorRect.top))throw hresult_error(DXGI_ERROR_ACCESS_LOST);
            RECT content{};
            com_ptr<ID3D11Texture2D> texture;
            check_hresult(frame.Surface().as<IDirect3DDxgiInterfaceAccess>()->GetInterface(__uuidof(ID3D11Texture2D),texture.put_void()));
            if(!window||((!layout.burst||(size.Width<=poolSize.Width&&size.Height<=poolSize.Height))&&windowCrop(size,content,texture.get()))){
                if(window){
                    copy(texture.get(),dest,&content);
                    hasWindowFrame=true;
                }else{
                    cache(texture.get());
                    copy(latest.get(),dest);
                }
                moved=false;result=1;
            }
        }catch(...){frame.Close();throw;}
        frame.Close();
        if(window&&size.Width>0&&size.Height>0)size=layout.targetSize(size,initialPoolSize,poolSize);
        if(window&&size.Width>0&&size.Height>0&&(size.Width!=poolSize.Width||size.Height!=poolSize.Height)){
            pool.Recreate(winDevice,DirectXPixelFormat::R16G16B16A16Float,2,size);poolSize=size;
        }
        return result;
    }
};
extern "C" __declspec(dllexport) int __cdecl rr_hdr_open(int x,int y,int w,int h,int method,int cursor,int allowSdr,HdrCapture** result){if(!result)return E_INVALIDARG;*result=nullptr;try{auto p=std::make_unique<HdrCapture>();p->init(x,y,w,h,method,cursor!=0,allowSdr!=0);*result=p.release();return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_open_window(HWND window,int w,int h,int clientOnly,int allowSdr,HdrCapture** result){
    stage=0;if(!window||!result)return E_INVALIDARG;
    *result=nullptr;
    try{auto p=std::make_unique<HdrCapture>();p->init(0,0,w,h,0,false,allowSdr!=0,window,clientOnly!=0);*result=p.release();return S_OK;}catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_read(HdrCapture* c,unsigned char* dest,int length){if(!c||!dest||(long long)c->width()*c->height()*8>length)return E_INVALIDARG;try{return c->read(dest);}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_read_state(HdrCapture* c,unsigned char* dest,int length,int* embedded){
    if(!embedded)return E_INVALIDARG;
    *embedded=0;
    int result=rr_hdr_read(c,dest,length);
    if(result==1){auto overlap=c->latestInk.in(c->area);*embedded=!IsRectEmpty(&overlap);}
    return result;
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_capture_resume(HdrCapture* c,long long timestamp,int discardCached){
    if(!c||timestamp<0)return E_INVALIDARG;
    try{c->resume.set(timestamp);if(discardCached){if(c->dxgi)c->moved=true;else c->latest=nullptr;c->hasWindowFrame=false;}return S_OK;}catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_move(HdrCapture* c,int x,int y){if(!c||c->window)return E_INVALIDARG;long long right=(long long)x+c->width(),bottom=(long long)y+c->height();if(x<c->monitorRect.left||y<c->monitorRect.top||right>c->monitorRect.right||bottom>c->monitorRect.bottom)return E_INVALIDARG;c->area={x,y,(LONG)right,(LONG)bottom};c->moved=true;return S_OK;}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_cursor(HdrCapture* c,int enabled){if(!c)return E_INVALIDARG;if(c->dxgi)return HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED);try{c->session.IsCursorCaptureEnabled(enabled!=0);return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_info(HdrCapture* c,int* colorspace,int* format){
    if(!c||!colorspace||!format)return E_INVALIDARG;
    *colorspace=c->outputInfo.ColorSpace;
    *format=(c->latest||c->hasWindowFrame)?DXGI_FORMAT_R16G16B16A16_FLOAT:DXGI_FORMAT_UNKNOWN;
    return S_OK;
}
extern "C" __declspec(dllexport) void __cdecl rr_hdr_close(HdrCapture* c){delete c;}
extern "C" __declspec(dllexport) HMONITOR __cdecl rr_hdr_window_monitor(HdrCapture* c){return c&&c->window?c->monitor:nullptr;}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_monitor_white_level(HMONITOR monitor,double* nits){
    if(!nits)return E_INVALIDARG;*nits=203;
    try{MONITORINFOEXW mi{};mi.cbSize=sizeof(mi);if(!monitor||!GetMonitorInfoW(monitor,&mi))return E_INVALIDARG;
        UINT32 paths=0,modes=0;LONG error=GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS,&paths,&modes);if(error)return HRESULT_FROM_WIN32(error);std::vector<DISPLAYCONFIG_PATH_INFO> p(paths);std::vector<DISPLAYCONFIG_MODE_INFO> m(modes);
        error=QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS,&paths,p.data(),&modes,m.data(),nullptr);if(error)return HRESULT_FROM_WIN32(error);
        for(UINT32 i=0;i<paths;i++){DISPLAYCONFIG_SOURCE_DEVICE_NAME source{};source.header={DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,sizeof(source),p[i].sourceInfo.adapterId,p[i].sourceInfo.id};if(DisplayConfigGetDeviceInfo(&source.header)||_wcsicmp(source.viewGdiDeviceName,mi.szDevice))continue;
            DISPLAYCONFIG_SDR_WHITE_LEVEL level{};level.header={DISPLAYCONFIG_DEVICE_INFO_GET_SDR_WHITE_LEVEL,sizeof(level),p[i].targetInfo.adapterId,p[i].targetInfo.id};error=DisplayConfigGetDeviceInfo(&level.header);if(error)return HRESULT_FROM_WIN32(error);
            if(level.SDRWhiteLevel==0||level.SDRWhiteLevel>125000)return E_INVALIDARG;*nits=level.SDRWhiteLevel*80.0/1000.0;return S_OK;}return DXGI_ERROR_NOT_FOUND;
    }catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_white_level(int x,int y,double* nits){
    return rr_hdr_monitor_white_level(MonitorFromPoint({x,y},MONITOR_DEFAULTTONULL),nits);
}
// Preflight display state without starting capture, audio or an encoder.
extern "C" __declspec(dllexport) int __cdecl rr_hdr_check(int x,int y,int w,int h){
    if(w<16||h<16||w>16384||h>16384||(long long)x+w>INT_MAX||(long long)y+h>INT_MAX)return E_INVALIDARG;
    try{RECT area{x,y,x+w,y+h};auto monitor=MonitorFromRect(&area,MONITOR_DEFAULTTONULL);MONITORINFO mi{sizeof(mi)};if(!monitor||!GetMonitorInfo(monitor,&mi)||x<mi.rcMonitor.left||y<mi.rcMonitor.top||area.right>mi.rcMonitor.right||area.bottom>mi.rcMonitor.bottom)return E_INVALIDARG;
        com_ptr<IDXGIFactory1> factory;check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory1),factory.put_void()));
        for(UINT a=0;;++a){com_ptr<IDXGIAdapter1> adapter;HRESULT hr=factory->EnumAdapters1(a,adapter.put());if(hr==DXGI_ERROR_NOT_FOUND)break;check_hresult(hr);for(UINT o=0;;++o){com_ptr<IDXGIOutput> output;hr=adapter->EnumOutputs(o,output.put());if(hr==DXGI_ERROR_NOT_FOUND)break;check_hresult(hr);DXGI_OUTPUT_DESC desc{};check_hresult(output->GetDesc(&desc));if(desc.Monitor==monitor){DXGI_OUTPUT_DESC1 info{};check_hresult(output.as<IDXGIOutput6>()->GetDesc1(&info));return info.ColorSpace==DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020?S_OK:HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED);}}}return DXGI_ERROR_NOT_FOUND;
    }catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_check_window(HWND window){
    if(!IsWindow(window)||IsIconic(window))return HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE);
    auto monitor=MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST);
    MONITORINFO info{sizeof(info)};
    if(!monitor||!GetMonitorInfo(monitor,&info))return E_INVALIDARG;
    return rr_hdr_check(info.rcMonitor.left,info.rcMonitor.top,16,16);
}
// Offscreen GPU upload/readback test uses the exact crop/rotation code above.
extern "C" __declspec(dllexport) int __cdecl rr_hdr_test_copy(const unsigned char* input,int tw,int th,int x,int y,int w,int h,int rotation,unsigned char* dest,int length){
    if(!input||!dest||tw<1||th<1||tw>4096||th>4096||x<0||y<0||w<1||h<1||(long long)w*h*8>length||rotation<1||rotation>4)return E_INVALIDARG;
    try{HdrCapture c;c.dxgi=true;c.rotation=(DXGI_MODE_ROTATION)rotation;c.area={x,y,x+w,y+h};check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,c.device.put(),nullptr,c.context.put()));D3D11_TEXTURE2D_DESC d{};d.Width=tw;d.Height=th;d.MipLevels=d.ArraySize=1;d.Format=DXGI_FORMAT_R16G16B16A16_FLOAT;d.SampleDesc.Count=1;d.Usage=D3D11_USAGE_DEFAULT;D3D11_SUBRESOURCE_DATA data{input,(UINT)tw*8,0};com_ptr<ID3D11Texture2D> texture;check_hresult(c.device->CreateTexture2D(&d,&data,texture.put()));c.copy(texture.get(),dest);return S_OK;}catch(...){return to_hresult();}}
