#include "FreedomSnapRec.Capture.cpp"
#include <cstdio>
int main(){
    try{
        Capture capture;capture.dxgi=true;POINT position{};GetCursorPos(&position);
        capture.region={position.x-8,position.y-8,position.x+8,position.y+8};capture.monitorRect=capture.region;
        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_WARP,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,capture.device.put(),nullptr,capture.context.put()));
        D3D11_TEXTURE2D_DESC desc{};desc.Width=16;desc.Height=16;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        check_hresult(capture.device->CreateTexture2D(&desc,nullptr,capture.staging.put()));
        unsigned char baseline[16*16*4];memset(baseline,47,sizeof(baseline));for(int i=3;i<sizeof(baseline);i+=4)baseline[i]=255;
        desc.Usage=D3D11_USAGE_DEFAULT;desc.CPUAccessFlags=0;D3D11_SUBRESOURCE_DATA data{baseline,64,0};com_ptr<ID3D11Texture2D> texture;check_hresult(capture.device->CreateTexture2D(&desc,&data,texture.put()));
        unsigned char pixels[sizeof(baseline)]{};DXGI_OUTDUPL_FRAME_INFO desktop{};desktop.LastPresentTime.QuadPart=1;
        if(capture.desktopFrame(texture.get(),desktop,pixels,false)!=1||memcmp(pixels,baseline,sizeof(pixels)))throw hresult_error(E_FAIL);
        for(int i=0;i<4;i++){
            check_hresult(rr_set_cursor(&capture,1));if(!capture.cursor||!capture.dc||!capture.moved||capture.held(pixels)!=1)throw hresult_error(E_FAIL);
            check_hresult(rr_set_cursor(&capture,0));if(capture.cursor||!capture.moved||capture.held(pixels)!=1||memcmp(pixels,baseline,sizeof(pixels)))throw hresult_error(E_FAIL);
        }
        if(rr_set_cursor(nullptr,1)!=E_INVALIDARG)throw hresult_error(E_FAIL);
        std::puts("PASS: repeated OFF/ON/OFF reuses cursor surface and restores the exact cached desktop without cursor trails; null handle rejected");return 0;
    }catch(hresult_error const& e){std::printf("FAIL 0x%08lx\n",(unsigned long)e.code().value);return 1;}catch(...){return 1;}
}
