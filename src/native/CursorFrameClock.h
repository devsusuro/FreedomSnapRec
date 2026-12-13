#pragma once
#include <windows.h>
#include <algorithm>
#include <vector>

// USER32 owns the returned images. The table holds only stage end times.
struct CursorFrameClock {
    using FrameInfo=HCURSOR (WINAPI*)(HCURSOR,DWORD,DWORD,DWORD*,DWORD*);
    HCURSOR cursor=nullptr,first=nullptr;
    DWORD firstRate=0;
    std::vector<unsigned long long> ends;

    static unsigned long long now(){
        LARGE_INTEGER ticks{},frequency{};
        QueryPerformanceCounter(&ticks);QueryPerformanceFrequency(&frequency);
        return ticks.QuadPart/frequency.QuadPart*60+ticks.QuadPart%frequency.QuadPart*60/frequency.QuadPart;
    }
    static FrameInfo frameInfo(){
        static const auto info=reinterpret_cast<FrameInfo>(GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetCursorFrameInfo"));
        return info;
    }
    HCURSOR image(HCURSOR handle,unsigned long long jiffy,bool& animated){
        const auto info=frameInfo();
        animated=false;
        if(!handle||!info)return handle;
        DWORD rate=0,count=0;
        auto initial=info(handle,0,0,&rate,&count);
        if(!initial||count<2||count>4096||rate==0)return handle;
        if(cursor!=handle||first!=initial||firstRate!=rate||ends.size()!=count){
            ends.clear();
            try{ends.reserve(count);}catch(const std::bad_alloc&){return initial;}
            ends.push_back(rate);
            for(DWORD i=1;i<count;++i){
                DWORD duration=0,steps=0;
                if(!info(handle,0,i,&duration,&steps)||steps!=count){ends.clear();return initial;}
                ends.push_back(ends.back()+(duration?duration:1));
            }
            cursor=handle;first=initial;firstRate=rate;
        }
        animated=true;
        DWORD step=static_cast<DWORD>(std::upper_bound(ends.begin(),ends.end(),jiffy%ends.back())-ends.begin());
        auto selected=step?info(handle,0,step,&rate,&count):initial;
        return selected?selected:initial;
    }

    static bool bounds(HCURSOR handle,POINT position,bool topLeft,RECT& rect){
        ICONINFO icon{};
        if(!GetIconInfo(handle,&icon))return false;
        BITMAP mask{};
        bool measured=GetObject(icon.hbmMask,sizeof(mask),&mask)!=0;
        if(!topLeft){position.x-=icon.xHotspot;position.y-=icon.yHotspot;}
        rect={position.x,position.y,position.x+mask.bmWidth,position.y+mask.bmHeight/(icon.hbmColor?1:2)};
        DeleteObject(icon.hbmColor);DeleteObject(icon.hbmMask);
        return measured&&!IsRectEmpty(&rect);
    }

    // Return the visible animated image so DXGI can redraw a stationary ANI
    // even when the desktop and pointer position generate no new frame.
    HCURSOR draw(HDC dc,const CURSORINFO& ci,const RECT& area,unsigned long long jiffy,bool topLeft=false){
        bool animated=false;
        auto selected=image(ci.hCursor,jiffy,animated);
        ICONINFO icon{};
        if(!GetIconInfo(selected,&icon))return nullptr;
        int x=ci.ptScreenPos.x-area.left,y=ci.ptScreenPos.y-area.top;
        if(!topLeft){x-=icon.xHotspot;y-=icon.yHotspot;}
        HCURSOR visible=nullptr;
        if(DrawIconEx(dc,x,y,selected,0,0,0,nullptr,DI_NORMAL)&&animated){
            BITMAP shape{};
            if(GetObject(icon.hbmMask,sizeof(shape),&shape)&&x<area.right-area.left&&y<area.bottom-area.top&&
                x+shape.bmWidth>0&&y+shape.bmHeight/(icon.hbmColor?1:2)>0)visible=selected;
        }
        DeleteObject(icon.hbmColor);DeleteObject(icon.hbmMask);
        return visible;
    }
};
