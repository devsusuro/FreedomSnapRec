#pragma once
#include <array>
#include <cmath>
#include <DirectXPackedVector.h>
// The mask is immutable. A candidate, accepted or paused desktop can keep its
// placement after the system cursor changes or the recorder moves its crop.
struct DesktopCursorInk {
    RECT area{};
    std::shared_ptr<const std::vector<unsigned char>> mask;
    RECT in(RECT crop) const {
        RECT overlap{},result{};
        if(!IntersectRect(&overlap,&crop,&area)||!mask)return overlap;
        result={overlap.right,overlap.bottom,overlap.left,overlap.top};
        for(int y=overlap.top;y<overlap.bottom;++y){
            auto row=mask->data()+size_t(y-area.top)*(area.right-area.left);
            int left=overlap.left,right=overlap.right;
            while(left<right&&!row[left-area.left])++left;
            if(left==right)continue;
            while(!row[right-1-area.left])--right;
            result.left=min(result.left,left);result.right=max(result.right,right);
            result.top=min(result.top,y);result.bottom=y+1;
        }
        return IsRectEmpty(&result)?RECT{}:result;
    }
};
struct DesktopCursorPatch {
    const unsigned char* pixels=nullptr;
    RECT area{};
    float scRgbWhite=0;
    bool matches(int x,int y,DWORD rgb) const {
        size_t i=size_t(y-area.top)*(area.right-area.left)+x-area.left;
        if(scRgbWhite==0){
            DWORD actual;memcpy(&actual,pixels+4*i,4);
            return (actual&0xffffff)==rgb;
        }
        // Compare opaque Win32 colors in linear scRGB, allowing half rounding.
        // A compositor can use nominal SDR white or the output's SDR white.
        static const std::array<float,256> linear=[]{
            std::array<float,256> values{};
            for(int n=0;n<256;++n){float v=n/255.f;values[n]=v<=.04045f?v/12.92f:std::pow((v+.055f)/1.055f,2.4f);}
            return values;
        }();
        unsigned short rgba[4];memcpy(rgba,pixels+8*i,8);
        bool nominal=true,display=true;
        for(int c=0;c<3;++c){
            float actual=DirectX::PackedVector::XMConvertHalfToFloat(rgba[c]);
            float expected=linear[(rgb>>(16-c*8))&255];
            nominal=nominal&&std::abs(actual-expected)<=.00002f+.001f*expected;
            float scaled=expected*scRgbWhite;
            display=display&&std::abs(actual-scaled)<=.00002f+.001f*scaled;
        }
        return nominal||display;
    }
};
struct DesktopCursorDetector {
    HDC dc=nullptr; HBITMAP bitmap=nullptr; HGDIOBJ previous=nullptr; void* pixels=nullptr;
    SIZE dibSize{};
    DesktopCursorDetector()=default;
    DesktopCursorDetector(const DesktopCursorDetector&)=delete;
    DesktopCursorDetector& operator=(const DesktopCursorDetector&)=delete;
    ~DesktopCursorDetector(){if(dc){SelectObject(dc,previous);DeleteObject(bitmap);DeleteDC(dc);}}
    void prepareCursorSurface(int w,int h){
        if(dc&&w<=dibSize.cx&&h<=dibSize.cy)return;
        SIZE size{max(w,dibSize.cx),max(h,dibSize.cy)};
        BITMAPINFO b{};b.bmiHeader.biSize=sizeof(BITMAPINFOHEADER);b.bmiHeader.biWidth=size.cx;b.bmiHeader.biHeight=-size.cy;b.bmiHeader.biPlanes=1;b.bmiHeader.biBitCount=32;
        HDC nextDc=CreateCompatibleDC(nullptr);void* nextPixels=nullptr;
        HBITMAP nextBitmap=CreateDIBSection(nextDc,&b,DIB_RGB_COLORS,&nextPixels,nullptr,0);
        if(!nextDc||!nextBitmap){if(nextBitmap)DeleteObject(nextBitmap);if(nextDc)DeleteDC(nextDc);throw hresult_error(E_OUTOFMEMORY);}
        auto original=SelectObject(nextDc,nextBitmap);
        if(!original||original==HGDI_ERROR){DeleteObject(nextBitmap);DeleteDC(nextDc);throw hresult_error(E_FAIL);}
        if(dc){SelectObject(dc,previous);DeleteObject(bitmap);DeleteDC(dc);}
        dc=nextDc;bitmap=nextBitmap;pixels=nextPixels;previous=original;dibSize=size;
    }

    HCURSOR cachedHandle=nullptr,cachedFirst=nullptr;
    SIZE cachedSize{};
    DWORD cachedSteps=0;
    DesktopCursorInk cachedShape;
    void shapeChanged(){cachedHandle=nullptr;}

