#pragma once
#include <windows.h>
#include <string>
// One host-owned request is shared by queued and sent control messages. Claiming
// it atomically prevents a delayed queued message from starting a second worker.
struct GameControlRequest { DWORD magic,action; ULONG_PTR window; volatile LONG claimed; };
inline std::wstring GameWorkerName(DWORD pid,DWORD token){return L"Local\\SnapRec.ControlWorker."+std::to_wstring(pid)+L"."+std::to_wstring(token);}
inline HWND ReadGameWorkerWindow(DWORD token){
    HANDLE map=OpenFileMappingW(FILE_MAP_READ,FALSE,GameWorkerName(GetCurrentProcessId(),token).c_str());if(!map)return nullptr;
    auto data=static_cast<const GameControlRequest*>(MapViewOfFile(map,FILE_MAP_READ,0,0,sizeof(GameControlRequest)));
    HWND window=data&&data->magic==0x32435453&&(data->action==8||data->action==1)?reinterpret_cast<HWND>(data->window):nullptr;
    if(data)UnmapViewOfFile(data);CloseHandle(map);return window;
}
inline std::wstring GameControlName(DWORD pid,HWND window,DWORD token){
    wchar_t name[180];swprintf_s(name,L"Local\\SnapRec.Control2.%lu.%016llX.%08lX",pid,
        static_cast<unsigned long long>(reinterpret_cast<ULONG_PTR>(window)),token);return name;
}
inline bool ClaimGameControl(HWND window,LPARAM token,DWORD& action){
    HANDLE map=OpenFileMappingW(FILE_MAP_ALL_ACCESS,FALSE,GameControlName(GetCurrentProcessId(),window,static_cast<DWORD>(token)).c_str());
    if(!map)return false;
    auto data=static_cast<GameControlRequest*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,sizeof(GameControlRequest)));
    bool valid=data&&data->magic==0x32435453&&data->window==reinterpret_cast<ULONG_PTR>(window);
    bool claimed=valid&&InterlockedCompareExchange(&data->claimed,1,0)==0;
    if(claimed)action=data->action;
    if(data)UnmapViewOfFile(data);CloseHandle(map);return claimed;
}
inline bool GameControlAlive(HWND window,DWORD token){
    HANDLE map=OpenFileMappingW(FILE_MAP_READ,FALSE,GameControlName(GetCurrentProcessId(),window,token).c_str());if(!map)return false;
    auto data=static_cast<const GameControlRequest*>(MapViewOfFile(map,FILE_MAP_READ,0,0,sizeof(GameControlRequest)));
    bool valid=data&&data->magic==0x32435453&&data->window==reinterpret_cast<ULONG_PTR>(window)&&(data->action==8||data->action==1);
    if(data)UnmapViewOfFile(data);CloseHandle(map);return valid;
}
