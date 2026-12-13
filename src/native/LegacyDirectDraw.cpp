#include "LegacyCapture.h"
#include "PhysicalClientRect.h"
#include "LegacyFpsOverlay.h"
#include <ddraw.h>
#include <array>
#include <atomic>
#include <cstdlib>
#include <intrin.h>
#include <list>
#include <tmmintrin.h>
#include <vector>
#include "LegacyDrawGeometry.h"
#include "LegacyGdiSource.h"
#include "DirectDrawRectUnlock.h"
#include "BgraCaptureCopy.h"
namespace legacy {
namespace {
// Process-local diagnostic memory only; no files, windows or device changes.
HANDLE drawDiagnosticMap{};volatile LONG64* drawDiagnostic{};
constexpr size_t DrawTransferCapacity=1024;
struct DrawTransferEntry {
    volatile LONG64 serial;
    UINT64 tick,source,destination;
    DWORD sourceWidth,sourceHeight,destinationWidth,destinationHeight;
    RECT from,to;
    DWORD operation,flags,sourceCaps,destinationCaps;
};
struct DrawTransferMap {
    UINT64 version,capacity,entryBytes;
    volatile LONG64 last,enabledUntil;
    DrawTransferEntry entries[DrawTransferCapacity];
};
static_assert(sizeof(DrawTransferEntry)==96&&offsetof(DrawTransferMap,entries)==40);
HANDLE drawTransferHandle{};DrawTransferMap* drawTransfers{};
void InitDrawTransfers(){
    wchar_t name[120];swprintf_s(name,L"Local\\SnapRec.DrawTransfers.%lu",GetCurrentProcessId());
    drawTransferHandle=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(DrawTransferMap),name);
    if(!drawTransferHandle)return;
    drawTransfers=static_cast<DrawTransferMap*>(MapViewOfFile(drawTransferHandle,FILE_MAP_ALL_ACCESS,0,0,sizeof(DrawTransferMap)));
    if(!drawTransfers)return;
    drawTransfers->capacity=DrawTransferCapacity;drawTransfers->entryBytes=sizeof(DrawTransferEntry);drawTransfers->version=1;
}
enum DrawField { Magic,Callbacks,Captures,Published,Stage,LastHr,Caps,PixelFlags,FourCC,Bits,Width,Height,Blts,Flips,Unlocks,Other,CropLeft,CropTop,CropRight,CropBottom,ClientWidth,ClientHeight,OriginX,OriginY,
    BltTraceVersion,BltTraceSequence,BltSourceWidth,BltSourceHeight,BltSourceLeft,BltSourceTop,BltSourceRight,BltSourceBottom,
    BltDestinationLeft,BltDestinationTop,BltDestinationRight,BltDestinationBottom,BltClientLeft,BltClientTop,BltClientRight,BltClientBottom,
    BltUsesSource,BltFlags,BltTick,BltPublication,
    RegionSequence,RegionWindow,RegionTick,RegionClientLeft,RegionClientTop,RegionClientRight,RegionClientBottom,
    RegionContentLeft,RegionContentTop,RegionContentRight,RegionContentBottom,DrawFieldCount };
static_assert(RegionSequence==44&&DrawFieldCount==55);
void DrawSet(DrawField field,LONG64 value){if(drawDiagnostic)InterlockedExchange64(drawDiagnostic+field,value);}
void DrawCount(DrawField field){if(drawDiagnostic)InterlockedIncrement64(drawDiagnostic+field);}
void DrawStage(LONG64 stage,HRESULT hr=S_OK){DrawSet(Stage,stage);DrawSet(LastHr,static_cast<DWORD>(hr));}
void InitDrawDiagnostic(){if(drawDiagnostic)return;wchar_t name[120];swprintf_s(name,L"Local\\SnapRec.DirectDrawDiagnostic.%lu",GetCurrentProcessId());
    constexpr DWORD bytes=DrawFieldCount*sizeof(LONG64);
    drawDiagnosticMap=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,bytes,name);
    if(drawDiagnosticMap)drawDiagnostic=static_cast<volatile LONG64*>(MapViewOfFile(drawDiagnosticMap,FILE_MAP_ALL_ACCESS,0,0,bytes));
    if(drawDiagnostic){DrawSet(Magic,0x4444525731ll);InitDrawTransfers();}DrawStage(1);}
void DrawCall(DrawField field){DrawCount(Callbacks);DrawCount(field);}
void PublishDrawRegion(HWND window,const RECT& client,const RECT& content){
    if(!drawDiagnostic)return;
    DrawCount(RegionSequence);
    DrawSet(RegionWindow,reinterpret_cast<UINT_PTR>(window));DrawSet(RegionTick,GetTickCount64());
    DrawSet(RegionClientLeft,client.left);DrawSet(RegionClientTop,client.top);DrawSet(RegionClientRight,client.right);DrawSet(RegionClientBottom,client.bottom);
    DrawSet(RegionContentLeft,content.left);DrawSet(RegionContentTop,content.top);DrawSet(RegionContentRight,content.right);DrawSet(RegionContentBottom,content.bottom);
    DrawCount(RegionSequence);
}
thread_local bool readingDraw=false;
thread_local unsigned drawDepth=0;
thread_local unsigned releasingDraw=0;
struct DrawOperation {bool outer;DrawOperation():outer(drawDepth++==0){}~DrawOperation(){--drawDepth;}};
struct DrawDib {
    HDC dc{};
    HBITMAP bitmap{},previous{};
    void* pixels{};
    UINT width{},height{};
    void Reset(){
        if(dc&&previous)SelectObject(dc,previous);
        if(bitmap)DeleteObject(bitmap);
        if(dc)DeleteDC(dc);
        dc=nullptr;bitmap=previous=nullptr;pixels=nullptr;width=height=0;
    }
    ~DrawDib(){Reset();}
    bool Open(HDC compatible,UINT w,UINT h){
        if(pixels&&width==w&&height==h)return true;
        Reset();
        BITMAPINFO info{};
        info.bmiHeader={sizeof(BITMAPINFOHEADER),static_cast<LONG>(w),-static_cast<LONG>(h),1,32,BI_RGB};
        dc=CreateCompatibleDC(compatible);if(!dc)return false;
        bitmap=CreateDIBSection(dc,&info,DIB_RGB_COLORS,&pixels,nullptr,0);
        if(!bitmap||!pixels){Reset();return false;}
        auto old=SelectObject(dc,bitmap);
        if(!old||old==HGDI_ERROR){Reset();return false;}
        previous=static_cast<HBITMAP>(old);width=w;height=h;
        return true;
    }
};
bool MatchDrawRgb(const BYTE* actual,const BYTE* expected,UINT pixels){
    const auto mask=_mm_set1_epi32(0x00ffffff),zero=_mm_setzero_si128();
    for(;pixels>=4;pixels-=4,actual+=16){
        auto candidate=expected?_mm_loadu_si128(reinterpret_cast<const __m128i*>(expected)):zero;
        auto value=_mm_loadu_si128(reinterpret_cast<const __m128i*>(actual));
        auto changed=_mm_and_si128(_mm_xor_si128(candidate,value),mask);
        if(_mm_movemask_epi8(_mm_cmpeq_epi8(changed,zero))!=0xffff)return false;
        if(expected)expected+=16;
    }
    for(;pixels;--pixels,actual+=4){
        if(expected){if(memcmp(actual,expected,3)!=0)return false;expected+=4;}
        else if(actual[0]||actual[1]||actual[2])return false;
    }
    return true;
}
struct DrawCopy {
    Output output;std::vector<unsigned char> pixels;DrawDib composed,projected;UINT64 dcVersion{};
    std::shared_ptr<GdiImage> originalPicture;
    GdiInput pendingOriginal;
    RECT bltRegion{};
    UINT64 bltSequence{},bltToken{},bltEpoch{};
    bool ReadDC(HDC source,const RECT& rect){
        POINT logical[2]{{rect.left,rect.top},{rect.right,rect.bottom}};
        if(GetMapMode(source)!=MM_TEXT||!DPtoLP(source,logical,2)||logical[1].x-logical[0].x!=static_cast<LONG>(output.width)||logical[1].y-logical[0].y!=static_cast<LONG>(output.height))return false;
        if(!composed.Open(source,output.width,output.height))return false;
        // Read the still-valid surface DC. Never acquire a desktop/window DC,
        // change the game's DC state, or discard a frame based on its color.
        if(!BitBlt(composed.dc,0,0,output.width,output.height,source,logical[0].x,logical[0].y,SRCCOPY))return false;
        return GdiFlush()!=FALSE;
    }
    bool MatchesOriginal(const GdiInput& input,const RECT& region){
        if(!input.image||!composed.pixels)return false;
        const auto& r=input.destination;
        if(r.left<region.left||r.top<region.top||r.right<=r.left||r.bottom<=r.top||
            INT64(r.right)>INT64(region.left)+output.width||INT64(r.bottom)>INT64(region.top)+output.height)return false;
        const UINT left=r.left-region.left,top=r.top-region.top,width=r.right-r.left,height=r.bottom-r.top;
        const UINT right=output.width-left-width,bottom=top+height;
        const size_t stride=SIZE_T(output.width)*4;
        const auto* base=static_cast<const BYTE*>(composed.pixels);
        if(top||bottom!=output.height||left||right){
            for(UINT y=0;y<top;++y)
                if(!MatchDrawRgb(base+SIZE_T(y)*stride,nullptr,output.width))return false;
            for(UINT y=bottom;y<output.height;++y)
                if(!MatchDrawRgb(base+SIZE_T(y)*stride,nullptr,output.width))return false;
            for(UINT y=top;(left||right)&&y<bottom;++y){
                const auto* row=base+SIZE_T(y)*stride;
                if(!MatchDrawRgb(row,nullptr,left)||!MatchDrawRgb(row+SIZE_T(left+width)*4,nullptr,right))return false;
            }
        }
        const auto& image=*input.image;
        const auto* expected=image.pixels.data();
        if(width!=image.width||height!=image.height){
            if(!projected.Open(composed.dc,width,height)||!SetStretchBltMode(projected.dc,input.stretchMode))return false;
            BITMAPINFO info{};
            info.bmiHeader={sizeof(BITMAPINFOHEADER),static_cast<LONG>(image.width),-static_cast<LONG>(image.height),1,32,BI_RGB};
            // Draw the source at the recorded size before comparing to the final DC.
            const int lines=StretchDIBits(projected.dc,0,0,width,height,0,0,image.width,image.height,
                expected,&info,DIB_RGB_COLORS,SRCCOPY);
            if(lines==0||lines==GDI_ERROR||!GdiFlush())return false;
            expected=static_cast<const BYTE*>(projected.pixels);
        }
        auto row=base+SIZE_T(top)*stride+SIZE_T(left)*4;
        for(UINT y=0;y<height;++y,row+=stride)
            if(!MatchDrawRgb(row,expected+SIZE_T(y)*width*4,width))return false;
        return true;
    }
};
std::map<HWND,std::shared_ptr<DrawCopy>>& copies=*new std::map<HWND,std::shared_ptr<DrawCopy>>;
struct DrawSurfaceBytes {
    std::vector<unsigned char> pixels;
    DDPIXELFORMAT format{};
    RECT changedRegion{};
};
struct DrawPicture {
    ComPtr<IDirectDrawSurface7> destination;
    ComPtr<IDirectDrawSurface7> source;
    std::shared_ptr<GdiImage> original;
    unsigned epoch{};
    DWORD surfaceVersion{};
    DWORD sourceVersion{};
    UINT64 surfaceWrite{},sourceWrite{};
    DrawSurfaceBytes intermediate;
    bool buffersOnly{};
};
struct DrawRaster {bool clipped{};std::shared_ptr<GdiImage> original;};
struct DrawGeometry {UINT64 epoch;DWORD clipped;};
constexpr GUID drawGeometryKey{0xa62b3a0b,0xe0c2,0x4564,{0x99,0x5f,0xbc,0x2e,0x62,0x5a,0x22,0x1e}};
constexpr GUID drawBltTokenKey{0xd127e394,0x40d7,0x46fb,{0x90,0x9a,0x81,0x98,0x4b,0xe2,0xe0,0x51}};
constexpr GUID drawWriteKey{0x4bb05a89,0xc922,0x4f62,{0x9e,0x83,0xa4,0x77,0xfa,0x7c,0xd1,0xa2}};
std::atomic<UINT64> drawGeometryEpoch{1};
auto& drawPictures=*new std::list<DrawPicture>;
std::atomic<unsigned> drawPictureEpoch{};
std::atomic<UINT64> drawBltEpoch{};
std::atomic<UINT64> nextDrawWrite{};
UINT64 drawContentVersion{};
UINT64 nextDrawBltToken{};
using Release=ULONG(STDMETHODCALLTYPE*)(void*);
using Blt=HRESULT(STDMETHODCALLTYPE*)(void*,RECT*,void*,RECT*,DWORD,DDBLTFX*);
using BltFast=HRESULT(STDMETHODCALLTYPE*)(void*,DWORD,DWORD,void*,RECT*,DWORD);
using Flip=HRESULT(STDMETHODCALLTYPE*)(void*,void*,DWORD);
using Unlock=HRESULT(STDMETHODCALLTYPE*)(void*,void*);
using ReleaseDC=HRESULT(STDMETHODCALLTYPE*)(void*,HDC);
using LockDraw=HRESULT(STDMETHODCALLTYPE*)(void*,RECT*,void*,DWORD,HANDLE);using GetDC=HRESULT(STDMETHODCALLTYPE*)(void*,HDC*);
// Each callback keeps the runtime entry it detoured. An overlay may replace
// the object's current vtable slot, which must never be used to find our next.
void* drawEntries[5][33]{};
template<class F,unsigned I> F DrawOriginal(unsigned slot){return reinterpret_cast<F>(CodeOriginal(drawEntries[I][slot]));}

