#pragma once
// Map the RECT in one call so Windows normalizes mirrored client coordinates.
// A successful mapping can have zero displacement, or an empty client.
inline bool PhysicalClientRect(HWND window, RECT* rect){
    if(!GetClientRect(window,rect))return false;
    SetLastError(ERROR_SUCCESS);
    return MapWindowPoints(window,nullptr,reinterpret_cast<POINT*>(rect),2)!=0||GetLastError()==ERROR_SUCCESS;
}
