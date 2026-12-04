#pragma once
#include <windows.h>
inline bool DrawCoversMonitor(const RECT& window,const RECT& monitor){
    return window.left<=monitor.left+2&&window.top<=monitor.top+2&&window.right>=monitor.right-2&&window.bottom>=monitor.bottom-2;
}
// DirectDraw compatibility layers can expose a native 640x480 primary while
// the fullscreen HWND covers a scaled desktop. These are different spaces.
inline RECT DrawPrimaryRegion(UINT width,UINT height,RECT client,POINT origin,RECT window,RECT monitor){
    bool fullscreen=DrawCoversMonitor(window,monitor);
    if(fullscreen||(width==static_cast<UINT>(client.right)&&height==static_cast<UINT>(client.bottom)))return {0,0,static_cast<LONG>(width),static_cast<LONG>(height)};
    RECT region{origin.x,origin.y,origin.x+client.right,origin.y+client.bottom};
    bool outside=region.left<0||region.top<0||region.right>static_cast<LONG>(width)||region.bottom>static_cast<LONG>(height);
    if(outside&&width==static_cast<UINT>(monitor.right-monitor.left)&&height==static_cast<UINT>(monitor.bottom-monitor.top))OffsetRect(&region,-monitor.left,-monitor.top);
    return region;
}

inline RECT DrawPrimaryContent(UINT width,UINT height,RECT client,const RECT& window,const RECT& monitor){
    // The primary's origin matches the capture origin only when the client
    // starts at the origin of the fullscreen monitor.
    if(DrawCoversMonitor(window,monitor)&&client.left==monitor.left&&client.top==monitor.top&&
        width>0&&height>0&&width<=static_cast<UINT>(client.right-client.left)&&height<=static_cast<UINT>(client.bottom-client.top))
        return {client.left,client.top,client.left+static_cast<LONG>(width),client.top+static_cast<LONG>(height)};
    return client;
}
