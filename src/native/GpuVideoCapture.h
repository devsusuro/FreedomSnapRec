#pragma once
struct GpuCaptureEvent {HANDLE handle=CreateEventW(nullptr,FALSE,FALSE,nullptr);GpuCaptureEvent(){if(!handle)throw_last_error();}~GpuCaptureEvent(){if(handle)CloseHandle(handle);}};
struct GpuVideoCapture {
    std::shared_ptr<GpuCaptureEvent> frameReady=std::make_shared<GpuCaptureEvent>();event_token frameToken{};
    com_ptr<ID3D11Device> device;com_ptr<ID3D11DeviceContext> context;com_ptr<ID3D11Texture2D> latest,candidate;
    IDirect3DDevice winDevice{nullptr};winrt::Windows::Graphics::SizeInt32 poolSize{},initialPoolSize{};
    WindowCaptureLayout layout;Direct3D11CaptureFramePool pool{nullptr};GraphicsCaptureSession session{nullptr};
    com_ptr<IDXGIOutputDuplication> duplication;com_ptr<IDXGIOutput6> output;
    RECT area{},monitorRect{};HMONITOR monitor=nullptr;HWND window=nullptr;bool hdr=false,client=false,apartment=false,dxgi=false,moved=true,allowSdr=false,hasCandidate=false,resend=false;long long nextCheck=0;
    CaptureResumeTime resume;
    bool separatePointer=true,latestHasPointer=false;
    DesktopCursorDetector cursorDetector;
    RECT candidateClient{},latestClient{};
    DesktopCursorInk candidateInk,latestInk;
    com_ptr<ID3D11Texture2D> cursorStaging;
    std::vector<unsigned char> fringePixels;
    ULONGLONG nextWhiteCheck=0;
    float scRgbWhite=1;

    // Only a cursor crossing from another output needs a readback of the overlapping pixels.
    DesktopCursorPatch readFringe(ID3D11Texture2D* texture,RECT clip){
        D3D11_TEXTURE2D_DESC d{};texture->GetDesc(&d);
        bool fp16=d.Format==DXGI_FORMAT_R16G16B16A16_FLOAT;
        if(!fp16&&d.Format!=DXGI_FORMAT_B8G8R8A8_UNORM)return {};
        if(fp16&&GetTickCount64()>=nextWhiteCheck){
            double nits=0;
            if(SUCCEEDED(rr_hdr_white_level(monitorRect.left,monitorRect.top,&nits)))scRgbWhite=float(nits/80);
            nextWhiteCheck=GetTickCount64()+1000;
        }
        size_t bytesPerPixel=fp16?8:4;
        UINT w=clip.right-clip.left,h=clip.bottom-clip.top;
        UINT left=clip.left-monitorRect.left,top=clip.top-monitorRect.top;
        if(w>d.Width||h>d.Height||left>d.Width-w||top>d.Height-h)return {};
        D3D11_TEXTURE2D_DESC previous{};
        if(cursorStaging)cursorStaging->GetDesc(&previous);
        if(previous.Width!=w||previous.Height!=h||previous.Format!=d.Format){
            d.Width=w;d.Height=h;d.Usage=D3D11_USAGE_STAGING;
            d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;d.BindFlags=d.MiscFlags=0;
            com_ptr<ID3D11Texture2D> next;check_hresult(device->CreateTexture2D(&d,nullptr,next.put()));
            cursorStaging=std::move(next);
        }
        fringePixels.resize(size_t(w)*h*bytesPerPixel);
        D3D11_BOX box{left,top,0,left+w,top+h,1};
        context->CopySubresourceRegion(cursorStaging.get(),0,0,0,0,texture,0,&box);
        D3D11_MAPPED_SUBRESOURCE mapped{};
        check_hresult(context->Map(cursorStaging.get(),0,D3D11_MAP_READ,0,&mapped));
        for(UINT y=0;y<h;++y)
            memcpy(fringePixels.data()+size_t(y)*w*bytesPerPixel,static_cast<const BYTE*>(mapped.pData)+size_t(y)*mapped.RowPitch,size_t(w)*bytesPerPixel);
        context->Unmap(cursorStaging.get(),0);
        return {fringePixels.data(),clip,fp16?scRgbWhite:0};
    }
    void updateCursorOverlap(){auto overlap=latestInk.in(area);latestHasPointer=!IsRectEmpty(&overlap);}

