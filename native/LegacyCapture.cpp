#include "LegacyCapture.h"
#include "BgraCaptureCopy.h"
#include <set>
#include <tlhelp32.h>
#include <commctrl.h>
#include "detours/detours.h"
#include "LegacyAddresses.h"
#include "GameControlRequest.h"
#include "HookSafety.h"
namespace legacy {
std::recursive_mutex& gate=*new std::recursive_mutex;
thread_local bool presenting=false;
std::map<void**,void*>& originals=*new std::map<void**,void*>;
std::map<void*,void*>& codeOriginals=*new std::map<void*,void*>;
auto& codeSnapshot=*new std::shared_ptr<const std::map<void*,void*>>(std::make_shared<const std::map<void*,void*>>());
void* CodeOriginal(void* entry){auto snapshot=std::atomic_load(&codeSnapshot);auto found=snapshot->find(entry);return found==snapshot->end()?nullptr:found->second;}
bool PatchCode(void* object,unsigned slot,void* callback){
    Stage(L"hook-enter");
    void* entry=(*reinterpret_cast<void***>(object))[slot];
    Stage(L"hook-table");
    return PatchAddress(entry,callback);
}
struct PatchThreads {
    HANDLE handles[1024]{};unsigned count{};
    ~PatchThreads(){for(unsigned i=0;i<count;++i)CloseHandle(handles[i]);}
    bool Enlist(){
        HANDLE snapshot=CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD,0);if(snapshot==INVALID_HANDLE_VALUE)return false;
        THREADENTRY32 thread{};thread.dwSize=sizeof(thread);bool ok=true;
        if(Thread32First(snapshot,&thread))do{
            if(thread.th32OwnerProcessID!=GetCurrentProcessId()||thread.th32ThreadID==GetCurrentThreadId())continue;
            if(count==1024){ok=false;break;}
            HANDLE handle=OpenThread(THREAD_SUSPEND_RESUME|THREAD_GET_CONTEXT|THREAD_SET_CONTEXT|THREAD_QUERY_INFORMATION,FALSE,thread.th32ThreadID);
            if(!handle){if(GetLastError()==ERROR_INVALID_PARAMETER)continue;ok=false;break;}
            handles[count++]=handle;if(DetourUpdateThread(handle)!=NO_ERROR){ok=false;break;}
        }while(Thread32Next(snapshot,&thread));
        else ok=false;
        CloseHandle(snapshot);return ok;
    }
};
bool PatchAddress(void* entry,void* callback){
    if(!HookProcessAllowed(GetCurrentProcess()))return false;
    if(codeOriginals.count(entry))return true;
    Stage(L"hook-found");
    auto item=codeOriginals.emplace(entry,entry).first;
    Stage(L"hook-allocated");
    if(DetourTransactionBegin()!=NO_ERROR){codeOriginals.erase(item);return false;}
    Stage(L"hook-transaction");
    bool ready=DetourUpdateThread(GetCurrentThread())==NO_ERROR;
    PDETOUR_TRAMPOLINE trampoline{};auto previous=std::atomic_load(&codeSnapshot);
    if(ready)ready=DetourAttachEx(&item->second,callback,&trampoline,nullptr,nullptr)==NO_ERROR;
    if(ready){auto next=std::make_shared<std::map<void*,void*>>(codeOriginals);(*next)[entry]=reinterpret_cast<void*>(trampoline);std::atomic_store(&codeSnapshot,std::shared_ptr<const std::map<void*,void*>>(next));}
    Stage(L"hook-attached");
    // Do allocations above before suspending other threads. Enlist threads so
    // Detours can adjust instruction pointers while committing runtime patches.
    PatchThreads threads;if(ready)ready=threads.Enlist();
    LONG result;if(ready)result=DetourTransactionCommit();else{DetourTransactionAbort();result=ERROR_INVALID_OPERATION;}
    Stage(L"hook-committed");
    if(result!=NO_ERROR){std::atomic_store(&codeSnapshot,previous);codeOriginals.erase(item);return false;}return true;
}
std::set<HWND>& active=*new std::set<HWND>;
void* PreparedAddress(DWORD kind,DWORD slot){
    HANDLE map=OpenFileMappingW(FILE_MAP_READ,FALSE,LegacyAddressName(GetCurrentProcessId()).c_str());if(!map)return nullptr;
    auto table=static_cast<const LegacyAddressTable*>(MapViewOfFile(map,FILE_MAP_READ,0,0,sizeof(LegacyAddressTable)));void* result=nullptr;
    if(table&&table->magic==0x41475253&&table->count<=64)for(DWORD i=0;i<table->count;++i){const auto& entry=table->entries[i];
        if(entry.kind!=kind||entry.slot!=slot||!wmemchr(entry.module,0,32))continue;
        HMODULE module=GetModuleHandleW(entry.module);if(!module)continue;auto base=reinterpret_cast<unsigned char*>(module);
        auto dos=reinterpret_cast<const IMAGE_DOS_HEADER*>(base);if(dos->e_magic!=IMAGE_DOS_SIGNATURE)continue;
        auto nt=reinterpret_cast<const IMAGE_NT_HEADERS*>(base+dos->e_lfanew);
        if(nt->FileHeader.TimeDateStamp!=entry.stamp||nt->OptionalHeader.SizeOfImage!=entry.imageBytes||entry.rva>=entry.imageBytes)continue;
        void* address=base+entry.rva;MEMORY_BASIC_INFORMATION memory{};
        if(VirtualQuery(address,&memory,sizeof(memory))&&memory.State==MEM_COMMIT&&
            (memory.Protect&(PAGE_EXECUTE|PAGE_EXECUTE_READ|PAGE_EXECUTE_READWRITE|PAGE_EXECUTE_WRITECOPY)))result=address;
        if(result)break;
    }
    if(table)UnmapViewOfFile(table);CloseHandle(map);return result;
}
void Stage(const wchar_t* stage){wchar_t name[160];swprintf_s(name,L"Local\\SnapRec.Legacy.Stage.%lu.%ls",GetCurrentProcessId(),stage);
    HANDLE event=OpenEventW(EVENT_MODIFY_STATE,FALSE,name);if(event){SetEvent(event);CloseHandle(event);}}