    CURSORINFO before{};
    LONGLONG beforeTime=0;
    void beginDesktopRead(){
        before.cbSize=sizeof(before);
        LARGE_INTEGER timestamp{};
        if(GetCursorInfo(&before)){QueryPerformanceCounter(&timestamp);}
        beforeTime=timestamp.QuadPart;
    }

    // MOUSEMOVEPOINT uses the message clock and a 16-bit display coordinate.
    // Compare times by subtraction so the DWORD clock can wrap during a recording.
    struct PositionHistory{
        MOUSEMOVEPOINT points[64]{};
        int count=0;
        bool uncertain=false;
        bool coversPresentation=false;
    };
    static PositionHistory positionsAt(POINT current,LONGLONG presented){
        PositionHistory candidates;
        LARGE_INTEGER now{},frequency{};
        QueryPerformanceCounter(&now);
        QueryPerformanceFrequency(&frequency);
        auto age=now.QuadPart-presented;
        if(age<0||age/frequency.QuadPart>3600)return candidates;
        auto elapsedMs=age*1000/frequency.QuadPart;
        // Message times have system-tick granularity, while DXGI reports QPC.
        static const LONG quantum=[]{
            DWORD adjustment=0,increment=0;BOOL disabled=FALSE;
            return GetSystemTimeAdjustment(&adjustment,&increment,&disabled)?
                static_cast<LONG>((increment+9999)/10000):16L;
        }();
        candidates.uncertain=elapsedMs>=quantum;
        DWORD frameTime=GetTickCount()-static_cast<DWORD>(elapsedMs);
        MOUSEMOVEPOINT query{current.x&0xffff,current.y&0xffff},points[64]{};
        int count=GetMouseMovePointsEx(sizeof(query),&query,points,64,GMMP_USE_DISPLAY_POINTS);
        for(int i=0;i<count;++i){
            LONG delta=static_cast<LONG>(points[i].time-frameTime);
            if(delta>quantum)continue;
            candidates.points[candidates.count++]=points[i];
            if(delta < -quantum){candidates.coversPresentation=true;break;}
        }
        return candidates;
    }
    bool firstObservation=true;
    template<class ReadPatch>
    DesktopCursorInk observe(RECT monitor,ReadPatch readPatch,LONGLONG presented=0,const RECT* recording=nullptr){
        bool first=firstObservation;
        firstObservation=false;
        CURSORINFO cursor{sizeof(cursor)};
        if(!GetCursorInfo(&cursor))return {monitor};
        bool verify=false;
        if(presented){
            auto history=positionsAt(cursor.ptScreenPos,presented);
            for(int i=0;i<history.count;++i){
                auto point=history.points[i];
                auto sample=cursor;
                sample.ptScreenPos={static_cast<SHORT>(point.x),static_cast<SHORT>(point.y)};
                // A hide or shape change during acquisition can leave the older
                // cursor on the desktop even though it is no longer visible now.
                if(beforeTime&&beforeTime<=presented&&sample.ptScreenPos.x==before.ptScreenPos.x&&
                    sample.ptScreenPos.y==before.ptScreenPos.y)sample=before;
                if(!(sample.flags&CURSOR_SHOWING))continue;
                verify=!history.coversPresentation||history.count>1||sample.ptScreenPos.x!=cursor.ptScreenPos.x||
                    sample.ptScreenPos.y!=cursor.ptScreenPos.y||sample.hCursor!=cursor.hCursor;
                auto observed=locate(monitor,sample,readPatch,verify);
                if(!IsRectEmpty(&observed.area))return observed;
            }
            // A full history buffer can contain only moves newer than the
            // desktop. A failed match in that interval cannot rule out the
            // cursor observed immediately before frame acquisition.
            if(history.coversPresentation)return {};
            verify=history.count!=0;
            if(beforeTime&&beforeTime<=presented&&(before.flags&CURSOR_SHOWING)&&
                (before.hCursor!=cursor.hCursor||before.flags!=cursor.flags||
                 before.ptScreenPos.x!=cursor.ptScreenPos.x||before.ptScreenPos.y!=cursor.ptScreenPos.y)){
                auto previous=locate(monitor,before,readPatch,true);
                if(!IsRectEmpty(&previous.area))return previous;
                verify=true;
            }
            verify=verify||history.uncertain;
        }
        if(!(cursor.flags&CURSOR_SHOWING))return {};
        auto observed=locate(monitor,cursor,readPatch,verify);
        if(first&&verify&&recording&&IsRectEmpty(&observed.area)){
            RECT crop{};
            if(IntersectRect(&crop,recording,&monitor))return findFirstImage(cursor.hCursor,crop,readPatch);
        }
        return observed;
    }