    ~GpuVideoCapture(){try{if(pool)pool.FrameArrived(frameToken);}catch(...){}try{if(session)session.Close();if(pool)pool.Close();}catch(...){}session=nullptr;pool=nullptr;winDevice=nullptr;latest=nullptr;duplication=nullptr;output=nullptr;if(apartment)RoUninitialize();}
    void init(ID3D11Device* d,ID3D11DeviceContext* c,int x,int y,int w,int h,int method,HWND target,bool onlyClient,bool useHdr,bool diagnostic){
        device.copy_from(d);context.copy_from(c);area={x,y,x+w,y+h};window=target;client=onlyClient;hdr=useHdr;allowSdr=diagnostic;dxgi=method==1&&!window;
        check_hresult(RoInitialize(RO_INIT_MULTITHREADED));apartment=true;
        monitor=window?MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST):MonitorFromRect(&area,MONITOR_DEFAULTTONULL);MONITORINFO mi{sizeof(mi)};if(!monitor||!GetMonitorInfo(monitor,&mi))throw hresult_error(E_INVALIDARG);monitorRect=mi.rcMonitor;
        if(!window&&(area.left<monitorRect.left||area.top<monitorRect.top||area.right>monitorRect.right||area.bottom>monitorRect.bottom))throw hresult_error(E_INVALIDARG);
        com_ptr<IDXGIAdapter> adapter;check_hresult(device.as<IDXGIDevice>()->GetAdapter(adapter.put()));
        for(UINT i=0;;i++){com_ptr<IDXGIOutput> item;HRESULT hr=adapter->EnumOutputs(i,item.put());if(hr==DXGI_ERROR_NOT_FOUND)break;check_hresult(hr);DXGI_OUTPUT_DESC info{};check_hresult(item->GetDesc(&info));if(info.Monitor==monitor){output=item.as<IDXGIOutput6>();if(info.Rotation!=DXGI_MODE_ROTATION_IDENTITY)throw hresult_error(E_NOTIMPL);break;}}
        // Restrict the first GPU-memory path to capture and encode on the same adapter.
        if(!output)throw hresult_error(DXGI_ERROR_UNSUPPORTED);checkOutput();
        if(dxgi){if(hdr){DXGI_FORMAT formats[]={DXGI_FORMAT_R16G16B16A16_FLOAT,DXGI_FORMAT_B8G8R8A8_UNORM};check_hresult(output->DuplicateOutput1(device.get(),0,2,formats,duplication.put()));}else check_hresult(output.as<IDXGIOutput1>()->DuplicateOutput(device.get(),duplication.put()));}
        else{GraphicsCaptureItem item{nullptr};auto interop=get_activation_factory<GraphicsCaptureItem,IGraphicsCaptureItemInterop>();if(window)layout.begin(window,client);
            if(window)check_hresult(interop->CreateForWindow(window,guid_of<GraphicsCaptureItem>(),put_abi(item)));else check_hresult(interop->CreateForMonitor(monitor,guid_of<GraphicsCaptureItem>(),put_abi(item)));com_ptr<IInspectable> inspectable;check_hresult(CreateDirect3D11DeviceFromDXGIDevice(device.as<IDXGIDevice>().get(),inspectable.put()));winDevice=inspectable.as<IDirect3DDevice>();initialPoolSize=poolSize=item.Size();
            if(window)initialPoolSize=poolSize=layout.extent(client?layout.clientBounds(window):RECT{},area,poolSize);
            pool=Direct3D11CaptureFramePool::CreateFreeThreaded(winDevice,hdr?DirectXPixelFormat::R16G16B16A16Float:DirectXPixelFormat::B8G8R8A8UIntNormalized,2,poolSize);frameToken=pool.FrameArrived([ready=frameReady](auto const&,auto const&){SetEvent(ready->handle);});session=pool.CreateCaptureSession(item);session.IsCursorCaptureEnabled(false);session.StartCapture();}
    }
    void checkOutput(){DXGI_OUTPUT_DESC1 info{};check_hresult(output->GetDesc1(&info));MONITORINFO mi{sizeof(mi)};if(!info.AttachedToDesktop||info.Rotation!=DXGI_MODE_ROTATION_IDENTITY||!GetMonitorInfo(monitor,&mi)||memcmp(&mi.rcMonitor,&monitorRect,sizeof(RECT)))throw hresult_error(DXGI_ERROR_ACCESS_LOST);if(hdr&&!allowSdr&&info.ColorSpace!=DXGI_COLOR_SPACE_RGB_FULL_G2084_NONE_P2020)throw hresult_error(HRESULT_FROM_WIN32(ERROR_NOT_SUPPORTED));}
    void discardBefore(long long timestamp,bool keepPrevious){
        resume.set(timestamp);
        // Desktop Duplication reports each desktop once. An image the caller
        // dropped is still on the screen unless the next read finds a newer one.
        resend=dxgi&&hasCandidate;
        hasCandidate=false;
        if(!keepPrevious)latest=nullptr;
    }
    void cache(ID3D11Texture2D* texture,const winrt::Windows::Graphics::SizeInt32* content=nullptr){
        D3D11_TEXTURE2D_DESC source{};
        texture->GetDesc(&source);
        if(source.Format!=(hdr?DXGI_FORMAT_R16G16B16A16_FLOAT:DXGI_FORMAT_B8G8R8A8_UNORM))throw hresult_error(DXGI_ERROR_UNSUPPORTED);
        // The candidate owns exactly the valid part of this presentation. On
        // resize, the WGC pool surface can be larger or smaller than ContentSize.
        auto d=source;
        if(content){
            d.Width=(std::min)(d.Width,static_cast<UINT>(content->Width));
            d.Height=(std::min)(d.Height,static_cast<UINT>(content->Height));
        }
        // Keep the original coordinates for restore(), but omit pixels beyond
        // the right and bottom of the fixed recording canvas. Never cap the pool.
        if(window&&content){
            LONG x=client?(std::max)(0L,candidateClient.left):0L;
            LONG y=client?(std::max)(0L,candidateClient.top):0L;
            d.Width=(std::min)(d.Width,UINT(x)+UINT(area.right-area.left));
            d.Height=(std::min)(d.Height,UINT(y)+UINT(area.bottom-area.top));
        }
        D3D11_TEXTURE2D_DESC old{};
        if(candidate)candidate->GetDesc(&old);
        if(!candidate||old.Width!=d.Width||old.Height!=d.Height){
            d.Usage=D3D11_USAGE_DEFAULT;
            d.CPUAccessFlags=d.BindFlags=d.MiscFlags=0;
            com_ptr<ID3D11Texture2D> next;
            check_hresult(device->CreateTexture2D(&d,nullptr,next.put()));
            candidate=std::move(next);
        }
        if(d.Width==source.Width&&d.Height==source.Height)context->CopyResource(candidate.get(),texture);
        else{
            D3D11_BOX box{0,0,0,d.Width,d.Height,1};
            context->CopySubresourceRegion(candidate.get(),0,0,0,0,texture,0,&box);
        }
        hasCandidate=true;resend=false;
    }
    int unchanged(){
        if(resend){resend=false;hasCandidate=true;return 1;}
        return moved&&latest?1:0;
    }
    void accept(){
        if(hasCandidate){std::swap(latest,candidate);latestClient=candidateClient;latestInk=std::move(candidateInk);updateCursorOverlap();hasCandidate=false;}
    }
    bool compositeCursor()const{return !dxgi||!latest||!latestHasPointer;}
    int desktopFrame(ID3D11Texture2D* texture,const DXGI_OUTDUPL_FRAME_INFO& info){
        if(info.PointerShapeBufferSize)cursorDetector.shapeChanged();
        if(info.LastMouseUpdateTime.QuadPart)separatePointer=info.PointerPosition.Visible!=FALSE;
        // A pointer-only first update may expose an uninitialized black texture.
        // Require an actual desktop presentation, just as the CPU capture path does.
        // Legitimate black desktop images are accepted based on their presentation time.
        if(info.LastPresentTime.QuadPart){
            if(!resume.reached())return 0;
            cache(texture);
            // A non-separate pointer can be hidden as well as already drawn.
            // Preserve this decision with the texture, including during pointer-only updates.
            candidateInk=separatePointer?DesktopCursorInk{}:cursorDetector.observe(monitorRect,[&](RECT clip){
                return readFringe(texture,clip);
            },info.LastPresentTime.QuadPart,&area);
            return 1;
        }
        return unchanged();
    }
    int read(){hasCandidate=false;if(window){
            if(!IsWindow(window))throw hresult_error(HRESULT_FROM_WIN32(ERROR_INVALID_WINDOW_HANDLE));
            // A WGC window can move while the original HDR output remains healthy.
            if(hdr&&MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST)!=monitor)throw hresult_error(DXGI_ERROR_ACCESS_LOST);
        }
        if(GetTickCount64()>=nextCheck){checkOutput();nextCheck=GetTickCount64()+500;}if(window&&IsIconic(window))return 0;
        if(dxgi){if(!latest||!separatePointer)cursorDetector.beginDesktopRead();else cursorDetector.beforeTime=0;
            DXGI_OUTDUPL_FRAME_INFO info{};com_ptr<IDXGIResource> resource;HRESULT hr=duplication->AcquireNextFrame(0,&info,resource.put());if(hr==DXGI_ERROR_WAIT_TIMEOUT)return unchanged();check_hresult(hr);int result=0;try{com_ptr<ID3D11Texture2D> texture;if(info.LastPresentTime.QuadPart)texture=resource.as<ID3D11Texture2D>();result=desktopFrame(texture.get(),info);}catch(...){duplication->ReleaseFrame();throw;}check_hresult(duplication->ReleaseFrame());return result;}
        if(window&&layout.refresh(*this,client,area,hdr?DirectXPixelFormat::R16G16B16A16Float:DirectXPixelFormat::B8G8R8A8UIntNormalized,[&](auto& replacement){
            auto token=replacement.FrameArrived([ready=frameReady](auto const&,auto const&){SetEvent(ready->handle);});
            pool.FrameArrived(frameToken);
            frameToken=token;
        }))return 0;
        auto frame=pool.TryGetNextFrame();if(!frame)return moved&&latest?1:0;
        if(frame.SystemRelativeTime().count()<resume.wgc){frame.Close();return 0;}
        auto size=frame.ContentSize();
        if(size.Width<=0||size.Height<=0){frame.Close();return 0;}
        if(window&&layout.burst&&(size.Width>poolSize.Width||size.Height>poolSize.Height)){
            frame.Close();
            size=layout.targetSize(size,initialPoolSize,poolSize);
            pool.Recreate(winDevice,hdr?DirectXPixelFormat::R16G16B16A16Float:DirectXPixelFormat::B8G8R8A8UIntNormalized,2,size);
            poolSize=size;
            return 0;
        }
        try{
            com_ptr<ID3D11Texture2D> texture;
            check_hresult(frame.Surface().as<IDirect3DDxgiInterfaceAccess>()->GetInterface(__uuidof(ID3D11Texture2D),texture.put_void()));
            if(window&&client){
                candidateClient=layout.frameBounds(window,size);
                if(IsRectEmpty(&candidateClient)){frame.Close();return 0;}
                layout.observe(candidateClient,area,size,texture.get());
            }
            cache(texture.get(),&size);
        }catch(...){frame.Close();throw;}
        frame.Close();
        if(window)size=layout.targetSize(size,initialPoolSize,poolSize);
        if(size.Width!=poolSize.Width||size.Height!=poolSize.Height){
            pool.Recreate(winDevice,hdr?DirectXPixelFormat::R16G16B16A16Float:DirectXPixelFormat::B8G8R8A8UIntNormalized,2,size);
            poolSize=size;
        }
        return 1;
    }
    void restore(ID3D11Texture2D* scene,ID3D11RenderTargetView* target){
        const float black[]={0,0,0,1};
        if(!latest){context->ClearRenderTargetView(target,black);return;}
        D3D11_TEXTURE2D_DESC source{},output{};
        latest->GetDesc(&source);
        scene->GetDesc(&output);
        LONG w=(std::min)(area.right-area.left,static_cast<LONG>(output.Width));
        LONG h=(std::min)(area.bottom-area.top,static_cast<LONG>(output.Height));
        LONG x=window?0:area.left-monitorRect.left;
        LONG y=window?0:area.top-monitorRect.top;
        if(window&&client){
            // Use the geometry from this texture, including during a session switch.
            x=latestClient.left;y=latestClient.top;
            w=(std::min)(w,latestClient.right-x);h=(std::min)(h,latestClient.bottom-y);
        }
        RECT requested{x,y,x+w,y+h},available{0,0,static_cast<LONG>(source.Width),static_cast<LONG>(source.Height)},copy{};
        BOOL visible=IntersectRect(&copy,&requested,&available);
        if(!visible||copy.right-copy.left!=static_cast<LONG>(output.Width)||copy.bottom-copy.top!=static_cast<LONG>(output.Height))
            context->ClearRenderTargetView(target,black);
        if(visible){
            D3D11_BOX box{UINT(copy.left),UINT(copy.top),0,UINT(copy.right),UINT(copy.bottom),1};
            context->CopySubresourceRegion(scene,0,UINT(copy.left-x),UINT(copy.top-y),0,latest.get(),0,&box);
        }
        moved=false;
    }
    void move(int x,int y){int w=area.right-area.left,h=area.bottom-area.top;if(window||x<monitorRect.left||y<monitorRect.top||x+w>monitorRect.right||y+h>monitorRect.bottom)throw hresult_error(E_INVALIDARG);area={x,y,x+w,y+h};updateCursorOverlap();moved=true;}
};