std::wstring Channel(HWND w) {
    wchar_t name[100]; swprintf_s(name,L"Local\\SnapRec.D3D12.%lu.%016llX",GetCurrentProcessId(),
        static_cast<unsigned long long>(reinterpret_cast<uintptr_t>(w))); return name;
}
bool Requested(HWND window) {
    if(!active.count(window))return false;
    HANDLE event=OpenEventW(SYNCHRONIZE,FALSE,(Channel(window)+L".request").c_str());
    if(!event)return false;
    bool requested=WaitForSingleObject(event,0)==WAIT_OBJECT_0; CloseHandle(event); return requested;
}
std::wstring HdrChannel(HWND window){wchar_t name[120];swprintf_s(name,L"Local\\SnapRec.GameHdr2.%lu.%016llX",GetCurrentProcessId(),static_cast<unsigned long long>(reinterpret_cast<uintptr_t>(window)));return name;}
bool RequestedHdr(HWND window){
    if(!active.count(window))return false;
    HANDLE event=OpenEventW(SYNCHRONIZE,FALSE,(HdrChannel(window)+L".request").c_str());if(!event)return false;
    bool requested=WaitForSingleObject(event,0)==WAIT_OBJECT_0;CloseHandle(event);return requested;
}
HWND RequestedWindow(HWND preferred){
    if(preferred){for(auto window:active)if((window==preferred||GetAncestor(preferred,GA_ROOT)==window)&&Requested(window))return window;return nullptr;}
    for(auto window:active)if(Requested(window))return window;
    return nullptr;
}
HWND RequestedDirectDrawWindow(HWND clipperWindow){
    if(auto exact=RequestedWindow(clipperWindow))return exact;
    // Compatibility layers can attach the clipper to an owned popup or to its
    // owner. Match that window family only, and never guess between requests.
    if(!clipperWindow)return nullptr;
    DWORD pid=0;
    GetWindowThreadProcessId(clipperWindow,&pid);
    if(pid!=GetCurrentProcessId())return nullptr;
    HWND owner=GetAncestor(clipperWindow,GA_ROOTOWNER),match=nullptr;
    if(!owner)return nullptr;
    for(HWND window:active){
        if(GetAncestor(window,GA_ROOTOWNER)!=owner||!Requested(window))continue;
        if(match)return nullptr;
        match=window;
    }
    return match;
}
Output::~Output() {
    if(data)UnmapViewOfFile(data);
    if(map)CloseHandle(map); if(mutex)CloseHandle(mutex); if(ready)CloseHandle(ready);
}
bool Output::Open(HWND hwnd,UINT w,UINT h) {
    uint64_t size=uint64_t(w)*h*4+sizeof(FrameHeader)+sdrframe::TimingBytes;
    if(w<16||h<16||w>16384||h>16384||((w|h)&1)||size>512ull*1024*1024)return false;
    window=hwnd; width=w; height=h; auto name=Channel(hwnd);
    map=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,static_cast<DWORD>(size),name.c_str());
    if(!map||GetLastError()==ERROR_ALREADY_EXISTS)return false;
    mutex=CreateMutexW(nullptr,FALSE,(name+L".lock").c_str());
    ready=CreateEventW(nullptr,FALSE,FALSE,(name+L".ready").c_str());
    data=static_cast<FrameHeader*>(MapViewOfFile(map,FILE_MAP_ALL_ACCESS,0,0,static_cast<SIZE_T>(size)));
    if(!data||!mutex||!ready)return false;
    // Magic is committed by the first real frame; opening a zero-filled channel
    // is not proof of a successful hook.
    *data={0,w,h,0,0,0x100000000ull}; return true;
}
void Output::Invalidate(unsigned reason) { if(data)InterlockedExchange(reinterpret_cast<LONG*>(&data->reserved),static_cast<LONG>(reason)); }
void Output::Publish(const void* pixels,int pitch,bool rgba,int bits,bool original,std::int64_t capturedAt) {
    if(!data||!pixels||pitch<=0||pitch<static_cast<int>(width*((bits==15||bits==16)?2:4)))return;
    if(!capturedAt)capturedAt=sdrframe::Now();
    DWORD result=WaitForSingleObject(mutex,2);
    if(result!=WAIT_OBJECT_0&&result!=WAIT_ABANDONED)return;
    auto dst=reinterpret_cast<unsigned char*>(data+1);
    for(UINT y=0;y<height;++y) {
        auto src=static_cast<const unsigned char*>(pixels)+static_cast<size_t>(y)*pitch;
        auto row=dst+static_cast<size_t>(y)*width*4;
        if(bits==30||bits==31) {
            // SDR R10G10B10A2 is packed little-endian R:G:B:A = 10:10:10:2.
            // The SDR transport is BGRA8; round each channel, preserve opacity.
            for(UINT x=0;x<width;++x){uint32_t p=reinterpret_cast<const uint32_t*>(src)[x];
                unsigned r=bits==31?(p>>20)&1023:p&1023,b=bits==31?p&1023:(p>>20)&1023;
                row[x*4]=static_cast<unsigned char>((b*255+511)/1023);
                row[x*4+1]=static_cast<unsigned char>((((p>>10)&1023)*255+511)/1023);
                row[x*4+2]=static_cast<unsigned char>((r*255+511)/1023);row[x*4+3]=255;}
        }else if(bits==32) {
            if(rgba)sdrframe::CopyBgraRow<true,true>(row,src,width);
            else sdrframe::CopyBgraRow<false,true>(row,src,width);
        } else for(UINT x=0;x<width;++x) {
            unsigned p=reinterpret_cast<const uint16_t*>(src)[x];
            unsigned r=bits==16?(p>>11)&31:(p>>10)&31,g=bits==16?(p>>5)&63:(p>>5)&31,b=p&31;
            row[x*4]=static_cast<unsigned char>(b*255/31);
            row[x*4+1]=static_cast<unsigned char>(g*255/(bits==16?63:31));
            row[x*4+2]=static_cast<unsigned char>(r*255/31);row[x*4+3]=255;
        }
    }
    data->reserved2=(data->reserved2&~0x800000000ull)|(original?0x800000000ull:0);
    if(data->reserved2&0x200000000ull)data->reserved2=(data->reserved2&~0x7ffffffeull)|drawStretch;
    sdrframe::WriteTimestamp(dst,width,height,capturedAt);
    if(data->reserved2!=1)data->reserved2|=sdrframe::Timed;
    ++data->sequence; MemoryBarrier(); data->magic=0x31435253;
    TracePublication(*this,dst);
    ReleaseMutex(mutex); SetEvent(ready); RecordDxgiPublish();
}
DWORD Start(HWND window,int api) {
    if(!HookProcessAllowed(GetCurrentProcess()))return 0;
    std::lock_guard<std::recursive_mutex> lock(gate);
    DWORD pid=0;GetWindowThreadProcessId(window,&pid);if(pid!=GetCurrentProcessId())return 0;
    // A warm producer is reused only after fresh-frame validation. An explicit
    // restart after that validation fails must release invalidated old resources.
    if(active.count(window)){StopHdrDx11(window);StopDxgi(window);Stop9(window);Stop8(window);StopDirectDraw(window);}
    HMODULE module{};
    if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<LPCWSTR>(&Start),&module))return 0;
    static bool installed11=false,installed10=false,installed9=false,installed8=false,installedDraw=false;
    bool installed=false;
    if(api==0){
        if(!installed11)installed11=InstallDxgi(11);
        if(!installed10)installed10=InstallDxgi(10);
        // Never probe a new graphics device in a running game. Compatibility
        // wrappers can change the movie/display state even for a tiny dummy device.
        if(GetModuleHandleW(L"d3d9.dll")&&!installed9)installed9=Install9(true);
        if(GetModuleHandleW(L"d3d8.dll")&&!installed8)installed8=Install8(true);
        if(GetModuleHandleW(L"ddraw.dll")&&!installedDraw)installedDraw=InstallDirectDraw(true);
        installed=installed11||installed10||installed9||installed8||installedDraw;
    }else if(api==LegacyHdrDx11Api){installed=InstallHdrDx11();}
    else if(api==7){if(!installedDraw)installedDraw=InstallDirectDraw(true);installed=installedDraw;}
    else if(api==8){if(!installed8)installed8=Install8(true);installed=installed8;}
    else installed=api>=10?InstallDxgi(api):Install9(true);
    if(installed)active.insert(window);
    return installed?1:0;
}
}
extern "C" __declspec(dllexport) DWORD WINAPI SnapRecStartLegacy(void* w){
    try{return legacy::Start(static_cast<HWND>(w),0);}catch(...){return 0;}}