ComPtr<IDirectDrawSurface7> Surface(void* object){ComPtr<IDirectDrawSurface7> surface;
    if(object)static_cast<IUnknown*>(object)->QueryInterface(IID_IDirectDrawSurface7,&surface);return surface;}
void TraceDrawTransfer(DWORD operation,void* destination,const RECT* to,void* source,const RECT* from,DWORD flags){
    if(!drawTransfers)return;
    const LONG64 enabledUntil=InterlockedCompareExchange64(&drawTransfers->enabledUntil,0,0);
    if(!enabledUntil)return;
    const auto tick=GetTickCount64();
    if(static_cast<UINT64>(enabledUntil)<=tick){InterlockedCompareExchange64(&drawTransfers->enabledUntil,0,enabledUntil);return;}
    auto input=Surface(source),output=Surface(destination);
    DDSURFACEDESC2 in{},out{};in.dwSize=sizeof(in);out.dwSize=sizeof(out);
    if(!output||FAILED(output->GetSurfaceDesc(&out)))return;
    if(input&&FAILED(input->GetSurfaceDesc(&in)))in={};
    LONG64 serial=drawTransfers->last+1;
    auto& row=drawTransfers->entries[(serial-1)%DrawTransferCapacity];
    InterlockedExchange64(&row.serial,0);
    row.tick=tick;row.source=reinterpret_cast<UINT64>(input.Get());row.destination=reinterpret_cast<UINT64>(output.Get());
    row.sourceWidth=in.dwWidth;row.sourceHeight=in.dwHeight;row.destinationWidth=out.dwWidth;row.destinationHeight=out.dwHeight;
    row.from=from?*from:RECT{0,0,static_cast<LONG>(in.dwWidth),static_cast<LONG>(in.dwHeight)};
    row.to=to?*to:RECT{0,0,static_cast<LONG>(out.dwWidth),static_cast<LONG>(out.dwHeight)};
    row.operation=operation;row.flags=flags;row.sourceCaps=in.ddsCaps.dwCaps;row.destinationCaps=out.ddsCaps.dwCaps;
    InterlockedExchange64(&row.serial,serial);InterlockedExchange64(&drawTransfers->last,serial);
}
bool Primary(IDirectDrawSurface7* surface){DDSCAPS2 caps{};
    return surface&&SUCCEEDED(surface->GetCaps(&caps))&&(caps.dwCaps&DDSCAPS_PRIMARYSURFACE);}
