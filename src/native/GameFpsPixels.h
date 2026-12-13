#pragma once
#include <windows.h>
#include <algorithm>
#include <cmath>
#include <cstring>
#include <cstddef>
namespace gamefps {
struct PixelFormat {
    UINT bytes{},red{},green{},blue{};
    static PixelFormat D3D(int format){switch(format){case 21:case 22:return{4,0xff0000,0xff00,0xff};case 23:return{2,0xf800,0x7e0,0x1f};case 24:case 25:return{2,0x7c00,0x3e0,0x1f};case 31:return{4,0x3ff,0xffc00,0x3ff00000};case 32:case 33:return{4,0xff,0xff00,0xff0000};case 35:return{4,0x3ff00000,0xffc00,0x3ff};default:return{};}}
    static unsigned Shift(UINT mask){unsigned n=0;while(mask&&!(mask&1)){mask>>=1;++n;}return n;}
    UINT Blend(UINT value,const BYTE* rgba,float opacity)const{float alpha=rgba[3]*(opacity/255.f);if(alpha<=0)return value;UINT result=value;UINT masks[]{red,green,blue};for(int c=0;c<3;++c){unsigned shift=Shift(masks[c]);UINT max=masks[c]>>shift;float original=float((value&masks[c])>>shift);float next=original*(1-alpha)+(rgba[2-c]/255.f)*max*alpha;UINT code=(std::min)(max,UINT(next+.5f));result=(result&~masks[c])|(code<<shift);}return result;}
    void Composite(void* data,ptrdiff_t pitch,UINT width,UINT height,const BYTE* raster,UINT rasterPitch,float opacity)const{for(UINT y=0;y<height;++y)for(UINT x=0;x<width;++x){auto* pixel=static_cast<BYTE*>(data)+ptrdiff_t(y)*pitch+x*bytes;UINT value{};memcpy(&value,pixel,bytes);value=Blend(value,raster+size_t(y)*rasterPitch+x*4,opacity);memcpy(pixel,&value,bytes);}}
};
}