    bool rasterize(HCURSOR cursor,int w,int h,DWORD step){
        auto black=static_cast<DWORD*>(pixels),white=black+size_t(dibSize.cx)*h;
        size_t bytes=size_t(dibSize.cx)*h*sizeof(DWORD);
        memset(black,0,bytes);memset(white,255,bytes);
        BOOL dark=DrawIconEx(dc,0,0,cursor,w,h,step,nullptr,DI_NORMAL);
        BOOL light=DrawIconEx(dc,0,h,cursor,w,h,step,nullptr,DI_NORMAL);
        GdiFlush();
        return dark&&light;
    }

    // A delayed first desktop can predate the oldest available mouse sample.
    // Look for one complete, isolated image. Two matches, clipped shapes and
    // low-contrast outlines do not establish a position. Read small strips so
    // the GPU path does not allocate a second full-size readback surface.
    template<class ReadPatch>
    DesktopCursorInk findFirstImage(HCURSOR cursor,RECT crop,ReadPatch& readPatch){
        RECT size{};
        if(!CursorFrameClock::bounds(cursor,{0,0},true,size))return {};
        const int w=size.right,h=size.bottom;
        if(w>128||h>128||w+2>crop.right-crop.left||h+2>crop.bottom-crop.top)return {};
        DWORD rate=0,steps=1;
        auto frameInfo=CursorFrameClock::frameInfo();
        if(frameInfo&&frameInfo(cursor,0,0,&rate,&steps)&&steps>1)return {};
        prepareCursorSurface(w,2*h);
        if(!rasterize(cursor,w,h,0))return {};
        struct Sample{int x,y;DWORD rgb;};
        std::vector<Sample> opaque;
        auto mask=std::make_shared<std::vector<unsigned char>>(size_t(w)*h);
        auto black=static_cast<DWORD*>(pixels),white=black+size_t(dibSize.cx)*h;
        for(int y=0;y<h;++y)for(int x=0;x<w;++x){
            size_t i=size_t(y)*dibSize.cx+x;
            DWORD dark=black[i]&0xffffff,light=white[i]&0xffffff;
            (*mask)[size_t(y)*w+x]=dark!=0||light!=0xffffff;
            if(dark==light)opaque.push_back({x,y,dark});
        }
        if(opaque.size()<8)return {};
        const auto horizontal=std::minmax_element(opaque.begin(),opaque.end(),[](auto a,auto b){return a.x<b.x;});
        Sample left=*horizontal.first,right=*horizontal.second,top=opaque.front(),bottom=opaque.back();
        DesktopCursorInk result;
        unsigned candidates=0;
        for(int row=crop.top+1;row<crop.bottom-h;row+=64){
            int end=min(row+64,crop.bottom-h);
            RECT strip{crop.left,row-1,crop.right,end+h};
            auto patch=readPatch(strip);
            if(!patch.pixels)return {};
            for(int y=row;y<end;++y)for(int x=crop.left+1;x<crop.right-w;++x){
                auto matches=[&](Sample p,int dx=0,int dy=0){return patch.matches(x+p.x+dx,y+p.y+dy,p.rgb);};
                if(!matches(top)||matches(top,0,-1)||!matches(bottom)||matches(bottom,0,1)||
                   !matches(left)||matches(left,-1)||!matches(right)||matches(right,1))continue;
                if(++candidates>64)return {};
                if(!std::all_of(opaque.begin(),opaque.end(),[&](Sample p){return matches(p);}))continue;
                if(result.mask)return {};
                result={{x,y,x+w,y+h},mask};
            }
        }
        return result;
    }