bool FullDrawRect(const RECT* rect,LONG width,LONG height){
    return !rect||(rect->left==0&&rect->top==0&&rect->right==width&&rect->bottom==height);
}
auto FindDrawPicture(IDirectDrawSurface7* destination){
    return std::find_if(drawPictures.begin(),drawPictures.end(),[destination](const DrawPicture& picture){
        return picture.destination.Get()==destination;
    });
}
bool ReadDrawGeometry(IDirectDrawSurface7* surface,DrawGeometry& geometry){
    DWORD bytes=sizeof(geometry);
    return SUCCEEDED(surface->GetPrivateData(drawGeometryKey,&geometry,&bytes))&&
        bytes==sizeof(geometry)&&geometry.epoch==drawGeometryEpoch.load(std::memory_order_relaxed);
}
void ForgetDrawGeometry(IDirectDrawSurface7* surface){surface->FreePrivateData(drawGeometryKey);}
void DiscardDrawPicture(IDirectDrawSurface7* destination){
    if(!destination)return;
    auto existing=FindDrawPicture(destination);
    if(existing!=drawPictures.end())drawPictures.erase(existing);
    DrawGeometry geometry{};
    if(ReadDrawGeometry(destination,geometry))ForgetDrawGeometry(destination);
}
void InvalidateDrawPixels(IDirectDrawSurface7* destination,bool verifyBlt=false,const RECT* changedRegion=nullptr){
    auto existing=FindDrawPicture(destination);
    if(existing!=drawPictures.end()){
        if(!verifyBlt||existing->intermediate.pixels.empty())existing->buffersOnly=true;
        existing->intermediate.changedRegion=changedRegion?*changedRegion:RECT{};
        existing->source.Reset();
    }
}
DWORD DrawBltOperation(DWORD flags){
    return flags&~(DDBLT_WAIT|DDBLT_DONOTWAIT|DDBLT_ASYNC);
}
HWND Target(IDirectDrawSurface7* primary){
    ComPtr<IDirectDrawClipper> clipper;HWND window{};
    if(SUCCEEDED(primary->GetClipper(&clipper))&&SUCCEEDED(clipper->GetHWnd(&window))&&window)
        {auto target=RequestedDirectDrawWindow(window);if(!target)DrawStage(12);return target;}
    // Exclusive-mode primary surfaces have no window clipper. The requested
    // top-level window is the only selected capture target in this process.
    auto target=RequestedWindow();if(!target)DrawStage(12);return target;
}
unsigned ChannelValue(DWORD pixel,DWORD mask){
    if(!mask)return 0;unsigned shift=0;while(!(mask&1)){mask>>=1;++shift;}
    return static_cast<unsigned>((static_cast<uint64_t>((pixel>>shift)&mask)*255+mask/2)/mask);
}
template<unsigned Maximum> constexpr auto DrawChannelTable(){
    std::array<unsigned char,Maximum+1> table{};
    for(unsigned i=0;i<=Maximum;++i)table[i]=static_cast<unsigned char>((i*255+Maximum/2)/Maximum);
    return table;
}
constexpr auto Draw5=DrawChannelTable<31>();
constexpr auto Draw6=DrawChannelTable<63>();
const bool DrawShuffleSupported=[](){
    int registers[4];__cpuid(registers,1);
    return (registers[2]&(1<<9))!=0;
}();
void CopyDraw24Row(unsigned char* dst,const unsigned char* src,UINT width,bool shuffle){
    UINT x=0;
    if(shuffle){
        const auto mask=_mm_setr_epi8(0,1,2,-1,3,4,5,-1,6,7,8,-1,9,10,11,-1);
        const auto alpha=_mm_set1_epi32(-16777216);
        for(;x+16<=width;x+=16){
            const auto* input=reinterpret_cast<const __m128i*>(src+x*3);
            auto* output=reinterpret_cast<__m128i*>(dst+x*4);
            const auto a=_mm_loadu_si128(input),b=_mm_loadu_si128(input+1),c=_mm_loadu_si128(input+2);
            _mm_storeu_si128(output,_mm_or_si128(alpha,_mm_shuffle_epi8(a,mask)));
            _mm_storeu_si128(output+1,_mm_or_si128(alpha,_mm_shuffle_epi8(_mm_alignr_epi8(b,a,12),mask)));
            _mm_storeu_si128(output+2,_mm_or_si128(alpha,_mm_shuffle_epi8(_mm_alignr_epi8(c,b,8),mask)));
            _mm_storeu_si128(output+3,_mm_or_si128(alpha,_mm_shuffle_epi8(_mm_srli_si128(c,4),mask)));
        }
    }
    for(;x<width;++x){
        dst[x*4]=src[x*3];dst[x*4+1]=src[x*3+1];dst[x*4+2]=src[x*3+2];dst[x*4+3]=255;
    }
}
template<int Multiplier,int Bias>
__m128i ExpandDrawChannel(__m128i value){
    return _mm_srli_epi16(_mm_add_epi16(_mm_mullo_epi16(value,_mm_set1_epi16(Multiplier)),_mm_set1_epi16(Bias)),6);
}
template<bool Rgb565>
void CopyDraw16Row(unsigned char* dst,const unsigned char* src,UINT width){
    UINT x=0;
    const auto mask5=_mm_set1_epi16(31), greenMask=_mm_set1_epi16(Rgb565?63:31);
    const auto alpha=_mm_set1_epi16(-256);
    // These integer coefficients match the rounded channel tables for every input value.
    for(;x+8<=width;x+=8){
        const auto pixels=_mm_loadu_si128(reinterpret_cast<const __m128i*>(src+x*2));
        const auto blue=ExpandDrawChannel<527,23>(_mm_and_si128(pixels,mask5));
        auto green=_mm_and_si128(_mm_srli_epi16(pixels,5),greenMask);
        if constexpr(Rgb565)green=ExpandDrawChannel<259,33>(green);
        else green=ExpandDrawChannel<527,23>(green);
        const auto red=ExpandDrawChannel<527,23>(_mm_and_si128(_mm_srli_epi16(pixels,Rgb565?11:10),mask5));
        const auto bg=_mm_or_si128(blue,_mm_slli_epi16(green,8)),ra=_mm_or_si128(red,alpha);
        _mm_storeu_si128(reinterpret_cast<__m128i*>(dst+x*4),_mm_unpacklo_epi16(bg,ra));
        _mm_storeu_si128(reinterpret_cast<__m128i*>(dst+x*4+16),_mm_unpackhi_epi16(bg,ra));
    }
    for(;x<width;++x){
        uint16_t pixel;
        memcpy(&pixel,src+x*2,sizeof(pixel));
        dst[x*4]=Draw5[pixel&31];
        dst[x*4+1]=Rgb565?Draw6[(pixel>>5)&63]:Draw5[(pixel>>5)&31];
        dst[x*4+2]=Draw5[(pixel>>(Rgb565?11:10))&31];
        dst[x*4+3]=255;
    }
}
bool PrimaryRegion(IDirectDrawSurface7* surface,HWND window,RECT& region,
    IDirectDrawSurface7* input=nullptr,const RECT* from=nullptr,const RECT* to=nullptr,
    RECT* surfaceBounds=nullptr,RECT* screenClient=nullptr){
    DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);RECT client{},bounds{};POINT origin{};MONITORINFO monitor{sizeof(monitor)};
    if(FAILED(surface->GetSurfaceDesc(&desc))||!PhysicalClientRect(window,&client)||!GetWindowRect(window,&bounds)||!GetMonitorInfoW(MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST),&monitor))return false;
    origin={client.left,client.top};
    OffsetRect(&client,-origin.x,-origin.y);
    region=DrawPrimaryRegion(desc.dwWidth,desc.dwHeight,client,origin,bounds,monitor.rcMonitor);
    DrawSet(CropLeft,region.left);DrawSet(CropTop,region.top);DrawSet(CropRight,region.right);DrawSet(CropBottom,region.bottom);DrawSet(ClientWidth,client.right);DrawSet(ClientHeight,client.bottom);DrawSet(OriginX,origin.x);DrawSet(OriginY,origin.y);
    OffsetRect(&client,origin.x,origin.y);
    if(surfaceBounds)*surfaceBounds={0,0,static_cast<LONG>(desc.dwWidth),static_cast<LONG>(desc.dwHeight)};
    if(screenClient)*screenClient=client;
    RECT content=DrawPrimaryContent(desc.dwWidth,desc.dwHeight,client,bounds,monitor.rcMonitor);
    // A successful unscaled copy of an entire back buffer can identify a
    // smaller raster on a larger primary. Partial blits and sprites cannot.
    if(input&&to&&DrawCoversMonitor(bounds,monitor.rcMonitor)&&
        to->left>=region.left&&to->top>=region.top&&to->right<=region.right&&to->bottom<=region.bottom){
        DDSCAPS2 caps{};DDSURFACEDESC2 src{};src.dwSize=sizeof(src);
        if(SUCCEEDED(input->GetCaps(&caps))&&(caps.dwCaps&DDSCAPS_BACKBUFFER)&&SUCCEEDED(input->GetSurfaceDesc(&src))&&
            FullDrawRect(from,src.dwWidth,src.dwHeight)&&static_cast<UINT>(to->right-to->left)==src.dwWidth&&
            static_cast<UINT>(to->bottom-to->top)==src.dwHeight){
            content=*to;
            OffsetRect(&content,client.left-region.left,client.top-region.top);
        }
    }
    PublishDrawRegion(window,client,content);
    return true;
}
struct DcFrame {std::shared_ptr<DrawCopy> copy;HWND window{};UINT64 version{},sequence{},source{};std::int64_t capturedAt{};RECT region{};};
bool AlignDrawFrame(RECT& rect,UINT& width,UINT& height){
    if(rect.right<=rect.left||rect.bottom<=rect.top)return false;
    width=static_cast<UINT>(rect.right-rect.left)&~1u;
    height=static_cast<UINT>(rect.bottom-rect.top)&~1u;
    if(width<16||height<16)return false;
    rect.right=rect.left+static_cast<LONG>(width);
    rect.bottom=rect.top+static_cast<LONG>(height);
    return true;
}
DcFrame ReadPrimaryDC(void* object,HDC dc){
    auto surface=Surface(object);if(!dc||!Primary(surface.Get())||GameFpsDrawActive(surface.Get()))return {};
    HWND window=Target(surface.Get());RECT rect{};if(!window||!PrimaryRegion(surface.Get(),window,rect))return {};
    DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);if(FAILED(surface->GetSurfaceDesc(&desc)))return {};
    DrawSet(Caps,desc.ddsCaps.dwCaps);DrawSet(PixelFlags,desc.ddpfPixelFormat.dwFlags);DrawSet(FourCC,desc.ddpfPixelFormat.dwFourCC);DrawSet(Bits,desc.ddpfPixelFormat.dwRGBBitCount);DrawSet(Width,desc.dwWidth);DrawSet(Height,desc.dwHeight);
    // The observed movie path is RGB32. Keep palette/16-bit/24-bit surfaces on
    // the existing format-aware readback rather than changing their colors.
    if(!(desc.ddpfPixelFormat.dwFlags&DDPF_RGB)||desc.ddpfPixelFormat.dwRGBBitCount!=32)return {};
    if(rect.left<0||rect.top<0||rect.right>static_cast<LONG>(desc.dwWidth)||rect.bottom>static_cast<LONG>(desc.dwHeight))return {};
    const RECT region=rect;
    UINT width{},height{};if(!AlignDrawFrame(rect,width,height))return {};
    auto& copy=copies[window];if(copy&&(copy->output.width!=width||copy->output.height!=height)){copy->output.Invalidate();return {};}
    if(!copy){auto item=std::make_shared<DrawCopy>();if(!item->output.Open(window,width,height)){copies.erase(window);return {};}
        item->output.data->reserved2|=0x200000000ull;copy=std::move(item);}
    ++copy->dcVersion;struct Scope {Scope(){readingDraw=true;}~Scope(){readingDraw=false;}} scope;
    const auto capturedAt=sdrframe::Now();
    if(!copy->ReadDC(dc,rect))return {};
    return {copy,window,copy->dcVersion,copy->output.data->sequence,reinterpret_cast<UINT64>(surface.Get()),capturedAt,region};
}
LONG64 ReadDrawPixels(IDirectDrawSurface7* surface,RECT rect,IDirectDrawSurface7* paletteSource,
    std::vector<unsigned char>& pixels,unsigned& bits,HRESULT& hr){
    DDSURFACEDESC2 locked{};locked.dwSize=sizeof(locked);
    struct ReadScope {bool previous{readingDraw};ReadScope(){readingDraw=true;}~ReadScope(){readingDraw=previous;}} scope;
    hr=surface->Lock(&rect,&locked,DDLOCK_READONLY|DDLOCK_NOSYSLOCK|DDLOCK_DONOTWAIT,nullptr);
    if(FAILED(hr))return 28;
    DirectDrawRectUnlock unlock{surface,rect};
    const auto& format=locked.ddpfPixelFormat;bits=format.dwRGBBitCount;
    bool indexed=(format.dwFlags&DDPF_PALETTEINDEXED8)!=0;
    if((!indexed&&!(format.dwFlags&DDPF_RGB))||!(bits==8||bits==16||bits==24||bits==32)||!locked.lpSurface||!locked.lPitch)return 29;
    PALETTEENTRY entries[256]{};ComPtr<IDirectDrawPalette> palette;
    if(indexed){
        if(FAILED(surface->GetPalette(&palette))&&paletteSource)paletteSource->GetPalette(&palette);
        if(!palette||FAILED(palette->GetEntries(0,0,256,entries)))return 30;}
    UINT width=rect.right-rect.left,height=rect.bottom-rect.top;
    const bool rgb565=!indexed&&bits==16&&format.dwRBitMask==0xf800&&format.dwGBitMask==0x07e0&&format.dwBBitMask==0x001f;
    const bool rgb555=!indexed&&bits==16&&format.dwRBitMask==0x7c00&&format.dwGBitMask==0x03e0&&format.dwBBitMask==0x001f;
    const bool standardBgr=!indexed&&format.dwRBitMask==0xff0000&&format.dwGBitMask==0xff00&&format.dwBBitMask==0xff;
    const bool standardRgb=!indexed&&format.dwRBitMask==0xff&&format.dwGBitMask==0xff00&&format.dwBBitMask==0xff0000;
    for(UINT y=0;y<height;++y){
        auto row=static_cast<const unsigned char*>(locked.lpSurface)+static_cast<ptrdiff_t>(y)*locked.lPitch;
        auto dst=pixels.data()+static_cast<size_t>(y)*width*4;
        if(bits==32&&standardBgr){
            sdrframe::CopyBgraRow<false,true>(dst,row,width);
            continue;
        }
        if(bits==32&&standardRgb){
            sdrframe::CopyBgraRow<true,true>(dst,row,width);
            continue;
        }
        if(bits==24&&standardBgr){
            CopyDraw24Row(dst,row,width,DrawShuffleSupported);
            continue;
        }
        if(rgb565||rgb555){
            if(rgb565)CopyDraw16Row<true>(dst,row,width);
            else CopyDraw16Row<false>(dst,row,width);
            continue;
        }
        for(UINT x=0;x<width;++x){unsigned char r,g,b;
            if(indexed){const auto& entry=entries[row[x]];r=entry.peRed;g=entry.peGreen;b=entry.peBlue;}
            else{DWORD pixel=0;memcpy(&pixel,row+static_cast<size_t>(x)*(bits/8),bits/8);
                r=static_cast<unsigned char>(ChannelValue(pixel,format.dwRBitMask));
                g=static_cast<unsigned char>(ChannelValue(pixel,format.dwGBitMask));
                b=static_cast<unsigned char>(ChannelValue(pixel,format.dwBBitMask));}
            dst[x*4]=b;dst[x*4+1]=g;dst[x*4+2]=r;dst[x*4+3]=255;
        }
    }
    hr=unlock.Release();
    return FAILED(hr)?31:0;
}
bool SameIntermediatePixels(const unsigned char* saved,const unsigned char* current,size_t bytes,bool ignoreHighByte){
    if(!ignoreHighByte)return memcmp(saved,current,bytes)==0;
    const auto mask=_mm_set1_epi32(0x00ffffff), zero=_mm_setzero_si128();
    // The selected 1920-pixel XRGB row is always a multiple of 16 bytes.
    for(size_t offset=0;offset<bytes;offset+=16){
        const auto before=_mm_loadu_si128(reinterpret_cast<const __m128i*>(saved+offset));
        const auto after=_mm_loadu_si128(reinterpret_cast<const __m128i*>(current+offset));
        const auto changed=_mm_and_si128(_mm_xor_si128(before,after),mask);
        if(_mm_movemask_epi8(_mm_cmpeq_epi8(changed,zero))!=0xffff)return false;
    }
    return true;
}
bool ReadIntermediateBytes(IDirectDrawSurface7* surface,DrawSurfaceBytes& snapshot,bool compare){
    constexpr UINT width=1920,height=1080;
    RECT rect{0,0,width,height};
    DDSURFACEDESC2 locked{};locked.dwSize=sizeof(locked);
    struct ReadScope {bool previous{readingDraw};ReadScope(){readingDraw=true;}~ReadScope(){readingDraw=previous;}} scope;
    if(FAILED(surface->Lock(&rect,&locked,DDLOCK_READONLY|DDLOCK_NOSYSLOCK|DDLOCK_DONOTWAIT,nullptr)))return false;
    DirectDrawRectUnlock unlock{surface,rect};
    const auto& format=locked.ddpfPixelFormat;
    const auto bits=format.dwRGBBitCount;
    const auto rgb=format.dwRBitMask|format.dwGBitMask|format.dwBBitMask;
    constexpr DWORD indexed=DDPF_PALETTEINDEXED1|DDPF_PALETTEINDEXED2|DDPF_PALETTEINDEXED4|
        DDPF_PALETTEINDEXED8|DDPF_PALETTEINDEXEDTO8;
    const bool packedRgb=(format.dwFlags&DDPF_RGB)&&!(format.dwFlags&(DDPF_FOURCC|indexed))&&
        (bits==16||bits==24||bits==32)&&format.dwRBitMask&&format.dwGBitMask&&format.dwBBitMask;
    if(!packedRgb||(bits<32&&(rgb>>bits)))return false;
    const UINT rowBytes=width*(bits/8);
    const bool ignoreHighByte=bits==32&&rgb==0x00ffffff&&!(format.dwFlags&(DDPF_ALPHAPIXELS|DDPF_ALPHA));
    if(!locked.lpSurface||locked.dwWidth<width||locked.dwHeight<height||
        std::abs(static_cast<int64_t>(locked.lPitch))<rowBytes)return false;
    if(compare){
        const auto& saved=snapshot.format;
        if(snapshot.pixels.size()!=static_cast<size_t>(rowBytes)*height||format.dwFlags!=saved.dwFlags||
            bits!=saved.dwRGBBitCount||format.dwRBitMask!=saved.dwRBitMask||format.dwGBitMask!=saved.dwGBitMask||
            format.dwBBitMask!=saved.dwBBitMask||format.dwRGBAlphaBitMask!=saved.dwRGBAlphaBitMask)return false;
    }else{
        snapshot.format=format;
        snapshot.changedRegion={};
        snapshot.pixels.resize(static_cast<size_t>(rowBytes)*height);
    }
    auto* row=static_cast<const unsigned char*>(locked.lpSurface);
    RECT changed{};
    if(compare&&IntersectRect(&changed,&rect,&snapshot.changedRegion)){
        const LONG x=changed.left+(changed.right-changed.left)/2;
        const LONG y=changed.top+(changed.bottom-changed.top)/2;
        const size_t offset=static_cast<size_t>(x)*(bits/8);
        const auto* saved=snapshot.pixels.data()+static_cast<size_t>(y)*rowBytes+offset;
        const auto* current=row+static_cast<ptrdiff_t>(y)*locked.lPitch+offset;
        if(memcmp(saved,current,ignoreHighByte?3:bits/8)!=0)return false;
    }
    if(locked.lPitch==static_cast<LONG>(rowBytes)){
        if(compare&&!SameIntermediatePixels(snapshot.pixels.data(),row,snapshot.pixels.size(),ignoreHighByte))return false;
        if(!compare)memcpy(snapshot.pixels.data(),row,snapshot.pixels.size());
    }else{
        for(UINT y=0;y<height;++y){
            auto* saved=snapshot.pixels.data()+static_cast<size_t>(y)*rowBytes;
            auto* current=row+static_cast<ptrdiff_t>(y)*locked.lPitch;
            if(compare&&!SameIntermediatePixels(saved,current,rowBytes,ignoreHighByte))return false;
            if(!compare)memcpy(saved,current,rowBytes);
        }
    }
    return SUCCEEDED(unlock.Release());
}
struct FlipCapture {HWND window{};UINT width{},height{},bits{};UINT64 source{};std::int64_t capturedAt{};};
auto& flipPixels=*new std::vector<unsigned char>;
DrawCopy* OpenDrawOutput(HWND window,UINT width,UINT height){
    auto& copy=copies[window];
    if(copy&&(copy->output.width!=width||copy->output.height!=height)){
        copy->output.Invalidate();DrawStage(26);return nullptr;
    }
    if(!copy){
        auto item=std::make_shared<DrawCopy>();
        if(!item->output.Open(window,width,height)){copies.erase(window);DrawStage(27);return nullptr;}
        item->output.data->reserved2|=0x200000000ull; // DirectDraw producer identity, before first magic commit.
        copy=std::move(item);
    }
    return copy.get();
}
void PublishDrawOriginal(DrawCopy& copy,const GdiInput& original,UINT operation){
    copy.pendingOriginal=original;
    if(original.image&&PublishGdiSource(original,copy.output,operation))copy.pendingOriginal={};
}
bool PublishDrawCapture(DrawCopy& copy,const void* pixels,UINT width,UINT bits,
    UINT64 source,std::int64_t capturedAt,const GdiInput& original={},UINT operation=8){
    copy.pendingOriginal={};
    auto& output=copy.output;
    publication.source=source;publication.format=bits;
    uint64_t before=output.data?output.data->sequence:0;
    output.Publish(pixels,static_cast<int>(width)*4,false,32,original.image!=nullptr,capturedAt);
    if(output.data&&output.data->sequence!=before){
        DrawCount(Published);DrawStage(40);
        if(original.image)PublishDrawOriginal(copy,original,operation);
        return true;
    }
    DrawStage(41);
    return false;
}
uint32_t EncodeDrawStretch(UINT width,UINT height){
    return width&&height&&width<=16384&&height<=16384?(width<<1)|(height<<16):0;
}
void Capture(IDirectDrawSurface7* surface,HWND window,const RECT* crop=nullptr,IDirectDrawSurface7* paletteSource=nullptr,
    IDirectDrawSurface7* picture=nullptr,const RECT* pictureCrop=nullptr,bool completeDraw=false,bool fullRasterStretch=false,
    const DrawRaster* intermediate=nullptr,FlipCapture* pendingFlip=nullptr){
    DrawCount(Captures);DrawStage(20);
    if(readingDraw||!surface||!window){DrawStage(21);return;}if(IsIconic(window)){DrawStage(22);return;}
    DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);HRESULT description=surface->GetSurfaceDesc(&desc);if(FAILED(description)){DrawStage(23,description);return;}
    DrawSet(Caps,desc.ddsCaps.dwCaps);DrawSet(PixelFlags,desc.ddpfPixelFormat.dwFlags);DrawSet(FourCC,desc.ddpfPixelFormat.dwFourCC);DrawSet(Bits,desc.ddpfPixelFormat.dwRGBBitCount);DrawSet(Width,desc.dwWidth);DrawSet(Height,desc.dwHeight);
    RECT rect=crop?*crop:RECT{0,0,static_cast<LONG>(desc.dwWidth),static_cast<LONG>(desc.dwHeight)};
    DrawSet(CropLeft,rect.left);DrawSet(CropTop,rect.top);DrawSet(CropRight,rect.right);DrawSet(CropBottom,rect.bottom);
    if(rect.left<0||rect.top<0||rect.right>static_cast<LONG>(desc.dwWidth)||rect.bottom>static_cast<LONG>(desc.dwHeight)){DrawStage(24);return;}
    UINT width{},height{};
    if(!AlignDrawFrame(rect,width,height)){DrawStage(25);return;}
    auto* copy=pendingFlip?nullptr:OpenDrawOutput(window,width,height);
    if(!pendingFlip&&!copy)return;
    if(copy)copy->pendingOriginal={};
    auto& pixels=pendingFlip?flipPixels:copy->pixels;
    pixels.resize(static_cast<size_t>(width)*height*4);
    HRESULT hr{};unsigned bits{};const auto capturedAt=sdrframe::Now();
    if(auto stage=ReadDrawPixels(surface,rect,paletteSource,pixels,bits,hr)){DrawStage(stage,stage==28||stage==31?hr:S_OK);return;}
    const auto source=reinterpret_cast<UINT64>(surface);
    if(pendingFlip){
        *pendingFlip={window,width,height,bits,source,capturedAt};
        return;
    }
    GdiInput original;
    RECT originalRect=pictureCrop?*pictureCrop:RECT{0,0,1280,960};
    UINT originalWidth{},originalHeight{};
    if(intermediate&&!intermediate->clipped){
        originalWidth=1280;originalHeight=960;
        if(intermediate->original)original={window,0,intermediate->original,capturedAt};
    }else if(picture&&AlignDrawFrame(originalRect,originalWidth,originalHeight)&&UINT64(originalWidth)*originalHeight*4<=64ull*1024*1024){
        if(!copy->originalPicture)copy->originalPicture=std::make_shared<GdiImage>();
        auto& image=*copy->originalPicture;
        image.width=originalWidth;image.height=originalHeight;image.source=reinterpret_cast<UINT64>(picture);image.capturedAt=capturedAt;
        image.pixels.resize(static_cast<size_t>(image.width)*image.height*4);
        unsigned pictureBits{};
        if(!ReadDrawPixels(picture,originalRect,paletteSource,image.pixels,pictureBits,hr))original={window,0,copy->originalPicture};
    }
    if(completeDraw){
        copy->output.drawStretch=fullRasterStretch&&(original.image||intermediate)
            ?EncodeDrawStretch(originalWidth,originalHeight):0;
    }
    PublishDrawCapture(*copy,pixels.data(),width,bits,source,capturedAt,original);
}
uint32_t CommittedDrawStretch(const DrawCopy& copy,IDirectDrawSurface7* surface,const RECT& region);
void CapturePrimary(void* object){auto surface=Surface(object);if(!surface){drawBltEpoch.fetch_add(1,std::memory_order_relaxed);DrawStage(11);return;}if(!Primary(surface.Get()))return;
    drawBltEpoch.fetch_add(1,std::memory_order_relaxed);
    if(GameFpsDrawActive(surface.Get()))return;
    HWND window=Target(surface.Get());if(!window)return;
    RECT region{};if(!PrimaryRegion(surface.Get(),window,region))return;
    const auto previous=copies.find(window);
    if(previous!=copies.end()&&previous->second)
        previous->second->output.drawStretch=CommittedDrawStretch(*previous->second,surface.Get(),region);
    Capture(surface.Get(),window,&region);
}
void TraceBlt(IDirectDrawSurface7* input,const RECT* source,const RECT* destination,const RECT& client,bool usesSource,DWORD flags){
    if(!drawDiagnostic)return;
    DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);
    if(input&&FAILED(input->GetSurfaceDesc(&desc)))desc.dwWidth=desc.dwHeight=0;
    const RECT from=source?*source:RECT{0,0,static_cast<LONG>(desc.dwWidth),static_cast<LONG>(desc.dwHeight)};
    const RECT to=destination?*destination:client;
    DrawCount(BltTraceSequence);
    DrawSet(BltTraceVersion,1);
    DrawSet(BltSourceWidth,desc.dwWidth);DrawSet(BltSourceHeight,desc.dwHeight);
    DrawSet(BltSourceLeft,from.left);DrawSet(BltSourceTop,from.top);DrawSet(BltSourceRight,from.right);DrawSet(BltSourceBottom,from.bottom);
    DrawSet(BltDestinationLeft,to.left);DrawSet(BltDestinationTop,to.top);DrawSet(BltDestinationRight,to.right);DrawSet(BltDestinationBottom,to.bottom);
    DrawSet(BltClientLeft,client.left);DrawSet(BltClientTop,client.top);DrawSet(BltClientRight,client.right);DrawSet(BltClientBottom,client.bottom);
    DrawSet(BltUsesSource,usesSource);DrawSet(BltFlags,flags);DrawSet(BltTick,GetTickCount64());DrawSet(BltPublication,drawDiagnostic[Published]);
    DrawCount(BltTraceSequence);
}
bool OpaqueDrawCopy(DWORD flags,const DDBLTFX* effects,bool fast){
    if(fast)return (flags&~(DDBLTFAST_WAIT|DDBLTFAST_DONOTWAIT))==0;
    const DWORD operation=DrawBltOperation(flags);
    return operation==0||(operation==DDBLT_ROP&&effects&&effects->dwROP==SRCCOPY);
}
bool SourceDrawRect(IDirectDrawSurface7* input,const RECT* sourceRect,RECT& rect){
    if(sourceRect){rect=*sourceRect;return true;}
    DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);
    if(FAILED(input->GetSurfaceDesc(&desc)))return false;
    rect={0,0,static_cast<LONG>(desc.dwWidth),static_cast<LONG>(desc.dwHeight)};
    return true;
}
bool DrawClipCoversTarget(IDirectDrawSurface7* surface,RECT bounds,HWND primaryWindow){
    ComPtr<IDirectDrawClipper> clipper;
    if(FAILED(surface->GetClipper(&clipper))||!clipper)return true;
    HWND clipWindow{};
    if(primaryWindow&&SUCCEEDED(clipper->GetHWnd(&clipWindow))&&clipWindow)
        return clipWindow==primaryWindow;

    DWORD bytes{};
    if(FAILED(clipper->GetClipList(&bounds,nullptr,&bytes))||bytes<sizeof(RGNDATAHEADER)||bytes>1024*1024)return false;
    std::vector<DWORD> buffer((bytes+sizeof(DWORD)-1)/sizeof(DWORD));
    auto* data=reinterpret_cast<RGNDATA*>(buffer.data());
    if(FAILED(clipper->GetClipList(&bounds,data,&bytes))||bytes<sizeof(RGNDATAHEADER)||bytes>buffer.size()*sizeof(DWORD)||
        data->rdh.dwSize!=sizeof(RGNDATAHEADER)||data->rdh.iType!=RDH_RECTANGLES||
        data->rdh.nCount>(bytes-sizeof(RGNDATAHEADER))/sizeof(RECT))return false;
    // RGNDATA contains non-overlapping rectangles; compare their clipped coverage.
    const auto* rectangles=reinterpret_cast<const RECT*>(data->Buffer);
    UINT64 covered=0;
    for(DWORD i=0;i<data->rdh.nCount;i++){
        RECT part{};
        if(IntersectRect(&part,&bounds,&rectangles[i]))
            covered+=UINT64(part.right-part.left)*(part.bottom-part.top);
    }
    return covered==UINT64(bounds.right-bounds.left)*(bounds.bottom-bounds.top);
}
bool DescribeDrawStretch(IDirectDrawSurface7* output,const RECT* to,IDirectDrawSurface7* input,const RECT* from,
    DWORD flags,const DDBLTFX* effects,DDSURFACEDESC2& in,DDSURFACEDESC2& out){
    // This two-stage mode first stretches a full raster into an offscreen surface.
    if(!input||!OpaqueDrawCopy(flags,effects,false)||
        !FullDrawRect(from,1280,960)||!FullDrawRect(to,1920,1080))return false;
    in.dwSize=sizeof(in);out.dwSize=sizeof(out);
    return SUCCEEDED(input->GetSurfaceDesc(&in))&&SUCCEEDED(output->GetSurfaceDesc(&out))&&
        in.dwWidth==1280&&in.dwHeight==960&&out.dwWidth==1920&&out.dwHeight==1080&&
        (in.ddsCaps.dwCaps&DDSCAPS_OFFSCREENPLAIN)&&(out.ddsCaps.dwCaps&DDSCAPS_OFFSCREENPLAIN);
}
void SaveDrawGeometry(IDirectDrawSurface7* output,bool clipped){
    DrawGeometry geometry{drawGeometryEpoch.load(std::memory_order_relaxed),clipped?1u:0u};
    output->SetPrivateData(drawGeometryKey,&geometry,sizeof(geometry),0);
}
bool ReplacesDrawRaster(IDirectDrawSurface7* output,const RECT* to,bool hasSource,DWORD flags,const DDBLTFX* effects,bool fast){
    return FullDrawRect(to,1920,1080)&&
        ((hasSource&&OpaqueDrawCopy(flags,effects,fast))||(!fast&&DrawBltOperation(flags)==DDBLT_COLORFILL))&&
        DrawClipCoversTarget(output,RECT{0,0,1920,1080},nullptr);
}
UINT64 ReadDrawWrite(IDirectDrawSurface7* surface){
    UINT64 write{};DWORD size=sizeof(write);
    return SUCCEEDED(surface->GetPrivateData(drawWriteKey,&write,&size))&&size==sizeof(write)?write:0;
}
void MarkContendedDrawWrite(IDirectDrawSurface7* surface){
    if(!surface||Primary(surface))drawBltEpoch.fetch_add(1,std::memory_order_relaxed);
    UINT64 write=nextDrawWrite.fetch_add(1,std::memory_order_relaxed)+1;
    if(!surface||FAILED(surface->SetPrivateData(drawWriteKey,&write,sizeof(write),0)))
        drawPictureEpoch.fetch_add(1,std::memory_order_relaxed);
}
void TrackContendedBlt(void* destination,const RECT* to,void* source,const RECT* from,DWORD flags,
    const DDBLTFX* effects,bool fast){
    auto output=Surface(destination);
    MarkContendedDrawWrite(output.Get());
    if(!output)return;
    DDSURFACEDESC2 in{},out{};
    if(!fast&&DescribeDrawStretch(output.Get(),to,Surface(source).Get(),from,flags,effects,in,out)){
        SaveDrawGeometry(output.Get(),!DrawClipCoversTarget(output.Get(),RECT{0,0,1920,1080},nullptr));
        return;
    }
    DrawGeometry previous{};
    if(ReadDrawGeometry(output.Get(),previous)&&ReplacesDrawRaster(output.Get(),to,source!=nullptr,flags,effects,fast))
        ForgetDrawGeometry(output.Get());
}
bool HasVersionedDrawMemory(const DDSURFACEDESC2& desc){
    const auto caps=desc.ddsCaps.dwCaps;
    return (caps&DDSCAPS_VIDEOMEMORY)&&!(caps&DDSCAPS_SYSTEMMEMORY)&&!(desc.dwFlags&DDSD_LPSURFACE);
}
bool DetectDrawPicture(IDirectDrawSurface7* output,const RECT* to,void* source,const RECT* from,DWORD flags,const DDBLTFX* effects){
    if(!source||!OpaqueDrawCopy(flags,effects,false)||!FullDrawRect(from,1280,960)||!FullDrawRect(to,1920,1080)||
        !RequestedWindow())return false;
    auto input=Surface(source);
    DDSURFACEDESC2 in{},out{};
    if(!DescribeDrawStretch(output,to,input.Get(),from,flags,effects,in,out))return false;
    const auto epoch=drawPictureEpoch.load(std::memory_order_relaxed);
    const auto surfaceWrite=ReadDrawWrite(output),sourceWrite=ReadDrawWrite(input.Get());
    const RECT sourceBounds{0,0,1280,960},targetBounds{0,0,1920,1080};
    const bool clipped=!DrawClipCoversTarget(output,targetBounds,nullptr);
    SaveDrawGeometry(output,clipped);
    auto existing=FindDrawPicture(output);
    std::shared_ptr<GdiImage> image=existing==drawPictures.end()?nullptr:existing->original;
    DWORD surfaceVersion{};
    if(clipped||FAILED(output->GetUniquenessValue(&surfaceVersion))){
        InvalidateDrawPixels(output);
        return true;
    }
    // System-memory surfaces can wrap application bytes that bypass DirectDraw's change counter.
    const auto& format=in.ddpfPixelFormat;
    DWORD sourceVersion{};
    const bool reusable=HasVersionedDrawMemory(in)&&(format.dwFlags&DDPF_RGB)&&!(format.dwFlags&DDPF_PALETTEINDEXED8)&&format.dwRGBBitCount==32&&
        format.dwRBitMask==0xff0000&&format.dwGBitMask==0xff00&&format.dwBBitMask==0xff&&
        SUCCEEDED(input->GetUniquenessValue(&sourceVersion));
    const bool reuseSource=reusable&&image&&!existing->buffersOnly&&existing->epoch==epoch&&existing->source.Get()==input.Get()&&
        existing->sourceVersion==sourceVersion&&existing->sourceWrite==sourceWrite;
    DrawSurfaceBytes intermediate;
    if(existing!=drawPictures.end()){
        intermediate=std::move(existing->intermediate);
        drawPictures.erase(existing);
    }
    constexpr size_t maxCachedSurfaces=4;
    if(drawPictures.size()>=maxCachedSurfaces){
        if(!image){
            image=std::move(drawPictures.back().original);
            intermediate=std::move(drawPictures.back().intermediate);
        }
        drawPictures.pop_back();
    }
    // Unknown backing memory can change silently between the stretch and the final Blt.
    if(HasVersionedDrawMemory(out))intermediate.pixels.clear();
    else if(!ReadIntermediateBytes(output,intermediate,false))return true;
    if(!reuseSource){
        // A publication retry may still hold this image for an earlier frame.
        if(image.use_count()!=1)image=std::make_shared<GdiImage>();
        image->width=in.dwWidth;image->height=in.dwHeight;image->source=reinterpret_cast<UINT64>(input.Get());
        image->pixels.resize(static_cast<size_t>(image->width)*image->height*4);
        unsigned bits{};HRESULT hr{};
        if(ReadDrawPixels(input.Get(),sourceBounds,output,image->pixels,bits,hr))return true;
        image->contentVersion=++drawContentVersion;
    }
    if(surfaceWrite!=ReadDrawWrite(output)||sourceWrite!=ReadDrawWrite(input.Get())||
        epoch!=drawPictureEpoch.load(std::memory_order_relaxed))return true;
    drawPictures.push_front({ComPtr<IDirectDrawSurface7>(output),reusable?std::move(input):ComPtr<IDirectDrawSurface7>{},
        std::move(image),epoch,surfaceVersion,sourceVersion,surfaceWrite,sourceWrite,std::move(intermediate)});
    return true;
}
UINT64 ReadDrawBltToken(IDirectDrawSurface7* surface){
    UINT64 token{};
    DWORD bytes=sizeof(token);
    return SUCCEEDED(surface->GetPrivateData(drawBltTokenKey,&token,&bytes))&&bytes==sizeof(token)?token:0;
}
uint32_t CommittedDrawStretch(const DrawCopy& copy,IDirectDrawSurface7* surface,const RECT& region){
    const auto* header=copy.output.data;
    if(!surface||!header||header->magic!=0x31435253||header->reserved||
        !copy.bltToken||!EqualRect(&region,&copy.bltRegion)||ReadDrawBltToken(surface)!=copy.bltToken)return 0;
    return static_cast<uint32_t>(header->reserved2&0x7ffffffeull);
}
bool CanSkipOutsideDrawBlt(const DrawCopy& copy,IDirectDrawSurface7* surface,const RECT& region,const RECT& destination,UINT64 epoch){
    const auto* header=copy.output.data;
    RECT intersection{};
    return header&&header->magic==0x31435253&&header->reserved==0&&header->sequence==copy.bltSequence&&
        copy.bltEpoch==epoch&&copy.bltToken&&EqualRect(&region,&copy.bltRegion)&&!IntersectRect(&intersection,&region,&destination)&&
        ReadDrawBltToken(surface)==copy.bltToken;
}
void TrackPublishedDrawBlt(DrawCopy& copy,IDirectDrawSurface7* surface,const RECT& region,UINT64 epoch){
    copy.bltToken=ReadDrawBltToken(surface);
    if(!copy.bltToken){
        UINT64 token=++nextDrawBltToken;
        if(SUCCEEDED(surface->SetPrivateData(drawBltTokenKey,&token,sizeof(token),0)))copy.bltToken=token;
    }
    copy.bltRegion=region;
    copy.bltSequence=copy.output.data->sequence;
    copy.bltEpoch=epoch;
}
void CaptureBlt(void* destination,const RECT* destinationRect,void* source,RECT* sourceRect,DWORD flags,const DDBLTFX* effects=nullptr,bool fast=false){
    auto primary=Surface(destination);if(!primary){drawBltEpoch.fetch_add(1,std::memory_order_relaxed);DrawStage(11);return;}
    if(!Primary(primary.Get())){
        if(!fast&&DetectDrawPicture(primary.Get(),destinationRect,source,sourceRect,flags,effects))return;
        if(ReplacesDrawRaster(primary.Get(),destinationRect,source!=nullptr,flags,effects,fast))DiscardDrawPicture(primary.Get());
        else InvalidateDrawPixels(primary.Get(),true,destinationRect);
        return;
    }
    HWND window=Target(primary.Get());if(!window){drawBltEpoch.fetch_add(1,std::memory_order_relaxed);return;}
    auto input=Surface(source);
    RECT region{},surfaceBounds{},client{};
    if(!PrimaryRegion(primary.Get(),window,region,input.Get(),sourceRect,destinationRect,&surfaceBounds,&client)){
        drawBltEpoch.fetch_add(1,std::memory_order_relaxed);
        return;
    }
    const auto previous=copies.find(window);
    const auto* header=previous!=copies.end()&&previous->second?previous->second->output.data:nullptr;
    const UINT64 previousSequence=header?header->sequence:0;
    const auto bltEpoch=drawBltEpoch.load(std::memory_order_relaxed);
    if(destinationRect&&header&&CanSkipOutsideDrawBlt(*previous->second,primary.Get(),region,*destinationRect,bltEpoch)){
        auto& copy=*previous->second;
        if(copy.pendingOriginal.image&&PublishGdiSource(copy.pendingOriginal,copy.output,8))copy.pendingOriginal={};
        return;
    }
    // A successful draw can still fail to read or publish. Only a new publication restores freshness.
    if(header){
        auto& copy=*previous->second;
        copy.output.drawStretch=CommittedDrawStretch(copy,primary.Get(),region);
        copy.bltSequence=0;copy.pendingOriginal={};
    }
    const bool complete=EqualRect(destinationRect?destinationRect:&surfaceBounds,&region);
    RECT inputRect{};
    const bool plain=input&&complete&&OpaqueDrawCopy(flags,effects,fast)&&DrawClipCoversTarget(primary.Get(),region,window)&&
        SourceDrawRect(input.Get(),sourceRect,inputRect);
    const bool fullFill=complete&&!fast&&DrawBltOperation(flags)==DDBLT_COLORFILL&&DrawClipCoversTarget(primary.Get(),region,window);
    DrawRaster raster;
    const DrawRaster* intermediate=nullptr;
    if(plain&&FullDrawRect(&inputRect,1920,1080)){
        DrawGeometry geometry{};
        if(ReadDrawGeometry(input.Get(),geometry)){
            raster.clipped=geometry.clipped!=0;
            intermediate=&raster;
        }
        const auto epoch=drawPictureEpoch.load(std::memory_order_relaxed);
        auto found=FindDrawPicture(input.Get());
        if(found!=drawPictures.end()&&!found->buffersOnly){
            // DuplicateSurface may expose the same memory through a different COM object,
            // including duplicates created before capture was attached.
            DWORD surfaceVersion{};
            const bool current=found->epoch==epoch&&found->surfaceWrite==ReadDrawWrite(input.Get());
            const bool unchanged=current&&(!found->intermediate.pixels.empty()
                ?ReadIntermediateBytes(input.Get(),found->intermediate,true)
                :SUCCEEDED(input->GetUniquenessValue(&surfaceVersion))&&surfaceVersion==found->surfaceVersion);
            if(!unchanged){
                // Keep a verified snapshot available for a later partial write that restores its pixels.
                found->source.Reset();
                if(!current||found->intermediate.pixels.empty())found->buffersOnly=true;
            }
            else{
                raster.original=found->original;
                drawPictures.splice(drawPictures.begin(),drawPictures,found);
                intermediate=&raster;
            }
        }
    }
    const bool retainStretch=intermediate&&intermediate->clipped;
    const LONG64 published=drawDiagnostic?drawDiagnostic[Published]:0;
    // Keep the main channel at the composed target size across full and partial copies.
    const bool useSource=plain&&inputRect.right-inputRect.left==region.right-region.left&&
        inputRect.bottom-inputRect.top==region.bottom-region.top;
    if(useSource)Capture(input.Get(),window,&inputRect,primary.Get(),nullptr,nullptr,!retainStretch,intermediate!=nullptr,intermediate);
    else if(!GameFpsDrawActive(primary.Get())){
        const bool fullRaster=region.right-region.left==client.right-client.left&&region.bottom-region.top==client.bottom-client.top;
        if(intermediate&&!retainStretch)Capture(primary.Get(),window,&region,nullptr,nullptr,nullptr,true,fullRaster,intermediate);
        else if(plain&&!retainStretch)Capture(primary.Get(),window,&region,nullptr,input.Get(),&inputRect,true,fullRaster);
        else Capture(primary.Get(),window,&region,nullptr,nullptr,nullptr,fullFill);
    }
    const auto current=copies.find(window);
    if(current!=copies.end()&&current->second&&current->second->output.data&&current->second->output.data->sequence!=previousSequence)
        TrackPublishedDrawBlt(*current->second,primary.Get(),region,bltEpoch);
    if(drawDiagnostic&&drawDiagnostic[Published]!=published)TraceBlt(input.Get(),sourceRect,destinationRect,region,useSource,flags);
}
void RestorePrimaryFps(void* object){std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);if(lock.owns_lock()){auto surface=Surface(object);if(Primary(surface.Get()))RestoreGameFpsDrawFront(surface.Get());}}
void InvalidateDrawWrite(void* object){
    std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);
    auto surface=Surface(object);
    if(!lock.owns_lock()){
        MarkContendedDrawWrite(surface.Get());
        return;
    }
    if(!surface||Primary(surface.Get()))drawBltEpoch.fetch_add(1,std::memory_order_relaxed);
    if(!drawPictures.empty())InvalidateDrawPixels(surface.Get());
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnLock(void* d,RECT* rect,void* desc,DWORD flags,HANDLE event){
    DrawOperation operation;
    bool observe=operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy();
    if(observe){DrawCall(Other);try{RestorePrimaryFps(d);}catch(...){}}
    auto next=DrawOriginal<LockDraw,I>(25);
    HRESULT result=next?next(d,rect,desc,flags,event):E_FAIL;
    if(observe&&SUCCEEDED(result)&&!(flags&DDLOCK_READONLY))try{InvalidateDrawWrite(d);}catch(...){}
    return result;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnGetDC(void* d,HDC* dc){DrawOperation operation; if(operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy())DrawCall(Other);if(!readingDraw&&!releasingDraw&&!GdiSourceBusy()&&operation.outer)try{RestorePrimaryFps(d);}catch(...){}auto next=DrawOriginal<GetDC,I>(17);HRESULT result=next?next(d,dc):E_FAIL;
    if(SUCCEEDED(result)&&dc&&*dc&&operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy())try{InvalidateDrawWrite(d);std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);if(lock.owns_lock()){auto surface=Surface(d);if(Primary(surface.Get())){HWND window=Target(surface.Get());RECT rect{};if(window&&PrimaryRegion(surface.Get(),window,rect))BeginGdiSource(*dc,window,rect);}}}catch(...){}
    return result;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnBlt(void* d,RECT* dr,void* s,RECT* sr,DWORD flags,DDBLTFX* fx){
    DrawOperation operation; if(operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy())DrawCall(Blts);if(!readingDraw&&!releasingDraw&&!GdiSourceBusy()&&operation.outer)try{RestorePrimaryFps(d);}catch(...){}auto next=DrawOriginal<Blt,I>(5);
    HRESULT hr=next?next(d,dr,s,sr,flags,fx):E_FAIL;
    std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);
    if(SUCCEEDED(hr)&&!readingDraw&&!releasingDraw&&!GdiSourceBusy()&&operation.outer)try{
        if(lock.owns_lock()){TraceDrawTransfer(1,d,dr,s,sr,flags);PublicationScope trace(7,1,flags,d);CaptureBlt(d,dr,s,sr,flags,fx);}
        else TrackContendedBlt(d,dr,s,sr,flags,fx,false);
    }catch(...){}return hr;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnBltFast(void* d,DWORD x,DWORD y,void* s,RECT* sr,DWORD flags){
    DrawOperation operation; if(operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy())DrawCall(Blts);if(!readingDraw&&!releasingDraw&&!GdiSourceBusy()&&operation.outer)try{RestorePrimaryFps(d);}catch(...){}auto next=DrawOriginal<BltFast,I>(7);
    HRESULT hr=next?next(d,x,y,s,sr,flags):E_FAIL;
    std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);
    if(SUCCEEDED(hr)&&!readingDraw&&!releasingDraw&&!GdiSourceBusy()&&operation.outer)try{
        PublicationScope trace(7,2,flags,d);auto input=Surface(s);DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);
        if(input&&SUCCEEDED(input->GetSurfaceDesc(&desc))){RECT region{static_cast<LONG>(x),static_cast<LONG>(y),
            static_cast<LONG>(x)+(sr?sr->right-sr->left:static_cast<LONG>(desc.dwWidth)),
            static_cast<LONG>(y)+(sr?sr->bottom-sr->top:static_cast<LONG>(desc.dwHeight))};
            if(lock.owns_lock()){TraceDrawTransfer(2,d,&region,s,sr,flags);CaptureBlt(d,&region,s,sr,flags,nullptr,true);}
            else TrackContendedBlt(d,&region,s,sr,flags,nullptr,true);}
        else InvalidateDrawWrite(d);}
    catch(...){}return hr;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnFlip(void* d,void* target,DWORD flags){
    DrawOperation operation; if(operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy())DrawCall(Flips);auto next=DrawOriginal<Flip,I>(11);
    std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);
    ComPtr<IDirectDrawSurface7> back;
    FlipCapture pending;
    std::unique_ptr<FpsOverlayPass> fps;if(lock.owns_lock()&&!readingDraw&&!releasingDraw&&!GdiSourceBusy()&&operation.outer)try{auto primary=Surface(d);if(Primary(primary.Get())){
        HWND window=Target(primary.Get());back=Surface(target);
        if(!back){DDSCAPS2 caps{};caps.dwCaps=DDSCAPS_BACKBUFFER;primary->GetAttachedSurface(&caps,&back);}
        // Read before DirectDraw rotates the buffers. Only a successful flip can publish it.
        if(back)Capture(back.Get(),window,nullptr,primary.Get(),nullptr,nullptr,true,false,nullptr,&pending);fps=DrawGameFpsDraw(primary.Get(),window,target==nullptr);}}
    catch(...){}HRESULT result=next?next(d,target,flags):E_FAIL;if(fps)fps->Presented(result);
    if(SUCCEEDED(result)&&operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy())try{
        InvalidateDrawWrite(d);
        if(pending.window&&Requested(pending.window)){
            PublicationScope trace(7,3,flags,d);
            if(auto* copy=OpenDrawOutput(pending.window,pending.width,pending.height)){
                copy->output.drawStretch=0;
                PublishDrawCapture(*copy,flipPixels.data(),pending.width,pending.bits,pending.source,pending.capturedAt);
            }
        }
        if(back)DiscardDrawPicture(back.Get());
        else if(target)InvalidateDrawWrite(target);
    }catch(...){}
    return result;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnUnlock(void* d,void* rect){
    DrawOperation operation; if(operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy())DrawCall(Unlocks);auto next=DrawOriginal<Unlock,I>(32);
    HRESULT hr=next?next(d,rect):E_FAIL;
    std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);
    if(SUCCEEDED(hr)&&!readingDraw&&!releasingDraw&&!GdiSourceBusy()&&operation.outer)try{
        if(lock.owns_lock()){TraceDrawTransfer(4,d,nullptr,nullptr,nullptr,0);PublicationScope trace(7,4,0,d);CapturePrimary(d);}
        else MarkContendedDrawWrite(Surface(d).Get());
    }catch(...){}return hr;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnReleaseDC(void* d,HDC dc){
    DrawOperation operation; if(operation.outer&&!readingDraw&&!releasingDraw&&!GdiSourceBusy())DrawCall(Other);auto next=DrawOriginal<ReleaseDC,I>(26);
    const bool observe=!readingDraw&&!releasingDraw&&!GdiSourceBusy()&&operation.outer;
    DcFrame frame;GdiInput input;
    if(observe)try{
        input=CurrentGdiSource(dc);
        std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);
        if(lock.owns_lock())frame=ReadPrimaryDC(d,dc);
    }catch(...){}
    HRESULT hr=next?next(d,dc):E_FAIL;
    if(!observe||FAILED(hr))return hr;
    std::unique_lock<std::recursive_mutex> lock(gate,std::try_to_lock);
    try{
        if(input.window)EndGdiSource(dc,input.serial);
        auto surface=Surface(d);
        if(!lock.owns_lock()){MarkContendedDrawWrite(surface.Get());return hr;}
        InvalidateDrawPixels(surface.Get());TraceDrawTransfer(6,d,nullptr,nullptr,nullptr,0);
        if(surface&&!Primary(surface.Get()))return hr;
        const auto epoch=drawBltEpoch.fetch_add(1,std::memory_order_relaxed)+1;
        auto found=copies.find(frame.window);
        if(frame.copy&&found!=copies.end()&&found->second==frame.copy&&frame.copy->dcVersion==frame.version&&frame.copy->output.data->sequence==frame.sequence&&Requested(frame.window)){
            PublicationScope trace(7,6,0,reinterpret_cast<void*>(frame.source));DrawCount(Captures);
            auto& copy=*frame.copy;
            if(input.window!=frame.window)input={};
            const bool matched=copy.MatchesOriginal(input,frame.region);
            if(EqualRect(&input.fullDestination,&frame.region)){
                const auto width=static_cast<UINT>(input.fullSource.cx),height=static_cast<UINT>(input.fullSource.cy);
                copy.output.drawStretch=width!=copy.output.width||height!=copy.output.height?EncodeDrawStretch(width,height):0;
            }else if(matched){
                // A verified inset original carries its own size, without full-raster scaling.
                copy.output.drawStretch=0;
            }else copy.output.drawStretch=CommittedDrawStretch(copy,surface.Get(),frame.region);
            if(!matched)input={};
            if(PublishDrawCapture(copy,copy.composed.pixels,copy.output.width,32,frame.source,frame.capturedAt,input,7)&&surface)
                TrackPublishedDrawBlt(copy,surface.Get(),frame.region,epoch);
        }else{PublicationScope trace(7,5,0,d);CapturePrimary(d);}
    }catch(...){}return hr;
}
void* restoreAllEntry{};
using RestoreAll=HRESULT(STDMETHODCALLTYPE*)(IDirectDraw7*);
void DiscardLostDrawSurface(IDirectDrawSurface7* surface){
    DiscardDrawPicture(surface);
    ForgetDrawGeometry(surface);
    surface->FreePrivateData(drawBltTokenKey);
    for(auto& picture:drawPictures)
        if(picture.source.Get()==surface)picture.source.Reset();
}
HRESULT CALLBACK ForgetLostDrawSurface(IDirectDrawSurface7* surface,DDSURFACEDESC2*,void*){
    ComPtr<IDirectDrawSurface7> enumerated;
    enumerated.Attach(surface);
    if(surface->IsLost()==DDERR_SURFACELOST){
        DiscardLostDrawSurface(surface);
        if(Primary(surface))ForgetGameFpsDraw(surface);
    }
    return DDENUMRET_OK;
}
HRESULT STDMETHODCALLTYPE OnRestoreAll(IDirectDraw7* draw){
    auto next=reinterpret_cast<RestoreAll>(CodeOriginal(restoreAllEntry));
    struct Scope{Scope(){++releasingDraw;}~Scope(){--releasingDraw;}} scope;
    {
        std::lock_guard<std::recursive_mutex> lock(gate);
        draw->EnumSurfaces(DDENUMSURFACES_DOESEXIST|DDENUMSURFACES_ALL,nullptr,nullptr,&ForgetLostDrawSurface);
    }
    return next?next(draw):E_FAIL;
}
template<unsigned I> HRESULT STDMETHODCALLTYPE OnRestore(void* surface){auto next=DrawOriginal<HRESULT(STDMETHODCALLTYPE*)(void*),I>(27);{std::lock_guard<std::recursive_mutex> lock(gate);auto current=Surface(surface);if(current&&current->IsLost()==DDERR_SURFACELOST){DiscardLostDrawSurface(current.Get());if(Primary(current.Get()))ForgetGameFpsDraw(current.Get());else{ComPtr<IUnknown> parent;ComPtr<IDirectDraw7> draw;ComPtr<IDirectDrawSurface7> primary;if(SUCCEEDED(current->GetDDInterface(reinterpret_cast<void**>(parent.GetAddressOf())))&&SUCCEEDED(parent->QueryInterface(IID_IDirectDraw7,&draw))&&SUCCEEDED(draw->GetGDISurface(&primary)))ForgetGameFpsDraw(primary.Get());}}}struct Scope{Scope(){++releasingDraw;}~Scope(){--releasingDraw;}} scope;return next?next(surface):E_FAIL;}
template<unsigned I> ULONG STDMETHODCALLTYPE OnRelease(void* surface){
    auto next=DrawOriginal<Release,I>(2);
    struct ReleaseScope {ReleaseScope(){++releasingDraw;}~ReleaseScope(){--releasingDraw;}} scope;
    // The runtime can call Unlock/ReleaseDC while destroying a surface. Its
    // partially destroyed COM object must never be queried by capture callbacks.
    return next?next(surface):0;
}
template<unsigned I> bool AttachSurface(){
    bool ok=true;
    for(auto entry:{std::pair<unsigned,void*>{2,reinterpret_cast<void*>(&OnRelease<I>)},{5,reinterpret_cast<void*>(&OnBlt<I>)},{7,reinterpret_cast<void*>(&OnBltFast<I>)},{11,reinterpret_cast<void*>(&OnFlip<I>)},{17,reinterpret_cast<void*>(&OnGetDC<I>)},{25,reinterpret_cast<void*>(&OnLock<I>)},{26,reinterpret_cast<void*>(&OnReleaseDC<I>)},{27,reinterpret_cast<void*>(&OnRestore<I>)},{32,reinterpret_cast<void*>(&OnUnlock<I>)}})
        ok=PatchAddress(drawEntries[I][entry.first],entry.second)&&ok;
    return ok;
}
template<unsigned I> bool HookSurface(IUnknown* surface){
    auto table=*reinterpret_cast<void***>(surface);for(unsigned slot:{2u,5u,7u,11u,17u,25u,26u,27u,32u})drawEntries[I][slot]=table[slot];
    return AttachSurface<I>();
}
}
// -1 means no complete prepared address table. A patch failure must not fall
// back and overwrite entries already referenced by installed callbacks.
int InstallPreparedDraw(){restoreAllEntry=PreparedAddress(75,25);if(!restoreAllEntry)return -1;
    for(unsigned i=0;i<5;i++)for(unsigned slot:{2u,5u,7u,11u,17u,25u,26u,27u,32u})if(!PreparedAddress(70+i,slot))return -1;
    for(unsigned i=0;i<5;i++)for(unsigned slot:{2u,5u,7u,11u,17u,25u,26u,27u,32u})drawEntries[i][slot]=PreparedAddress(70+i,slot);
    if(!PatchAddress(restoreAllEntry,reinterpret_cast<void*>(&OnRestoreAll)))return 0;bool a=AttachSurface<0>(),b=AttachSurface<1>(),c=AttachSurface<2>(),d=AttachSurface<3>(),e=AttachSurface<4>();return a&&b&&c&&d&&e?1:0;
}
    bool InstallPreparedDirectDrawOnly(){InitDrawDiagnostic();int prepared=InstallPreparedDraw();if(prepared==1)InstallGdiSources();DrawStage(prepared==1?2:4);return prepared==1;}
    bool InstallDirectDraw(bool preparedOnly){
    InitDrawDiagnostic();
      int prepared=InstallPreparedDraw();if(prepared>=0){if(prepared)InstallGdiSources();DrawStage(prepared?2:4);return prepared!=0;}
      if(preparedOnly)return false;
      InstallGdiSources();
    DEVMODEW mode{};mode.dmSize=sizeof(mode);if(EnumDisplaySettingsW(nullptr,ENUM_CURRENT_SETTINGS,&mode)&&mode.dmBitsPerPel==8)return false;
    HMODULE runtime=LoadLibraryW(L"ddraw.dll");if(!runtime)return false;
    auto create=reinterpret_cast<HRESULT(WINAPI*)(GUID*,void**,REFIID,IUnknown*)>(GetProcAddress(runtime,"DirectDrawCreateEx"));
    if(!create)return false;ComPtr<IDirectDraw7> draw;
    if(FAILED(create(nullptr,reinterpret_cast<void**>(draw.GetAddressOf()),IID_IDirectDraw7,nullptr)))return false;
    HWND window=CreateWindowW(L"STATIC",L"",WS_POPUP,0,0,16,16,nullptr,nullptr,nullptr,nullptr);if(!window)return false;
    restoreAllEntry=(*reinterpret_cast<void***>(draw.Get()))[25];if(!PatchAddress(restoreAllEntry,reinterpret_cast<void*>(&OnRestoreAll)))return false;bool result=false;
    if(SUCCEEDED(draw->SetCooperativeLevel(window,DDSCL_NORMAL))){
        DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);desc.dwFlags=DDSD_CAPS|DDSD_WIDTH|DDSD_HEIGHT;
        desc.dwWidth=16;desc.dwHeight=16;desc.ddsCaps.dwCaps=DDSCAPS_OFFSCREENPLAIN|DDSCAPS_SYSTEMMEMORY;
        ComPtr<IDirectDrawSurface7> surface;
        if(SUCCEEDED(draw->CreateSurface(&desc,&surface,nullptr))){
            result=HookSurface<0>(surface.Get());
            ComPtr<IUnknown> old;
            if(SUCCEEDED(surface->QueryInterface(IID_IDirectDrawSurface,&old)))result=HookSurface<1>(old.Get())&&result;old.Reset();
            if(SUCCEEDED(surface->QueryInterface(IID_IDirectDrawSurface2,&old)))result=HookSurface<2>(old.Get())&&result;old.Reset();
            if(SUCCEEDED(surface->QueryInterface(IID_IDirectDrawSurface3,&old)))result=HookSurface<3>(old.Get())&&result;old.Reset();
            if(SUCCEEDED(surface->QueryInterface(IID_IDirectDrawSurface4,&old)))result=HookSurface<4>(old.Get())&&result;
        }
    }
    draw.Reset();DestroyWindow(window);DrawStage(result?3:4);return result;
}
void StopDirectDraw(HWND window){
    StopGdiSource(window);StopGameFpsDraw(window);copies.erase(window);
    if(!RequestedWindow()){drawPictures.clear();++drawGeometryEpoch;std::vector<unsigned char>().swap(flipPixels);}
}
}



