#include <vector>
#include <algorithm>
#include <climits>
#include "BgraCaptureCopy.h"
#include "LegacyGdiSource.h"
namespace legacy {
std::wstring Channel(HWND window);
namespace {
constexpr UINT MaxBytes=64*1024*1024;
struct Context {
    HWND window{};RECT region{};UINT64 serial{};std::shared_ptr<const GdiImage> image;bool written{};
    RECT destination{};int stretchMode{};
    RECT fullDestination{};SIZE fullSource{};
};
auto& contexts=*new std::map<HDC,Context>;
std::mutex& contextGate=*new std::mutex;
UINT64 serial{};thread_local unsigned depth{};thread_local bool copying{};
struct Scope {bool active;explicit Scope(bool enabled):active(enabled){if(active)++depth;}~Scope(){if(active)--depth;}};
struct ErrorState {DWORD value=GetLastError();~ErrorState(){SetLastError(value);}void Before(){SetLastError(value);}void After(){value=GetLastError();}};
struct CopyScope {CopyScope(){copying=true;}~CopyScope(){copying=false;}};
bool ReadMemory(const void* from,void* to,SIZE_T bytes){SIZE_T read{};return from&&ReadProcessMemory(GetCurrentProcess(),from,to,bytes,&read)&&read==bytes;}
bool ImageSize(int width,int height){return width>=16&&height>=16&&width<=16384&&height<=16384&&!((width|height)&1)&&UINT64(width)*height*4<=MaxBytes;}
Context Candidate(HDC dc,int x,int y,int width,int height,bool& extract){
    if(copying||depth||!width||!height)return {};
    const auto right=INT64(x)+width,bottom=INT64(y)+height;
    if(right>LONG_MAX||right<LONG_MIN||bottom>LONG_MAX||bottom<LONG_MIN)return {};
    Context context;
    {std::lock_guard<std::mutex> lock(contextGate);auto found=contexts.find(dc);if(found==contexts.end())return {};context=found->second;}
    POINT points[2]{{x,y},{static_cast<LONG>(right),static_cast<LONG>(bottom)}};
    if(GetMapMode(dc)!=MM_TEXT||!LPtoDP(dc,points,2))return context;
    RECT drawn{(std::min)(points[0].x,points[1].x),(std::min)(points[0].y,points[1].y),
        (std::max)(points[0].x,points[1].x),(std::max)(points[0].y,points[1].y)},visible{};
    const auto& r=context.region;INT64 w=INT64(drawn.right)-drawn.left,h=INT64(drawn.bottom)-drawn.top,rw=INT64(r.right)-r.left,rh=INT64(r.bottom)-r.top;
    if(!IntersectRect(&visible,&r,&drawn))return {};
    extract=width>0&&height>0&&drawn.left>=r.left-2&&drawn.top>=r.top-2&&drawn.right<=r.right+2&&drawn.bottom<=r.bottom+2&&
        INT64(w)*h*2>=INT64(rw)*rh&&INT64(w)*2>=rw&&INT64(h)*2>=rh&&(!context.written||EqualRect(&visible,&r));
    if(extract){
        // GetClipBox uses logical coordinates. A complex region can have holes even
        // when its bounding rectangle covers the entire destination.
        RECT clip{};
        extract=GetClipBox(dc,&clip)==SIMPLEREGION&&clip.left<=x&&clip.top<=y&&clip.right>=right&&clip.bottom>=bottom;
        if(extract){context.destination=drawn;context.stretchMode=GetStretchBltMode(dc);}
    }
    return context;
}
void Commit(HDC dc,const Context& context,std::shared_ptr<GdiImage> image,bool preserveNested=false){
    std::lock_guard<std::mutex> lock(contextGate);
    auto found=contexts.find(dc);if(found!=contexts.end()&&found->second.serial==context.serial){
        if(preserveNested&&!image&&found->second.image!=context.image)return;
        found->second.written=true;
        if(image&&EqualRect(&context.destination,&context.region)){
            found->second.fullDestination=context.destination;
            found->second.fullSource={static_cast<LONG>(image->width),static_cast<LONG>(image->height)};
        }
        found->second.destination=context.destination;
        found->second.stretchMode=context.stretchMode;
        found->second.image=std::move(image);
    }
}
unsigned Component(DWORD pixel,DWORD mask){if(!mask)return 0;unsigned shift=0;while(!(mask&1)){mask>>=1;++shift;}return unsigned((UINT64((pixel>>shift)&mask)*255+mask/2)/mask);}
bool Mask(DWORD mask){if(!mask)return false;while(!(mask&1))mask>>=1;return (mask&(mask+1))==0;}
std::shared_ptr<GdiImage> Dib(const void* info,const void* bits,int sx,int sy,int sw,int sh,UINT usage){
    if(usage!=DIB_RGB_COLORS)return {};
    BITMAPINFOHEADER header{};if(!ReadMemory(info,&header,sizeof(header))||header.biSize!=sizeof(header)||header.biPlanes!=1||header.biHeight==LONG_MIN)return {};
    int width=header.biWidth,height=header.biHeight<0?-header.biHeight:header.biHeight;
    if(sw==-1)sw=width;if(sh==-1)sh=height;
    if(!ImageSize(width,height)||sx||sy||sw!=width||sh!=height||!(header.biBitCount==8||header.biBitCount==16||header.biBitCount==24||header.biBitCount==32)||!(header.biCompression==BI_RGB||header.biCompression==BI_BITFIELDS))return {};
    if(header.biCompression==BI_BITFIELDS&&header.biBitCount!=16&&header.biBitCount!=32)return {};
    DWORD masks[3]{header.biBitCount==16?0x7c00u:0xff0000u,header.biBitCount==16?0x03e0u:0x00ff00u,header.biBitCount==16?0x001fu:0x0000ffu};
    if(header.biCompression==BI_BITFIELDS&&!ReadMemory(static_cast<const BYTE*>(info)+sizeof(header),masks,sizeof(masks)))return {};
    if(!Mask(masks[0])||!Mask(masks[1])||!Mask(masks[2])||(masks[0]&masks[1])||(masks[0]&masks[2])||(masks[1]&masks[2])||(header.biBitCount==16&&((masks[0]|masks[1]|masks[2])>0xffff)))return {};
    const bool standard32=header.biBitCount==32&&masks[1]==0x00ff00;
    const bool bgra=standard32&&masks[0]==0xff0000&&masks[2]==0x0000ff;
    const bool rgba=standard32&&masks[0]==0x0000ff&&masks[2]==0xff0000;
    RGBQUAD palette[256]{};UINT colors=header.biBitCount==8?(header.biClrUsed?header.biClrUsed:256):0;
    if(colors>256||(colors&&!ReadMemory(static_cast<const BYTE*>(info)+sizeof(header),palette,colors*sizeof(RGBQUAD))))return {};
    SIZE_T stride=((UINT64(width)*header.biBitCount+31)/32)*4,bytes=stride*height;if(bytes>MaxBytes||(header.biSizeImage&&header.biSizeImage<bytes))return {};
    auto image=std::make_shared<GdiImage>();image->width=width;image->height=height;image->source=reinterpret_cast<UINT64>(bits);image->capturedAt=sdrframe::Now();
    if(bgra||rgba){
        auto& pixels=image->pixels;
        pixels.resize(bytes);
        if(!ReadMemory(bits,pixels.data(),bytes))return {};
        const auto convert=bgra?sdrframe::CopyBgraRow<false,true>:sdrframe::CopyBgraRow<true,true>;
        if(header.biHeight<0){
            for(int y=0;y<height;++y){auto row=pixels.data()+SIZE_T(y)*stride;convert(row,row,width);}
        }else{
            std::vector<BYTE> row(stride);
            for(int y=0;y<height/2;++y){
                auto top=pixels.data()+SIZE_T(y)*stride;
                auto bottom=pixels.data()+SIZE_T(height-1-y)*stride;
                memcpy(row.data(),top,stride);
                convert(top,bottom,width);
                convert(bottom,row.data(),width);
            }
        }
        return image;
    }
    std::vector<BYTE> source(bytes);if(!ReadMemory(bits,source.data(),bytes))return {};
    image->pixels.resize(SIZE_T(width)*height*4);
    for(int y=0;y<height;y++){auto row=source.data()+SIZE_T(header.biHeight>0?height-1-y:y)*stride;auto out=image->pixels.data()+SIZE_T(y)*width*4;
        for(int x=0;x<width;x++){if(colors){UINT index=row[x];if(index>=colors)return {};out[x*4]=palette[index].rgbBlue;out[x*4+1]=palette[index].rgbGreen;out[x*4+2]=palette[index].rgbRed;}
            else{DWORD pixel{};memcpy(&pixel,row+SIZE_T(x)*(header.biBitCount/8),header.biBitCount/8);out[x*4]=BYTE(Component(pixel,masks[2]));out[x*4+1]=BYTE(Component(pixel,masks[1]));out[x*4+2]=BYTE(Component(pixel,masks[0]));}out[x*4+3]=255;}}
    return image;
}
std::shared_ptr<GdiImage> Bitmap(HDC source,int x,int y,int width,int height){
    if(GetObjectType(source)!=OBJ_MEMDC||GetMapMode(source)!=MM_TEXT)return {};
    HGDIOBJ selected=GetCurrentObject(source,OBJ_BITMAP);BITMAP bm{};if(!selected||GetObjectW(selected,sizeof(bm),&bm)!=sizeof(bm)||!ImageSize(bm.bmWidth,bm.bmHeight)||x||y||width!=bm.bmWidth||height!=bm.bmHeight)return {};
    POINT points[2]{{0,0},{width,height}};if(!LPtoDP(source,points,2)||points[0].x||points[0].y||points[1].x!=width||points[1].y!=height)return {};
    struct Memory {HDC dc{};HBITMAP bitmap{};HGDIOBJ old{};~Memory(){if(dc&&old&&old!=HGDI_ERROR)SelectObject(dc,old);if(bitmap)DeleteObject(bitmap);if(dc)DeleteDC(dc);}} memory;
    BITMAPINFO info{};info.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);info.bmiHeader.biWidth=width;info.bmiHeader.biHeight=-height;info.bmiHeader.biPlanes=1;info.bmiHeader.biBitCount=32;void* pixels{};
    memory.dc=CreateCompatibleDC(source);if(!memory.dc)return {};memory.bitmap=CreateDIBSection(source,&info,DIB_RGB_COLORS,&pixels,nullptr,0);if(!memory.bitmap||!pixels)return {};memory.old=SelectObject(memory.dc,memory.bitmap);if(!memory.old||memory.old==HGDI_ERROR)return {};
    const auto capturedAt=sdrframe::Now();
    CopyScope scope;if(!BitBlt(memory.dc,0,0,width,height,source,0,0,SRCCOPY)||!GdiFlush())return {};
    auto image=std::make_shared<GdiImage>();image->width=width;image->height=height;image->source=reinterpret_cast<UINT64>(selected);image->capturedAt=capturedAt;image->pixels.resize(SIZE_T(width)*height*4);memcpy(image->pixels.data(),pixels,image->pixels.size());for(SIZE_T i=3;i<image->pixels.size();i+=4)image->pixels[i]=255;return image;
}
using StretchDib=int(WINAPI*)(HDC,int,int,int,int,int,int,int,int,const void*,const BITMAPINFO*,UINT,DWORD);
using Stretch=BOOL(WINAPI*)(HDC,int,int,int,int,HDC,int,int,int,int,DWORD);
using Blit=BOOL(WINAPI*)(HDC,int,int,int,int,HDC,int,int,DWORD);
using Draw=BOOL(WINAPI*)(HANDLE,HDC,int,int,int,int,LPBITMAPINFOHEADER,LPVOID,int,int,int,int,UINT);
using Pattern=BOOL(WINAPI*)(HDC,int,int,int,int,DWORD);
using Fill=int(WINAPI*)(HDC,const RECT*,HBRUSH);
void* dibEntry{},*stretchEntry{},*blitEntry{},*drawEntry{},*patternEntry{},*fillEntry{};
int WINAPI OnDib(HDC dc,int x,int y,int w,int h,int sx,int sy,int sw,int sh,const void* bits,const BITMAPINFO* info,UINT usage,DWORD rop){auto next=reinterpret_cast<StretchDib>(CodeOriginal(dibEntry));ErrorState error;Context c;bool extract=false;std::shared_ptr<GdiImage> image;try{c=Candidate(dc,x,y,w,h,extract);if(extract&&rop==SRCCOPY)image=Dib(info,bits,sx,sy,sw,sh,usage);}catch(...){}Scope scope(c.window&&(!extract||image!=nullptr));error.Before();int result=next?next(dc,x,y,w,h,sx,sy,sw,sh,bits,info,usage,rop):GDI_ERROR;error.After();if(c.window&&result!=GDI_ERROR&&result!=0)try{Commit(dc,c,std::move(image),extract);}catch(...){}return result;}
BOOL WINAPI OnStretch(HDC dc,int x,int y,int w,int h,HDC source,int sx,int sy,int sw,int sh,DWORD rop){auto next=reinterpret_cast<Stretch>(CodeOriginal(stretchEntry));ErrorState error;Context c;bool extract=false;std::shared_ptr<GdiImage> image;try{c=Candidate(dc,x,y,w,h,extract);if(extract&&rop==SRCCOPY)image=Bitmap(source,sx,sy,sw,sh);}catch(...){}Scope scope(c.window&&(!extract||image!=nullptr));error.Before();BOOL result=next&&next(dc,x,y,w,h,source,sx,sy,sw,sh,rop);error.After();if(c.window&&result)try{Commit(dc,c,std::move(image),extract);}catch(...){}return result;}
BOOL WINAPI OnBlit(HDC dc,int x,int y,int w,int h,HDC source,int sx,int sy,DWORD rop){auto next=reinterpret_cast<Blit>(CodeOriginal(blitEntry));ErrorState error;Context c;bool extract=false;std::shared_ptr<GdiImage> image;try{c=Candidate(dc,x,y,w,h,extract);if(extract&&rop==SRCCOPY)image=Bitmap(source,sx,sy,w,h);}catch(...){}Scope scope(c.window&&(!extract||image!=nullptr));error.Before();BOOL result=next&&next(dc,x,y,w,h,source,sx,sy,rop);error.After();if(c.window&&result)try{Commit(dc,c,std::move(image),extract);}catch(...){}return result;}
BOOL WINAPI OnDraw(HANDLE draw,HDC dc,int x,int y,int w,int h,LPBITMAPINFOHEADER info,LPVOID bits,int sx,int sy,int sw,int sh,UINT flags){auto next=reinterpret_cast<Draw>(CodeOriginal(drawEntry));ErrorState error;Context c;bool extract=false;std::shared_ptr<GdiImage> image;try{if(!(flags&0x10)){c=Candidate(dc,x,y,w,h,extract);if(extract)image=Dib(info,bits,sx,sy,sw,sh,DIB_RGB_COLORS);}}catch(...){}Scope scope(c.window&&(!extract||image!=nullptr));error.Before();BOOL result=next&&next(draw,dc,x,y,w,h,info,bits,sx,sy,sw,sh,flags);error.After();if(c.window&&result)try{Commit(dc,c,std::move(image),extract);}catch(...){}return result;}
BOOL WINAPI OnPattern(HDC dc,int x,int y,int width,int height,DWORD rop){
    auto next=reinterpret_cast<Pattern>(CodeOriginal(patternEntry));
    ErrorState error;Context context;bool extract=false;
    try{context=Candidate(dc,x,y,width,height,extract);}catch(...){}
    Scope scope(context.window!=nullptr);
    error.Before();BOOL result=next&&next(dc,x,y,width,height,rop);error.After();
    if(result&&context.window)try{Commit(dc,context,{});}catch(...){}
    return result;
}
int WINAPI OnFill(HDC dc,const RECT* rect,HBRUSH brush){
    auto next=reinterpret_cast<Fill>(CodeOriginal(fillEntry));
    ErrorState error;Context context;bool extract=false;RECT bounds{};
    try{if(!GdiSourceBusy()&&ReadMemory(rect,&bounds,sizeof(bounds))){
        const auto width=INT64(bounds.right)-bounds.left,height=INT64(bounds.bottom)-bounds.top;
        if(width>0&&width<=INT_MAX&&height>0&&height<=INT_MAX)
            context=Candidate(dc,bounds.left,bounds.top,int(width),int(height),extract);
    }}catch(...){}
    Scope scope(context.window!=nullptr);
    error.Before();int result=next?next(dc,rect,brush):0;error.After();
    if(result&&context.window)try{Commit(dc,context,{});}catch(...){}
    return result;
}
struct OriginalOutput {
    HANDLE map{},mutex{};FrameHeader* data{};
    UINT64 copiedVersion{};
    ~OriginalOutput(){if(data)UnmapViewOfFile(data);if(map)CloseHandle(map);if(mutex)CloseHandle(mutex);}
    bool Open(HWND window){auto name=Channel(window)+L".original";constexpr auto total=MaxBytes+sizeof(FrameHeader)+sdrframe::TimingBytes;map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,total,name.c_str());if(!map||GetLastError()==ERROR_ALREADY_EXISTS)return false;mutex=CreateMutexW(nullptr,FALSE,(name+L".lock").c_str());data=static_cast<FrameHeader*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,total));return data&&mutex;}
};
auto& outputs=*new std::map<HWND,std::unique_ptr<OriginalOutput>>;
bool Hook(HMODULE module,const char* name,void*& entry,void* callback){if(entry)return true;if(!module)return false;auto address=GetProcAddress(module,name);if(!address)return false;HMODULE pinned{};if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,reinterpret_cast<LPCWSTR>(address),&pinned))return false;entry=reinterpret_cast<void*>(address);if(PatchAddress(entry,callback))return true;entry=nullptr;return false;}
}
bool GdiSourceBusy() noexcept{return copying||depth!=0;}
bool InstallGdiSources(){HMODULE gdi=GetModuleHandleW(L"gdi32.dll");bool ok=Hook(gdi,"StretchDIBits",dibEntry,reinterpret_cast<void*>(&OnDib));ok=Hook(gdi,"StretchBlt",stretchEntry,reinterpret_cast<void*>(&OnStretch))&&ok;ok=Hook(gdi,"BitBlt",blitEntry,reinterpret_cast<void*>(&OnBlit))&&ok;Hook(gdi,"PatBlt",patternEntry,reinterpret_cast<void*>(&OnPattern));Hook(GetModuleHandleW(L"user32.dll"),"FillRect",fillEntry,reinterpret_cast<void*>(&OnFill));Hook(GetModuleHandleW(L"msvfw32.dll"),"DrawDibDraw",drawEntry,reinterpret_cast<void*>(&OnDraw));return ok;}
void BeginGdiSource(HDC dc,HWND window,RECT region){std::lock_guard<std::mutex> lock(contextGate);contexts[dc]={window,region,++serial,{}};}
GdiInput CurrentGdiSource(HDC dc){
    std::lock_guard<std::mutex> lock(contextGate);
    auto it=contexts.find(dc);
    if(it==contexts.end())return {};
    const auto& context=it->second;
    return {context.window,context.serial,context.image,0,context.destination,context.stretchMode,
        context.fullDestination,context.fullSource};
}
void EndGdiSource(HDC dc,UINT64 token){std::lock_guard<std::mutex> lock(contextGate);auto it=contexts.find(dc);if(it!=contexts.end()&&it->second.serial==token)contexts.erase(it);}
void StopGdiSource(HWND window){outputs.erase(window);std::lock_guard<std::mutex> lock(contextGate);for(auto it=contexts.begin();it!=contexts.end();)if(it->second.window==window)it=contexts.erase(it);else ++it;}
bool PublishGdiSource(const GdiInput& input,const Output& primary,UINT operation){
    if(!input.image||input.window!=primary.window||!primary.data||!Requested(input.window))return false;
    if(!outputs.count(input.window)&&outputs.size()>=2){auto idle=std::find_if(outputs.begin(),outputs.end(),[](const auto& item){return !Requested(item.first);});if(idle==outputs.end())return false;outputs.erase(idle);}
    auto& output=outputs[input.window];if(!output){auto candidate=std::make_unique<OriginalOutput>();if(!candidate->Open(input.window)){outputs.erase(input.window);return false;}output=std::move(candidate);}
    DWORD result=WaitForSingleObject(output->mutex,2);if(result!=WAIT_OBJECT_0&&result!=WAIT_ABANDONED)return false;
    output->data->magic=0;output->data->width=input.image->width;output->data->height=input.image->height;output->data->reserved=0;output->data->reserved2=0x500000000ull|sdrframe::Timed;
    const auto version=input.image->contentVersion;
    if(result==WAIT_ABANDONED||!version||output->copiedVersion!=version)
        memcpy(output->data+1,input.image->pixels.data(),input.image->pixels.size());
    output->copiedVersion=version;
    const auto capturedAt=input.capturedAt?input.capturedAt:input.image->capturedAt;
    sdrframe::WriteTimestamp(output->data+1,input.image->width,input.image->height,capturedAt);
    output->data->sequence=primary.data->sequence;MemoryBarrier();output->data->magic=0x31435253;ReleaseMutex(output->mutex);
    if(primary.ready)SetEvent(primary.ready);
    PublicationScope trace(7,operation,0,reinterpret_cast<void*>(input.image->source));publication.format=32;TracePublication(primary,input.image->pixels.data(),input.image->width,input.image->height);
    return true;
}
}
