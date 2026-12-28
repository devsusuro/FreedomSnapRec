// Standalone regression test. Uses WARP textures; no desktop or pointer changes.
#include "FreedomSnapRec.Capture.cpp"
#include <cstdio>

int main(){
    try{
        Capture capture;capture.dxgi=true;capture.region={0,0,16,16};capture.monitorRect=capture.region;
        DXGI_OUTDUPL_FRAME_INFO pointer{};pointer.LastMouseUpdateTime.QuadPart=1;
        unsigned char pixels[16*16*4];memset(pixels,91,sizeof(pixels));
        if(capture.desktopFrame(nullptr,pointer,pixels,false)!=0||pixels[0]!=91)throw hresult_error(E_FAIL);
        std::puts("PASS: first pointer-only update is rejected without reading its texture");
        if(capture.desktopFrame(nullptr,pointer,pixels,true)!=0||pixels[0]!=91)throw hresult_error(E_FAIL);
        std::puts("PASS: first screenshot pointer-only update is also rejected");
        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_WARP,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,capture.device.put(),nullptr,capture.context.put()));
        D3D11_TEXTURE2D_DESC desc{};desc.Width=16;desc.Height=16;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        check_hresult(capture.device->CreateTexture2D(&desc,nullptr,capture.staging.put()));
        unsigned char black[sizeof(pixels)]{};for(int i=3;i<sizeof(black);i+=4)black[i]=255;
        desc.Usage=D3D11_USAGE_DEFAULT;desc.CPUAccessFlags=0;D3D11_SUBRESOURCE_DATA data{black,16*4,0};com_ptr<ID3D11Texture2D> texture;
        check_hresult(capture.device->CreateTexture2D(&desc,&data,texture.put()));
        DXGI_OUTDUPL_FRAME_INFO desktop{};desktop.LastPresentTime.QuadPart=1;
        if(capture.desktopFrame(texture.get(),desktop,pixels,false)!=1||memcmp(pixels,black,sizeof(pixels))!=0)throw hresult_error(E_FAIL);
        std::puts("PASS: valid completely black first desktop frame is accepted unchanged");
        memset(pixels,91,sizeof(pixels));
        if(capture.desktopFrame(nullptr,pointer,pixels,false)!=0||pixels[0]!=91)throw hresult_error(E_FAIL);
        std::puts("PASS: pointer-only update without recorded cursor does not create a video frame");
        capture.moved=true;
        if(capture.desktopFrame(nullptr,pointer,pixels,false)!=1||capture.moved||memcmp(pixels,black,sizeof(pixels))!=0)throw hresult_error(E_FAIL);
        std::puts("PASS: moved recording area uses the valid cached desktop");
        memset(pixels,91,sizeof(pixels));
        if(capture.desktopFrame(nullptr,pointer,pixels,true)!=1||memcmp(pixels,black,sizeof(pixels))!=0)throw hresult_error(E_FAIL);
        std::puts("PASS: screenshot pointer-only update uses the valid cache");
        GpuVideoCapture gpu;gpu.device=capture.device;gpu.context=capture.context;
        if(gpu.desktopFrame(nullptr,pointer)!=0||gpu.latest)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU capture ignores first pointer-only update without reading a texture");
        if(gpu.desktopFrame(texture.get(),desktop)!=1||gpu.latest||!gpu.hasCandidate)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU keeps a captured candidate separate until it is accepted");
        gpu.accept();
        if(!gpu.latest||gpu.hasCandidate)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU capture accepts a valid black desktop presentation");
        auto held=gpu.latest.get();gpu.moved=false;
        if(gpu.desktopFrame(nullptr,pointer)!=0||gpu.latest.get()!=held)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU pointer-only update keeps the cached image without marking it changed");
        gpu.moved=true;
        if(gpu.desktopFrame(nullptr,pointer)!=1||gpu.latest.get()!=held)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU capture-area movement can redraw the cached image");
        if(gpu.desktopFrame(texture.get(),desktop)!=1||!gpu.hasCandidate||gpu.latest.get()!=held)throw hresult_error(E_FAIL);
        gpu.dxgi=true;
        auto now=[]{LARGE_INTEGER t{};QueryPerformanceCounter(&t);return t.QuadPart;};
        const long long future=now()+(1LL<<50);
        gpu.hasCandidate=false;gpu.discardBefore(future,true);
        if(gpu.desktopFrame(texture.get(),desktop)!=0||gpu.hasCandidate||gpu.latest.get()!=held)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU rejects a read made before the resume and keeps the accepted image");
        gpu.discardBefore(now(),true);
        if(gpu.desktopFrame(texture.get(),desktop)!=1||!gpu.hasCandidate||gpu.latest.get()!=held)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU accepts the desktop that was presented during the pause and is still shown");
        auto dropped=gpu.candidate.get();gpu.moved=false;gpu.discardBefore(now(),true);
        if(gpu.hasCandidate||gpu.unchanged()!=1||!gpu.hasCandidate)throw hresult_error(E_FAIL);
        gpu.accept();
        if(gpu.latest.get()!=dropped||gpu.unchanged()!=0)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU delivers a dropped desktop once when nothing newer was presented");
        auto solid=[&](unsigned char blue,unsigned char green,unsigned char red){
            unsigned char data[16*16*4];for(int i=0;i<16*16*4;i+=4){data[i]=blue;data[i+1]=green;data[i+2]=red;data[i+3]=255;}
            D3D11_SUBRESOURCE_DATA fill{data,16*4,0};com_ptr<ID3D11Texture2D> result;
            check_hresult(capture.device->CreateTexture2D(&desc,&fill,result.put()));return result;
        };
        auto red=solid(0,0,255),blue=solid(255,0,0);
        if(capture.desktopFrame(red.get(),desktop,pixels,false)!=1||pixels[2]!=255)throw hresult_error(E_FAIL);
        check_hresult(rr_capture_resume(&capture,future,0));
        if(capture.desktopFrame(blue.get(),desktop,pixels,false)!=0||pixels[2]!=255||capture.held(pixels)!=0)throw hresult_error(E_FAIL);
        std::puts("PASS: a read made before the resume is rejected and the accepted image stays");
        check_hresult(rr_capture_resume(&capture,now(),0));
        if(capture.desktopFrame(blue.get(),desktop,pixels,false)!=1||pixels[0]!=255||pixels[2]!=0)throw hresult_error(E_FAIL);
        std::puts("PASS: the desktop presented during the pause is recorded after the resume");
        if(capture.desktopFrame(red.get(),desktop,pixels,false)!=1)throw hresult_error(E_FAIL);
        memset(pixels,91,sizeof(pixels));
        check_hresult(rr_capture_resume(&capture,now(),1));
        if(capture.held(pixels)!=1||pixels[0]!=0||pixels[2]!=255||capture.held(pixels)!=0)throw hresult_error(E_FAIL);
        std::puts("PASS: a dropped read is delivered once when nothing newer was presented");
        check_hresult(rr_capture_resume(&capture,now(),1));
        capture.separatePointer=true; // Clean synthetic frame, independent of the system cursor.
        if(capture.desktopFrame(blue.get(),desktop,pixels,false)!=1||pixels[0]!=255||capture.held(pixels)!=0)throw hresult_error(E_FAIL);
        std::puts("PASS: a newer desktop replaces the dropped read");
        capture.pointerShape.info.Type=DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR;
        capture.pointerShape.info.Width=capture.pointerShape.info.Height=1;
        capture.pointerShape.info.Pitch=4;
        capture.pointerShape.bytes={24,25,26,255};
        capture.cursor=true;pointer.PointerPosition.Visible=TRUE;pointer.PointerPosition.Position={4,4};
        check_hresult(rr_capture_resume(&capture,now(),0));
        if(capture.desktopFrame(nullptr,pointer,pixels,false)!=1||capture.pointerPosition.x!=4||capture.pointerPosition.y!=4||
            memcmp(pixels+(4*16+4)*4,capture.pointerShape.bytes.data(),4))throw hresult_error(E_FAIL);
        std::puts("PASS: a cursor moved during the pause is redrawn after the resume");
        return 0;
    }catch(hresult_error const& e){std::printf("FAIL: 0x%08lx\n",(unsigned long)e.code().value);return 1;}
    catch(...){std::puts("FAIL: unexpected exception");return 1;}
}
