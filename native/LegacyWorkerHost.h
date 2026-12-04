#pragma once
#include <windows.h>
#include <tlhelp32.h>
#include <string>
#include <algorithm>
#include "GameControlRequest.h"
inline HMODULE WorkerRemoteModule(DWORD pid,const wchar_t* name){
    HANDLE snapshot=CreateToolhelp32Snapshot(TH32CS_SNAPMODULE|TH32CS_SNAPMODULE32,pid);if(snapshot==INVALID_HANDLE_VALUE)return nullptr;
    MODULEENTRY32W item{};item.dwSize=sizeof(item);HMODULE result=nullptr;
    if(Module32FirstW(snapshot,&item))do{if(!_wcsicmp(item.szModule,name)){result=item.hModule;break;}}while(Module32NextW(snapshot,&item));
    CloseHandle(snapshot);return result;
}
inline bool WorkerImageMatches(HANDLE process,HMODULE remote,HMODULE local){
    IMAGE_DOS_HEADER dos{};SIZE_T read{};if(!ReadProcessMemory(process,remote,&dos,sizeof(dos),&read)||read!=sizeof(dos)||dos.e_magic!=IMAGE_DOS_SIGNATURE||dos.e_lfanew<0||dos.e_lfanew>1048576)return false;
    IMAGE_NT_HEADERS nt{};if(!ReadProcessMemory(process,reinterpret_cast<BYTE*>(remote)+dos.e_lfanew,&nt,sizeof(nt),&read)||read!=sizeof(nt))return false;
    auto localDos=reinterpret_cast<const IMAGE_DOS_HEADER*>(local);auto own=reinterpret_cast<const IMAGE_NT_HEADERS*>(reinterpret_cast<const BYTE*>(local)+localDos->e_lfanew);
    return nt.Signature==IMAGE_NT_SIGNATURE&&nt.FileHeader.Machine==own->FileHeader.Machine&&nt.FileHeader.TimeDateStamp==own->FileHeader.TimeDateStamp&&nt.OptionalHeader.SizeOfImage==own->OptionalHeader.SizeOfImage;
}
struct WorkerAttempt {bool attempted{},loaded{},started{};DWORD error{};};
// Same-bitness helper; only invoke an exported entry in the verified capture
// library. The target UI thread and rendering device are never manipulated.
inline HANDLE StartPreparedDrawWorker(DWORD pid,HWND,DWORD token,const wchar_t* path,HMODULE local,ULONGLONG deadline,WorkerAttempt& status){
    status.attempted=true;auto left=[&](){ULONGLONG now=GetTickCount64();return now<deadline?static_cast<DWORD>(deadline-now):0u;};
    HANDLE process=OpenProcess(PROCESS_CREATE_THREAD|PROCESS_QUERY_INFORMATION|PROCESS_VM_OPERATION|PROCESS_VM_WRITE|PROCESS_VM_READ,FALSE,pid);if(!process){status.error=GetLastError();return nullptr;}
    std::wstring file=path;auto slash=file.find_last_of(L"\\/");if(slash!=std::wstring::npos)file=file.substr(slash+1);
    HMODULE remote=WorkerRemoteModule(pid,file.c_str());
    if(!remote&&left()>100){
        auto loader=GetProcAddress(GetModuleHandleW(L"kernel32.dll"),"LoadLibraryW");HMODULE owner{};wchar_t ownerPath[MAX_PATH]{};
        if(loader&&GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(loader),&owner)&&GetModuleFileNameW(owner,ownerPath,MAX_PATH)){
            const wchar_t* base=wcsrchr(ownerPath,L'\\');HMODULE targetOwner=WorkerRemoteModule(pid,base?base+1:ownerPath);
            SIZE_T bytes=(wcslen(path)+1)*sizeof(wchar_t);void* argument=VirtualAllocEx(process,nullptr,bytes,MEM_COMMIT|MEM_RESERVE,PAGE_READWRITE);SIZE_T written{};
            if(argument&&targetOwner&&WriteProcessMemory(process,argument,path,bytes,&written)&&written==bytes){
                auto entry=reinterpret_cast<LPTHREAD_START_ROUTINE>(reinterpret_cast<BYTE*>(targetOwner)+(reinterpret_cast<BYTE*>(loader)-reinterpret_cast<BYTE*>(owner)));
                HANDLE load=CreateRemoteThread(process,nullptr,0,entry,argument,0,nullptr);
                if(load){DWORD wait=WaitForSingleObject(load,(std::min<DWORD>)(left(),800));if(wait==WAIT_OBJECT_0){VirtualFreeEx(process,argument,0,MEM_RELEASE);argument=nullptr;remote=WorkerRemoteModule(pid,file.c_str());}else{
                        // The loader still owns the path argument. Leave this
                        // small allocation valid until target process exit.
                        argument=nullptr;status.error=wait==WAIT_TIMEOUT?ERROR_TIMEOUT:GetLastError();}CloseHandle(load);}
                else status.error=GetLastError();
            }else status.error=GetLastError();
            if(argument)VirtualFreeEx(process,argument,0,MEM_RELEASE);
        }
    }
    status.loaded=remote!=nullptr;
    HANDLE worker=nullptr;
    if(remote&&left()>0&&WorkerImageMatches(process,remote,local)){
        auto ownEntry=GetProcAddress(local,"SnapRecLegacyWorkerControl");
        if(ownEntry){auto entry=reinterpret_cast<LPTHREAD_START_ROUTINE>(reinterpret_cast<BYTE*>(remote)+(reinterpret_cast<BYTE*>(ownEntry)-reinterpret_cast<BYTE*>(local)));
            worker=CreateRemoteThread(process,nullptr,0,entry,reinterpret_cast<void*>(static_cast<ULONG_PTR>(token)),0,nullptr);status.started=worker!=nullptr;if(!worker)status.error=GetLastError();}
    }else if(remote)status.error=ERROR_REVISION_MISMATCH;
    CloseHandle(process);return worker;
}
