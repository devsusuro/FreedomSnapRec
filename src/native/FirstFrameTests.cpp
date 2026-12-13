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
        gpu.discardBefore(2,true);
        if(gpu.desktopFrame(texture.get(),desktop)!=0||gpu.hasCandidate||gpu.latest.get()!=held)throw hresult_error(E_FAIL);
        std::puts("PASS: GPU discards a queued pre-resume image and keeps the accepted image");
        return 0;
    }catch(hresult_error const& e){std::printf("FAIL: 0x%08lx\n",(unsigned long)e.code().value);return 1;}
    catch(...){std::puts("FAIL: unexpected exception");return 1;}
}
