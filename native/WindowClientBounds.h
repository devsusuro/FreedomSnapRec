#pragma once
// Keep this policy aligned with WindowCapture.TryClientBounds. Explorer draws
// its caption inside the Win32 client, unlike a conventional framed window.
inline bool CaptureClientBounds(HWND window,RECT* client,POINT* origin){
    if(!GetClientRect(window,client))return false;
    origin->x=client->left;origin->y=client->top;
    if(!ClientToScreen(window,origin))return false;
    int width=client->right-client->left,height=client->bottom-client->top;
    wchar_t name[32]{};GetClassNameW(window,name,32);
    if(lstrcmpW(name,L"CabinetWClass")==0||lstrcmpW(name,L"ExploreWClass")==0){
        TITLEBARINFO title{sizeof(title)};
        if(GetTitleBarInfo(window,&title)&&!(title.rgstate[0]&STATE_SYSTEM_INVISIBLE)&&title.rcTitleBar.bottom>title.rcTitleBar.top&&title.rcTitleBar.right>origin->x&&title.rcTitleBar.left<origin->x+width&&title.rcTitleBar.bottom>origin->y&&title.rcTitleBar.bottom<origin->y+height){
            height-=title.rcTitleBar.bottom-origin->y;origin->y=title.rcTitleBar.bottom;
        }
    }
    *client={0,0,width,height};return width>0&&height>0;
}
