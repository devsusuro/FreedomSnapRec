#pragma once
#include "LegacyAddresses.h"
#include "D3D8Abi.h"
#include <d3d9.h>
#include <d3d11.h>
#include <d3d10_1.h>
#include <dxgi1_4.h>
#include <ddraw.h>
#include <wrl/client.h>
#include <filesystem>
#include <fstream>
#include <cstdio>
#include <cstring>

class AddressCacheLock {
    HANDLE mutex{};
    bool acquired{};
public:
    explicit AddressCacheLock(const std::wstring& name){
        mutex=CreateMutexW(nullptr,FALSE,name.c_str());
        if(mutex){DWORD result=WaitForSingleObject(mutex,500);acquired=result==WAIT_OBJECT_0||result==WAIT_ABANDONED;}
    }
    explicit operator bool()const{return acquired;}
    ~AddressCacheLock(){if(acquired)ReleaseMutex(mutex);if(mutex)CloseHandle(mutex);}
};

struct LegacyAddressProvider {
    HANDLE mapping{};LegacyAddressTable* table{};
    HRESULT error8=E_NOTIMPL,error9=E_NOTIMPL,error9Ex=E_NOTIMPL;
    static constexpr DWORD Magic=0x41475253;
    explicit LegacyAddressProvider(DWORD pid,bool cacheOnly=false){
        mapping=CreateFileMappingW(INVALID_HANDLE_VALUE,nullptr,PAGE_READWRITE,0,sizeof(LegacyAddressTable),LegacyAddressName(pid).c_str());
        if(!mapping)return;table=static_cast<LegacyAddressTable*>(MapViewOfFile(mapping,FILE_MAP_ALL_ACCESS,0,0,sizeof(LegacyAddressTable)));
        if(!table)return;*table={};
        LoadModules();
        LegacyAddressTable saved{};
        if(!ReadSession(saved))ReadCache(saved);
        Merge(*table,saved);
        if(cacheOnly){MemoryBarrier();table->magic=Magic;Remember(*table);return;}
        HWND window=CreateWindowW(L"STATIC",L"",WS_POPUP,0,0,16,16,nullptr,nullptr,nullptr,nullptr);if(!window)return;
#ifndef _WIN64
        if(!Has(8,15)||!Has(8,14))if(HMODULE dll=GetModuleHandleW(L"d3d8.dll")){
            auto create=reinterpret_cast<void*(WINAPI*)(UINT)>(GetProcAddress(dll,"Direct3DCreate8"));void* api=create?create(220):nullptr;void* device{};
            dx8::PresentParameters p{16,16,22,1,0,1,window,TRUE,FALSE,0,0,0,0};
            if(api)error8=dx8::Call(api,dx8::CreateDevice,UINT(0),int(1),window,DWORD(0x20),&p,&device);
            if(SUCCEEDED(error8)&&device){Add(device,8,15);Add(device,8,14);}
            dx8::Release(device);dx8::Release(api);
        }
#endif
        HMODULE dll=LoadLibraryW(L"d3d9.dll");
        if(dll){auto create=reinterpret_cast<IDirect3D9*(WINAPI*)(UINT)>(GetProcAddress(dll,"Direct3DCreate9"));
            auto createEx=reinterpret_cast<HRESULT(WINAPI*)(UINT,IDirect3D9Ex**)>(GetProcAddress(dll,"Direct3DCreate9Ex"));
            D3DPRESENT_PARAMETERS p{};p.BackBufferWidth=16;p.BackBufferHeight=16;p.BackBufferFormat=D3DFMT_X8R8G8B8;p.BackBufferCount=1;
            p.SwapEffect=D3DSWAPEFFECT_DISCARD;p.hDeviceWindow=window;p.Windowed=TRUE;
            IDirect3D9* api=(!Has(9,17)||!Has(9,16)||!Has(19,3))&&create?create(D3D_SDK_VERSION):nullptr;IDirect3DDevice9* device{};
            if(api)error9=api->CreateDevice(0,D3DDEVTYPE_HAL,window,D3DCREATE_SOFTWARE_VERTEXPROCESSING,&p,&device);
            if(SUCCEEDED(error9)&&device)Add9(device,9);
            if(device)device->Release();if(api)api->Release();
            IDirect3D9Ex* ex{};IDirect3DDevice9Ex* deviceEx{};
            if((!Has(10,17)||!Has(10,16)||!Has(20,3)||!Has(10,121)||!Has(10,132))&&createEx&&SUCCEEDED(createEx(D3D_SDK_VERSION,&ex)))error9Ex=ex->CreateDeviceEx(0,D3DDEVTYPE_HAL,window,D3DCREATE_SOFTWARE_VERTEXPROCESSING,&p,nullptr,&deviceEx);
            if(SUCCEEDED(error9Ex)&&deviceEx){
                Add9(deviceEx,10);Add(deviceEx,10,121);Add(deviceEx,10,132);}
            if(deviceEx)deviceEx->Release();if(ex)ex->Release();
        }
        PrepareDxgi(window);PrepareDraw(window);DestroyWindow(window);
        MemoryBarrier();table->magic=Magic;Remember(*table);
    }
    static void LoadModules(){
        LoadLibraryW(L"d3d9.dll");LoadLibraryW(L"ddraw.dll");LoadLibraryW(L"dxgi.dll");LoadLibraryW(L"d3d11.dll");LoadLibraryW(L"d3d10_1.dll");
#ifndef _WIN64
        LoadLibraryW(L"d3d8.dll");
#endif
    }
    static std::wstring Setting(const wchar_t* key){
        DWORD size=GetEnvironmentVariableW(key,nullptr,0);if(!size)return {};
        std::wstring value(size,L'\0');DWORD length=GetEnvironmentVariableW(key,value.data(),size);
        if(!length||length>=size)return {};value.resize(length);return value;
    }
    static std::filesystem::path CachePath(){
        std::filesystem::path directory=Setting(L"SNAPREC_DX_CACHE_DIRECTORY");
        if(directory.empty()){
            wchar_t path[32768];DWORD count=GetModuleFileNameW(nullptr,path,32768);if(!count||count>=32768)return {};
            directory=std::filesystem::path(path).parent_path()/L"Cache";
        }
        return directory/(sizeof(void*)==8?L"DirectXAddresses.x64.bin":L"DirectXAddresses.x86.bin");
    }
    static bool Matches(const LegacyAddress& entry){if(!wmemchr(entry.module,0,32))return false;HMODULE module=GetModuleHandleW(entry.module);if(!module)return false;
        auto base=reinterpret_cast<const unsigned char*>(module);auto dos=reinterpret_cast<const IMAGE_DOS_HEADER*>(base);auto nt=reinterpret_cast<const IMAGE_NT_HEADERS*>(base+dos->e_lfanew);
        return nt->FileHeader.TimeDateStamp==entry.stamp&&nt->OptionalHeader.SizeOfImage==entry.imageBytes&&entry.rva<entry.imageBytes;}
    static bool Valid(const LegacyAddressTable& saved){return saved.magic==Magic&&saved.count>0&&saved.count<=64;}
    static bool ReadCache(LegacyAddressTable& saved){
        std::ifstream file(CachePath(),std::ios::binary);
        if(file.read(reinterpret_cast<char*>(&saved),sizeof(saved))&&file.peek()==std::char_traits<char>::eof()&&Valid(saved))return true;
        saved={};return false;
    }
    static void Merge(LegacyAddressTable& target,const LegacyAddressTable& saved){
        if(!Valid(saved))return;
        for(DWORD i=0;i<saved.count&&target.count<64;++i){
            const auto& entry=saved.entries[i];if(!Matches(entry))continue;
            bool found=false;
            for(DWORD j=0;j<target.count;++j)if(target.entries[j].kind==entry.kind&&target.entries[j].slot==entry.slot)found=true;
            if(!found)target.entries[target.count++]=entry;
        }
    }
    static bool AccessSession(LegacyAddressTable& data,bool write){
        auto name=Setting(L"SNAPREC_DX_CACHE_MAP");if(name.empty())return false;
        AddressCacheLock lock(name+L".lock");if(!lock)return false;
        HANDLE shared=OpenFileMappingW(write?FILE_MAP_WRITE:FILE_MAP_READ,FALSE,name.c_str());if(!shared)return false;
        auto view=static_cast<LegacyAddressTable*>(MapViewOfFile(shared,write?FILE_MAP_WRITE:FILE_MAP_READ,0,0,sizeof(data)));
        if(view){
            if(write){Merge(data,*view);*view=data;}else data=*view;
            UnmapViewOfFile(view);
        }
        CloseHandle(shared);
        return view&&Valid(data);
    }
    static bool ReadSession(LegacyAddressTable& data){return AccessSession(data,false);}
    static void Remember(const LegacyAddressTable& table){
        if(Valid(table)){auto data=table;AccessSession(data,true);}
    }
    static bool SameEntries(const LegacyAddressTable& left,const LegacyAddressTable& right){
        if(left.count!=right.count)return false;
        for(DWORD i=0;i<left.count;++i){
            bool found=false;
            for(DWORD j=0;j<right.count&&!found;++j)
                found=std::memcmp(&left.entries[i],&right.entries[j],sizeof(LegacyAddress))==0;
            if(!found)return false;
        }
        return true;
    }
    static bool FlushCache(){
        LegacyAddressTable data{};if(!ReadSession(data))return true;
        auto path=CachePath();if(path.empty())return false;
        AddressCacheLock lock(sizeof(void*)==8?L"Local\\SnapRec.DxAddressFile.x64":L"Local\\SnapRec.DxAddressFile.x86");
        if(!lock)return false;
        LoadModules();
        LegacyAddressTable saved{};
        if(ReadCache(saved)){
            Merge(data,saved);
            if(SameEntries(data,saved))return true;
        }
        std::error_code error;
        std::filesystem::create_directories(path.parent_path(),error);if(error)return false;
        auto temp=path;temp+=L"."+std::to_wstring(GetCurrentProcessId())+L".tmp";
        std::ofstream file(temp,std::ios::binary|std::ios::trunc);
        file.write(reinterpret_cast<const char*>(&data),sizeof(data));file.close();
        if(file&&MoveFileExW(temp.c_str(),path.c_str(),MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH))return true;
        std::filesystem::remove(temp,error);
        return false;
    }
    void PrepareDxgi(HWND window){
        using Microsoft::WRL::ComPtr;
        for(unsigned api:{11u,10u}){
            DWORD kind=api==11?110:100;if(Has(kind,8)&&Has(kind,22)&&Has(kind,38))continue;
            ComPtr<IUnknown> device;HRESULT hr=E_FAIL;
            if(api==11){ComPtr<ID3D11Device> d;hr=D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,&d,nullptr,nullptr);if(SUCCEEDED(hr))d.As(&device);}
            else{ComPtr<ID3D10Device1> d;hr=D3D10CreateDevice1(nullptr,D3D10_DRIVER_TYPE_HARDWARE,nullptr,0,D3D10_FEATURE_LEVEL_10_0,D3D10_1_SDK_VERSION,&d);if(SUCCEEDED(hr))d.As(&device);}
            ComPtr<IDXGIFactory2> factory;ComPtr<IDXGISwapChain1> swap;
            DXGI_SWAP_CHAIN_DESC1 desc{};desc.Width=16;desc.Height=16;desc.Format=DXGI_FORMAT_R8G8B8A8_UNORM;desc.SampleDesc.Count=1;desc.BufferUsage=DXGI_USAGE_RENDER_TARGET_OUTPUT;desc.BufferCount=2;desc.SwapEffect=DXGI_SWAP_EFFECT_FLIP_DISCARD;
            if(FAILED(hr)||FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))||FAILED(factory->CreateSwapChainForHwnd(device.Get(),window,&desc,nullptr,nullptr,&swap)))continue;
            ComPtr<IDXGISwapChain> base;ComPtr<IDXGISwapChain3> modern;
            if(SUCCEEDED(swap.As(&base)))Add(base.Get(),kind,8);Add(swap.Get(),kind,22);
            if(SUCCEEDED(swap.As(&modern)))Add(modern.Get(),kind,38);
        }
    }
    void PrepareDraw(HWND window){
        bool complete=Has(75,25);for(DWORD kind:{70u,71u,72u,73u,74u})for(DWORD slot:{2u,5u,7u,11u,17u,25u,26u,27u,32u})complete=complete&&Has(kind,slot);if(complete)return;
        using Microsoft::WRL::ComPtr;HMODULE module=GetModuleHandleW(L"ddraw.dll");auto create=module?reinterpret_cast<HRESULT(WINAPI*)(GUID*,void**,REFIID,IUnknown*)>(GetProcAddress(module,"DirectDrawCreateEx")):nullptr;
        ComPtr<IDirectDraw7> draw;if(!create||FAILED(create(nullptr,reinterpret_cast<void**>(draw.GetAddressOf()),IID_IDirectDraw7,nullptr))||FAILED(draw->SetCooperativeLevel(window,DDSCL_NORMAL)))return;
        Add(draw.Get(),75,25);DDSURFACEDESC2 desc{};desc.dwSize=sizeof(desc);desc.dwFlags=DDSD_CAPS|DDSD_WIDTH|DDSD_HEIGHT;desc.dwWidth=16;desc.dwHeight=16;desc.ddsCaps.dwCaps=DDSCAPS_OFFSCREENPLAIN|DDSCAPS_SYSTEMMEMORY;ComPtr<IDirectDrawSurface7> surface;
        if(SUCCEEDED(draw->CreateSurface(&desc,&surface,nullptr))){for(DWORD slot:{2u,5u,7u,11u,17u,25u,26u,27u,32u})Add(surface.Get(),70,slot);
            DWORD kind=71;for(const GUID* iid:{&IID_IDirectDrawSurface,&IID_IDirectDrawSurface2,&IID_IDirectDrawSurface3,&IID_IDirectDrawSurface4}){ComPtr<IUnknown> old;if(SUCCEEDED(surface->QueryInterface(*iid,&old)))for(DWORD slot:{2u,5u,7u,11u,17u,25u,26u,27u,32u})Add(old.Get(),kind,slot);++kind;}}
    }
    bool Has(DWORD kind,DWORD slot)const{for(DWORD i=0;i<table->count;++i)if(table->entries[i].kind==kind&&table->entries[i].slot==slot)return true;return false;}
    void Add9(IDirect3DDevice9* device,DWORD kind){Add(device,kind,17);Add(device,kind,16);IDirect3DSwapChain9* swap{};
        if(SUCCEEDED(device->GetSwapChain(0,&swap))){Add(swap,kind+10,3);swap->Release();}}
    void Add(void* object,DWORD kind,DWORD slot){
        if(!table||table->count>=64||Has(kind,slot))return;void* entry=(*reinterpret_cast<void***>(object))[slot];HMODULE module{};
        if(!GetModuleHandleExW(GET_MODULE_HANDLE_EX_FLAG_FROM_ADDRESS|GET_MODULE_HANDLE_EX_FLAG_UNCHANGED_REFCOUNT,reinterpret_cast<LPCWSTR>(entry),&module)){
            if(GetEnvironmentVariableW(L"SNAPREC_ADDRESS_TRACE",nullptr,0)){auto bytes=static_cast<const unsigned char*>(entry);std::fprintf(stderr,"unmapped %lu:%lu %p bytes",kind,slot,entry);for(unsigned i=0;i<24;++i)std::fprintf(stderr," %02X",bytes[i]);std::fprintf(stderr,"\\n");}return;}
        wchar_t path[MAX_PATH];if(!GetModuleFileNameW(module,path,MAX_PATH))return;const wchar_t* name=wcsrchr(path,L'\\');name=name?name+1:path;
        if(wcslen(name)>=32)return;auto base=reinterpret_cast<const unsigned char*>(module);auto dos=reinterpret_cast<const IMAGE_DOS_HEADER*>(base);
        auto nt=reinterpret_cast<const IMAGE_NT_HEADERS*>(base+dos->e_lfanew);uintptr_t rva=reinterpret_cast<const unsigned char*>(entry)-base;
        if(rva>=nt->OptionalHeader.SizeOfImage)return;auto& item=table->entries[table->count++];wcscpy_s(item.module,name);
        item.stamp=nt->FileHeader.TimeDateStamp;item.imageBytes=nt->OptionalHeader.SizeOfImage;item.rva=static_cast<DWORD>(rva);item.kind=kind;item.slot=slot;
    }
    ~LegacyAddressProvider(){if(table)UnmapViewOfFile(table);if(mapping)CloseHandle(mapping);}
};



