#include "LegacyCapture.h"
namespace legacy {
thread_local PublicationContext publication;
struct PublicationRecord {volatile LONG64 serial;UINT64 ticks,window,source;UINT api,operation;UINT64 flags;UINT format,rgb,pink,samples,width,height;UINT64 frame;};
static_assert(sizeof(PublicationRecord)==80);
struct PublicationTrace {UINT64 magic,recordBytes,capacity;volatile LONG64 serial;PublicationRecord records[128];};
static_assert(offsetof(PublicationTrace,records)==32);
static HANDLE traceMap{};static PublicationTrace* trace{};
void TracePublication(const Output& output,const unsigned char* pixels,UINT width,UINT height){
    static auto& traceGate=*new std::mutex;
    std::lock_guard<std::mutex> lock(traceGate);
    if(!width)width=output.width;if(!height)height=output.height;
    if(!pixels||!width||!height)return;
    if(!trace){wchar_t name[120];swprintf_s(name,L"Local\\SnapRec.PublicationTrace.%lu",GetCurrentProcessId());traceMap=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(PublicationTrace),name);
        if(traceMap)trace=static_cast<PublicationTrace*>(MapViewOfFile(traceMap,FILE_MAP_ALL_ACCESS,0,0,sizeof(PublicationTrace)));if(!trace)return;trace->magic=0x3152545353ull;trace->recordBytes=80;trace->capacity=128;}
    LONG64 serial=InterlockedIncrement64(&trace->serial);auto& record=trace->records[(serial-1)%128];InterlockedExchange64(&record.serial,0);
    record.ticks=GetTickCount64();record.window=reinterpret_cast<UINT64>(output.window);record.source=publication.source;record.api=publication.api;record.operation=publication.operation;record.flags=publication.flags;record.format=publication.format;
    record.width=width;record.height=height;record.frame=output.data?output.data->sequence:0;
    record.rgb=(UINT(pixels[2])<<16)|(UINT(pixels[1])<<8)|pixels[0];record.pink=0;record.samples=81;
    for(UINT y=1;y<=9;y++)for(UINT x=1;x<=9;x++){auto p=pixels+(static_cast<size_t>(height*y/10)*width+width*x/10)*4;if(p[2]>=250&&p[1]<=5&&p[0]>=250)++record.pink;}
    InterlockedExchange64(&record.serial,serial);
}
}
