#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <string>
#include <cstdio>
#include <memory>
#include <algorithm>
#include "LegacyAddressProvider.h"
#include "GameControlRequest.h"
#include "LegacyWorkerHost.h"
#include "HookSafety.h"
// A same-bitness Windows message hook loads the capture library on the target's
// message thread. Unresponsive legacy DirectDraw targets can instead start a
// prepared-only exported worker; modern capture paths keep message delivery.
int wmain(int argc,wchar_t** argv){
    if(argc==2&&!wcscmp(argv[1],L"prepare")){try{LegacyAddressProvider prepared(GetCurrentProcessId());return prepared.table&&prepared.table->count?0:7;}catch(...){return 7;}}
    if(argc==2&&!wcscmp(argv[1],L"flush-cache")){try{return LegacyAddressProvider::FlushCache()?0:7;}catch(...){return 7;}}
    if(argc!=5&&argc!=6&&argc!=7)return 2;
    int api=argc>=6?_wtoi(argv[5]):0;if(api!=0&&api!=7&&api!=LegacyHdrDx11Api&&api!=12)return 2;
    DWORD timeout=argc==7?static_cast<DWORD>(std::clamp(_wtoi(argv[6]),1,8000)):8000;
    ULONGLONG deadline=GetTickCount64()+timeout;
    auto remaining=[&](){ULONGLONG now=GetTickCount64();return now<deadline?static_cast<DWORD>(deadline-now):0u;};
    bool start=!wcscmp(argv[1],L"start");DWORD pid=wcstoul(argv[2],nullptr,10);
    HWND window=reinterpret_cast<HWND>(static_cast<uintptr_t>(_wcstoui64(argv[3],nullptr,16)));
    DWORD owner=0,thread=GetWindowThreadProcessId(window,&owner);if(owner!=pid||!thread)return 3;
    if(start){HANDLE target=OpenProcess(PROCESS_QUERY_INFORMATION,FALSE,pid);bool allowed=target&&HookProcessAllowed(target);DWORD error=GetLastError();if(target)CloseHandle(target);if(!allowed){fwprintf(stderr,L"DirectX hook rejected by target protection (Win32 %lu).\n",error);return 8;}}
    HMODULE library=LoadLibraryW(argv[4]);if(!library)return 4;
    bool preparedWorkerAllowed=start&&(api==7||(api==0&&WorkerRemoteModule(pid,L"ddraw.dll")));
    std::unique_ptr<LegacyAddressProvider> addresses;
    if(start&&api!=12)addresses=std::make_unique<LegacyAddressProvider>(pid,api==7);
    auto callback=reinterpret_cast<HOOKPROC>(GetProcAddress(library,api==12?"SnapRecD3D12ControlHook":"SnapRecLegacyMessageHook"));
    wchar_t channel[120];swprintf_s(channel,L"Local\\SnapRec.D3D12.%lu.%016llX",pid,
        static_cast<unsigned long long>(reinterpret_cast<uintptr_t>(window)));
    HANDLE events[2]{CreateEventW(nullptr,FALSE,FALSE,(std::wstring(channel)+L".ack").c_str()),
        CreateEventW(nullptr,FALSE,FALSE,(std::wstring(channel)+L".failed").c_str())};
    const wchar_t* stages[]{L"callback",L"worker",L"8-start",L"8-api",L"8-device",L"8-patch",L"hook-enter",L"hook-allocated",L"hook-transaction",L"hook-attached",L"hook-committed",L"hook-table",L"hook-found"};HANDLE markers[13]{};
    for(unsigned i=0;i<13;++i){wchar_t name[160];swprintf_s(name,L"Local\\SnapRec.Legacy.Stage.%lu.%ls",pid,stages[i]);
        markers[i]=CreateEventW(nullptr,TRUE,FALSE,name);if(markers[i])ResetEvent(markers[i]);}
    HHOOK hook=callback?SetWindowsHookExW(WH_GETMESSAGE,callback,library,thread):nullptr;
    HHOOK sentHook=nullptr;HANDLE controlMap=nullptr;GameControlRequest* controlData=nullptr;HANDLE workerMailbox=nullptr,remoteWorker=nullptr;WorkerAttempt workerStatus;
    DWORD token=GetTickCount()^GetCurrentProcessId();DWORD sentError=0;LRESULT sentResult=0;
    DWORD result=WAIT_FAILED;
    if(hook&&events[0]&&events[1]){
        ResetEvent(events[0]);ResetEvent(events[1]);
        UINT control=RegisterWindowMessageW(api==12?L"SnapRec.D3D12Capture.Control.1":L"SnapRec.LegacyCapture.Control.2");
        LPARAM command=start?(api==12?1:1+api):0;

        if(api!=12){
            do{if(controlMap)CloseHandle(controlMap);++token;
                controlMap=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(GameControlRequest),GameControlName(pid,window,token).c_str());
            }while(controlMap&&GetLastError()==ERROR_ALREADY_EXISTS);
            if(controlMap)controlData=static_cast<GameControlRequest*>(MapViewOfFile(controlMap,FILE_MAP_ALL_ACCESS,0,0,sizeof(GameControlRequest)));
            if(controlData){*controlData={0x32435453,static_cast<DWORD>(command),reinterpret_cast<ULONG_PTR>(window),0};MemoryBarrier();command=static_cast<LPARAM>(token);}
        }
        if((api==12||controlData)&&PostThreadMessageW(thread,control,reinterpret_cast<WPARAM>(window),command)){
            result=WaitForMultipleObjects(2,events,FALSE,api==12?remaining():(std::min<DWORD>)(remaining(),250));
            // Movie loops may filter out posted thread messages while still
            // dispatching sent window messages. Do not fall back after callback
            // entry: that indicates slow initialization rather than delivery loss.
            if(api!=12&&result==WAIT_TIMEOUT&&WaitForSingleObject(markers[0],0)!=WAIT_OBJECT_0){
                auto sent=reinterpret_cast<HOOKPROC>(GetProcAddress(library,"SnapRecLegacySentHook"));
                sentHook=sent?SetWindowsHookExW(WH_CALLWNDPROC,sent,library,thread):nullptr;
                if(sentHook){DWORD_PTR reply{};SetLastError(ERROR_SUCCESS);
                    sentResult=SendMessageTimeoutW(window,control,reinterpret_cast<WPARAM>(window),command,SMTO_ABORTIFHUNG|SMTO_BLOCK|SMTO_ERRORONEXIT,(std::min<DWORD>)(remaining(),1000),&reply);sentError=GetLastError();}
            }
            if(preparedWorkerAllowed&&result==WAIT_TIMEOUT&&controlData&&InterlockedCompareExchange(&controlData->claimed,0,0)==0&&remaining()>100){
                workerMailbox=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(GameControlRequest),GameWorkerName(pid,token).c_str());
                if(workerMailbox){auto mailbox=static_cast<GameControlRequest*>(MapViewOfFile(workerMailbox,FILE_MAP_ALL_ACCESS,0,0,sizeof(GameControlRequest)));
                    if(mailbox){*mailbox={0x32435453,controlData->action,reinterpret_cast<ULONG_PTR>(window),0};MemoryBarrier();UnmapViewOfFile(mailbox);remoteWorker=StartPreparedDrawWorker(pid,window,token,argv[4],library,deadline,workerStatus);}}
            }
            if(result==WAIT_TIMEOUT)result=WaitForMultipleObjects(2,events,FALSE,remaining());
        }
    }
    if(result!=WAIT_OBJECT_0)fwprintf(stderr,L"Game message hook %ls failed (result %lu, Win32 %lu).\n",
        start?L"start":L"stop",result,GetLastError());
    if(result!=WAIT_OBJECT_0&&api!=12)fwprintf(stderr,L"sent-hook=%u sent-result=%lld sent-error=%lu claimed=%ld\n",sentHook?1:0,static_cast<long long>(sentResult),sentError,controlData?controlData->claimed:-1);
    if(result!=WAIT_OBJECT_0&&preparedWorkerAllowed)fwprintf(stderr,L"worker-attempt=%u worker-loaded=%u worker-started=%u worker-error=%lu\n",workerStatus.attempted,workerStatus.loaded,workerStatus.started,workerStatus.error);
    if(result!=WAIT_OBJECT_0)for(unsigned i=0;i<13;++i)fwprintf(stderr,L"%ls=%u ",stages[i],markers[i]&&WaitForSingleObject(markers[i],0)==WAIT_OBJECT_0?1:0);
    if(result!=WAIT_OBJECT_0&&addresses){fwprintf(stderr,L"provider8=%08lX provider9=%08lX provider9Ex=%08lX count=%lu\n",addresses->error8,addresses->error9,addresses->error9Ex,addresses->table?addresses->table->count:0);
        if(addresses->table)for(DWORD i=0;i<addresses->table->count;++i){const auto& e=addresses->table->entries[i];fwprintf(stderr,L"%lu:%lu %ls +%lX stamp=%lX bytes=%lX\n",e.kind,e.slot,e.module,e.rva,e.stamp,e.imageBytes);}}
    for(auto marker:markers)if(marker)CloseHandle(marker);
    if(hook)UnhookWindowsHookEx(hook);
    if(sentHook)UnhookWindowsHookEx(sentHook);
    if(controlData)UnmapViewOfFile(controlData);if(controlMap)CloseHandle(controlMap);
    if(remoteWorker)CloseHandle(remoteWorker);if(workerMailbox)CloseHandle(workerMailbox);
    for(auto event:events)if(event)CloseHandle(event);
    FreeLibrary(library);return result==WAIT_OBJECT_0?0:6;
}
