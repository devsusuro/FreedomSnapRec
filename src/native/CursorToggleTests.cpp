#include "FreedomSnapRec.Capture.cpp"
#include <cstdio>
int main(){
    try{
        Capture capture;capture.dxgi=true;const POINT position{-32,64};
        capture.region={position.x-8,position.y-8,position.x+8,position.y+8};capture.monitorRect=capture.region;
        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_WARP,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,capture.device.put(),nullptr,capture.context.put()));
        D3D11_TEXTURE2D_DESC desc{};desc.Width=16;desc.Height=16;desc.MipLevels=1;desc.ArraySize=1;desc.Format=DXGI_FORMAT_B8G8R8A8_UNORM;desc.SampleDesc.Count=1;desc.Usage=D3D11_USAGE_STAGING;desc.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
        check_hresult(capture.device->CreateTexture2D(&desc,nullptr,capture.staging.put()));
        unsigned char baseline[16*16*4];memset(baseline,47,sizeof(baseline));for(int i=3;i<sizeof(baseline);i+=4)baseline[i]=255;
        desc.Usage=D3D11_USAGE_DEFAULT;desc.CPUAccessFlags=0;D3D11_SUBRESOURCE_DATA data{baseline,64,0};com_ptr<ID3D11Texture2D> texture;check_hresult(capture.device->CreateTexture2D(&desc,&data,texture.put()));
        unsigned char pixels[sizeof(baseline)]{};DXGI_OUTDUPL_FRAME_INFO desktop{};desktop.LastPresentTime.QuadPart=1;
        if(capture.desktopFrame(texture.get(),desktop,pixels,false)!=1||memcmp(pixels,baseline,sizeof(pixels)))throw hresult_error(E_FAIL);
        capture.pointerShape.info.Type=DXGI_OUTDUPL_POINTER_SHAPE_TYPE_COLOR;
        capture.pointerShape.info.Width=capture.pointerShape.info.Height=1;
        capture.pointerShape.info.Pitch=4;
        capture.pointerShape.bytes={24,25,26,255};
        capture.separatePointer=true;capture.pointerPositionKnown=true;
        // Cover the centre, both corners and a point just outside the capture.
        const POINT offsets[]={{8,8},{0,0},{15,15},{16,8},{8,8}};
        for(auto offset:offsets){
            capture.pointerPosition={capture.region.left+offset.x,capture.region.top+offset.y};
            unsigned char expected[sizeof(baseline)];memcpy(expected,baseline,sizeof(expected));
            if(offset.x<16)memcpy(expected+(offset.y*16+offset.x)*4,capture.pointerShape.bytes.data(),4);
            check_hresult(rr_set_cursor(&capture,1));
            if(!capture.cursor||!capture.moved||capture.held(pixels)!=1||memcmp(pixels,expected,sizeof(pixels)))throw hresult_error(E_FAIL);
            check_hresult(rr_set_cursor(&capture,0));
            if(capture.cursor||!capture.moved||capture.held(pixels)!=1||memcmp(pixels,baseline,sizeof(pixels)))throw hresult_error(E_FAIL);
        }
        if(rr_set_cursor(nullptr,1)!=E_INVALIDARG)throw hresult_error(E_FAIL);
        std::puts("PASS: repeated OFF/ON/OFF renders the clipped pointer and restores the exact cached desktop without cursor trails; null handle rejected");return 0;
    }catch(hresult_error const& e){std::printf("FAIL 0x%08lx\n",(unsigned long)e.code().value);return 1;}catch(...){return 1;}
}