extern "C" __declspec(dllexport) DWORD WINAPI SnapRecStart11(void* w){try{return legacy::Start(static_cast<HWND>(w),11);}catch(...){return 0;}}
extern "C" __declspec(dllexport) DWORD WINAPI SnapRecStart10(void* w){try{return legacy::Start(static_cast<HWND>(w),10);}catch(...){return 0;}}
extern "C" __declspec(dllexport) DWORD WINAPI SnapRecStart9(void* w){try{return legacy::Start(static_cast<HWND>(w),9);}catch(...){return 0;}}
extern "C" __declspec(dllexport) DWORD WINAPI SnapRecStart8(void* w){try{return legacy::Start(static_cast<HWND>(w),8);}catch(...){return 0;}}
extern "C" __declspec(dllexport) DWORD WINAPI SnapRecStop(void* w){
    try{std::lock_guard<std::recursive_mutex> lock(legacy::gate);auto hwnd=static_cast<HWND>(w);
        legacy::active.erase(hwnd);legacy::StopHdrDx11(hwnd);legacy::StopDxgi(hwnd);legacy::Stop9(hwnd);legacy::Stop8(hwnd);legacy::StopDirectDraw(hwnd);return 1;
    }catch(...){return 0;}
}
struct LegacyControlTask { HWND window;bool start;int api; };
static LRESULT CALLBACK LegacyWindowProc(HWND window,UINT message,WPARAM w,LPARAM l,UINT_PTR id,DWORD_PTR){
    // Release staging surfaces before the application destroys its D3D device.
    // A destroyed HWND cannot receive the later stop-control message.
    if(message==WM_DESTROY)SnapRecStop(window);
    if(message==WM_NCDESTROY)RemoveWindowSubclass(window,&LegacyWindowProc,id);
    return DefSubclassProc(window,message,w,l);
}
static DWORD WINAPI RunLegacyControl(void* parameter){
    legacy::Stage(L"worker");
    std::unique_ptr<LegacyControlTask> task(static_cast<LegacyControlTask*>(parameter));
    DWORD result=task->start?((task->api==7||task->api==LegacyHdrDx11Api)?legacy::Start(task->window,task->api):SnapRecStartLegacy(task->window)):SnapRecStop(task->window);
    auto name=legacy::Channel(task->window)+(result?L".ack":L".failed");
    HANDLE event=OpenEventW(EVENT_MODIFY_STATE,FALSE,name.c_str());if(event){SetEvent(event);CloseHandle(event);}
    return result;
}
extern "C" __declspec(dllexport) DWORD WINAPI SnapRecLegacyWorkerControl(void* parameter){
    if(!HookProcessAllowed(GetCurrentProcess()))return 0;
    DWORD token=static_cast<DWORD>(reinterpret_cast<ULONG_PTR>(parameter));HWND window=ReadGameWorkerWindow(token);DWORD pid=0;GetWindowThreadProcessId(window,&pid);
    if(pid!=GetCurrentProcessId())return 0;DWORD action=0;if(!ClaimGameControl(window,token,action)||(action!=8&&action!=1))return 0;
    legacy::Stage(L"worker");HMODULE pinned{};
    if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,reinterpret_cast<LPCWSTR>(&SnapRecLegacyWorkerControl),&pinned))return 0;
    DWORD result=0;
    try{std::lock_guard<std::recursive_mutex> lock(legacy::gate);
        // Never create a rendering device or subclass a different UI thread.
        // Only attach addresses prepared and validated against this runtime.
        if(GameControlAlive(window,token)){bool installed=legacy::InstallPreparedDirectDrawOnly(); if(action==1){if(GetModuleHandleW(L"d3d11.dll"))installed=legacy::InstallDxgi(11)||installed;if(GetModuleHandleW(L"d3d10.dll")||GetModuleHandleW(L"d3d10_1.dll"))installed=legacy::InstallDxgi(10)||installed;}if(installed){legacy::active.insert(window);result=1;}}
    }catch(...){}
    if(GameControlAlive(window,token)){auto name=legacy::Channel(window)+(result?L".ack":L".failed");HANDLE event=OpenEventW(EVENT_MODIFY_STATE,FALSE,name.c_str());if(event){SetEvent(event);CloseHandle(event);}}
    return result;
}
static void DispatchLegacyControl(HWND window,LPARAM token){
    DWORD pid=0;GetWindowThreadProcessId(window,&pid);if(pid!=GetCurrentProcessId())return;
    DWORD action=0;if(!ClaimGameControl(window,token,action))return;
    legacy::Stage(L"callback");
    if(action)SetWindowSubclass(window,&LegacyWindowProc,reinterpret_cast<UINT_PTR>(&LegacyWindowProc),0);
    else RemoveWindowSubclass(window,&LegacyWindowProc,reinterpret_cast<UINT_PTR>(&LegacyWindowProc));
    HMODULE pinned{};
    if(GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_PIN,
        reinterpret_cast<LPCWSTR>(&RunLegacyControl),&pinned)){
        auto task=new(std::nothrow) LegacyControlTask{window,action!=0,action==8?7:action==1+LegacyHdrDx11Api?LegacyHdrDx11Api:0};
        // DirectDraw device preparation stays on its owner thread as before.
        if(task&&task->api==7){RunLegacyControl(task);return;}
        if(task){HANDLE thread=CreateThread(nullptr,0,&RunLegacyControl,task,0,nullptr);
            if(thread){CloseHandle(thread);return;}delete task;}
    }
    HANDLE failed=OpenEventW(EVENT_MODIFY_STATE,FALSE,(legacy::Channel(window)+L".failed").c_str());
    if(failed){SetEvent(failed);CloseHandle(failed);}
}
extern "C" __declspec(dllexport) LRESULT CALLBACK SnapRecLegacyMessageHook(int code,WPARAM w,LPARAM l){
    if(code>=0&&w==PM_REMOVE){
        auto message=reinterpret_cast<MSG*>(l);
        static UINT control=RegisterWindowMessageW(L"SnapRec.LegacyCapture.Control.2");
        if(message&&message->message==control){
            DispatchLegacyControl(reinterpret_cast<HWND>(message->wParam),message->lParam);
            message->message=WM_NULL;message->wParam=0;message->lParam=0;
        }
    }
    return CallNextHookEx(nullptr,code,w,l);
}
extern "C" __declspec(dllexport) LRESULT CALLBACK SnapRecLegacySentHook(int code,WPARAM w,LPARAM l){
    if(code>=0){
        auto message=reinterpret_cast<CWPSTRUCT*>(l);
        static UINT control=RegisterWindowMessageW(L"SnapRec.LegacyCapture.Control.2");
        if(message&&message->message==control&&message->hwnd==reinterpret_cast<HWND>(message->wParam))
            DispatchLegacyControl(message->hwnd,message->lParam);
    }
    return CallNextHookEx(nullptr,code,w,l);
}