    // Opaque pixels of one color, such as the outline of an inverting cursor,
    // also match a plain background of that color. The image is there only if
    // the outline stands out: next to it, either the inverted inside or the
    // untouched outside has to differ. A solid block has nothing to compare,
    // so the matching pixels alone keep deciding there.
    bool outlineVisible(const DesktopCursorPatch& patch,RECT clip,RECT bounds,int h) const {
        auto black=static_cast<const DWORD*>(pixels),white=black+size_t(dibSize.cx)*h;
        enum {Opaque,Clear,Mixed};
        DWORD color=0;
        auto kind=[&](int x,int y){
            size_t i=size_t(y-bounds.top)*dibSize.cx+x-bounds.left;
            DWORD dark=black[i]&0xffffff,light=white[i]&0xffffff;
            return dark==light?Opaque:dark==0&&light==0xffffff?Clear:Mixed;
        };
        bool any=false,mixed=false,solid=true;
        for(int y=clip.top;y<clip.bottom;++y)for(int x=clip.left;x<clip.right;++x){
            auto k=kind(x,y);
            if(k==Mixed)mixed=true;
            if(k!=Opaque){solid=false;continue;}
            DWORD rgb=black[size_t(y-bounds.top)*dibSize.cx+x-bounds.left]&0xffffff;
            if(any&&rgb!=color)return true;
            color=rgb;any=true;
        }
        if(!any||solid)return true;
        int distinct=0,hidden=0;bool uniform=true;
        for(int y=clip.top;y<clip.bottom;++y)for(int x=clip.left;x<clip.right;++x){
            if(kind(x,y)!=Opaque){uniform=uniform&&patch.matches(x,y,color);continue;}
            bool inside=!mixed,outside=false,differs=false;
            for(int v=max(clip.top,y-1);v<min(clip.bottom,y+2);++v)for(int u=max(clip.left,x-1);u<min(clip.right,x+2);++u){
                auto k=kind(u,v);
                if(k==Opaque)continue;
                (k==Clear?outside:inside)=true;
                differs=differs||!patch.matches(u,v,color);
            }
            if(inside&&outside)++(differs?distinct:hidden);
        }
        return distinct+hidden?distinct>hidden:!uniform;
    }

    template<class ReadPatch>
    DesktopCursorInk locate(RECT monitor,const CURSORINFO& cursor,ReadPatch& readPatch,bool verify){
        bool owner=!verify&&PtInRect(&monitor,cursor.ptScreenPos)!=FALSE;
        RECT bounds{},clip{};
        if(!CursorFrameClock::bounds(cursor.hCursor,cursor.ptScreenPos,false,bounds))
            return owner?DesktopCursorInk{monitor}:DesktopCursorInk{};
        if(!IntersectRect(&clip,&monitor,&bounds))return {};
        int w=bounds.right-bounds.left,h=bounds.bottom-bounds.top;
        DWORD rate=0,steps=1;
        auto info=CursorFrameClock::frameInfo();
        HCURSOR first=info?info(cursor.hCursor,0,0,&rate,&steps):nullptr;
        if(!first||steps<1)steps=1;
        if(steps>4096)return verify?DesktopCursorInk{}:DesktopCursorInk{clip};
        if(owner&&cachedHandle==cursor.hCursor&&cachedFirst==first&&cachedSteps==steps&&cachedSize.cx==w&&cachedSize.cy==h){
            auto placed=cachedShape;
            if(placed.mask)placed.area=bounds;
            return placed;
        }

        // For an adjacent output, even the same icon can be present in one
        // desktop and absent from the next. Compare its opaque pixels afresh.
        auto patch=owner?DesktopCursorPatch{}:readPatch(clip);
        if(verify&&!patch.pixels)return {};
        RECT raster=owner?bounds:clip;
        int stride=raster.right-raster.left;
        auto mask=std::make_shared<std::vector<unsigned char>>(size_t(stride)*(raster.bottom-raster.top));
        bool found=false;
        prepareCursorSurface(w,2*h);
        auto black=static_cast<DWORD*>(pixels),white=black+size_t(dibSize.cx)*h;
        for(DWORD step=0;step<steps;++step){
            if(!rasterize(cursor.hCursor,w,h,step))return verify?DesktopCursorInk{}:DesktopCursorInk{clip};
            bool matches=true,checked=false;
            for(int y=clip.top;patch.pixels&&matches&&y<clip.bottom;++y)for(int x=clip.left;x<clip.right;++x){
                size_t i=size_t(y-bounds.top)*dibSize.cx+x-bounds.left;
                DWORD dark=black[i]&0xffffff;
                if(dark!=(white[i]&0xffffff))continue;
                checked=true;
                if(!patch.matches(x,y,dark)){matches=false;break;}
            }
            if(!matches||(verify&&!checked))continue;
            if(checked&&!outlineVisible(patch,clip,bounds,h))continue;
            for(int y=raster.top;y<raster.bottom;++y)for(int x=raster.left;x<raster.right;++x){
                size_t i=size_t(y-bounds.top)*dibSize.cx+x-bounds.left;
                if((black[i]&0xffffff)!=0||(white[i]&0xffffff)!=0xffffff){
                    (*mask)[size_t(y-raster.top)*stride+x-raster.left]=1;found=true;
                }
            }
        }
        DesktopCursorInk observed=found?DesktopCursorInk{raster,mask}:DesktopCursorInk{};
        if(owner){
            cachedHandle=cursor.hCursor;cachedFirst=first;cachedSteps=steps;cachedSize={w,h};cachedShape=observed;
        }
        return observed;
    }
};
