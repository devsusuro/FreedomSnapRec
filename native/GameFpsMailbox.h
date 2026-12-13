#pragma once
#include <windows.h>
#include <string>
#include <vector>
#include <cstring>
namespace gamefps {
constexpr UINT HeaderBytes=128,MaxBytes=16*1024*1024;
struct Header {
    UINT magic,version,bytes;volatile LONG enabled;UINT owner,reserved;
    UINT64 sequence,tick,window;UINT width,height,left,top;UINT opacity;float x,y;
    volatile LONG status;volatile LONG64 drawn,lastDraw;volatile LONG error;UINT reserved2;UINT64 style;UINT effect,fullscreen;UINT64 reserved3;
};static_assert(sizeof(Header)==HeaderBytes);
struct Mailbox {
    HANDLE map{},mutex{};Header* header{};UINT64 nextOpen{},sequence{},generation{};UINT width{},height{},opacity{};float x{},y{};std::vector<unsigned char> pixels;
    ~Mailbox(){Close();}void Close(){if(header)UnmapViewOfFile(header);header=nullptr;if(map)CloseHandle(map);map=nullptr;if(mutex)CloseHandle(mutex);mutex=nullptr;sequence=0;}
    bool Read(HWND window){
        UINT64 now=GetTickCount64();
        if(!header){if(now<nextOpen)return false;nextOpen=now+200;
            wchar_t name[128];swprintf_s(name,L"Local\\SnapRec.GameFps.%lu.%016llX",GetCurrentProcessId(),static_cast<unsigned long long>(reinterpret_cast<uintptr_t>(window)));
            map=OpenFileMappingW(FILE_MAP_ALL_ACCESS,FALSE,name);if(!map)return false;
            header=static_cast<Header*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,HeaderBytes+MaxBytes));
            auto lock=std::wstring(name)+L".lock";mutex=OpenMutexW(SYNCHRONIZE|MUTEX_MODIFY_STATE,FALSE,lock.c_str());if(!header||!mutex){Close();return false;}++generation;}
        DWORD locked=WaitForSingleObject(mutex,0);if(locked!=WAIT_OBJECT_0&&locked!=WAIT_ABANDONED)return false;
        bool valid=header->magic==0x46505331&&header->version==1&&header->bytes==HeaderBytes&&header->enabled&&header->window==reinterpret_cast<UINT64>(window)&&header->tick<=now&&now-header->tick<2000&&
            header->width>0&&header->height>0&&header->width<=4096&&header->height<=4096&&UINT64(header->width)*header->height*4<=MaxBytes&&header->opacity<=100&&header->x>=0&&header->x<=1&&header->y>=0&&header->y<=1;
        try{if(valid){width=header->width;height=header->height;opacity=header->opacity;x=header->x;y=header->y;
            if(sequence!=header->sequence){pixels.resize(size_t(width)*height*4);memcpy(pixels.data(),reinterpret_cast<unsigned char*>(header)+HeaderBytes,pixels.size());sequence=header->sequence;}}}
        catch(...){ReleaseMutex(mutex);throw;}
        ReleaseMutex(mutex);if(!valid){Close();return false;}return !pixels.empty();
    }
    void Status(LONG value,HRESULT hr=S_OK){if(header){InterlockedExchange(&header->error,hr);InterlockedExchange(&header->status,value);}}
};

}
