#pragma once
#include "LegacyCapture.h"
#include <d3d11_4.h>

namespace legacy {
// Calls from HDR and SDR workers can share the same immediate context.
class ContextProtection {
    struct State { unsigned users{};BOOL previous{}; };
    inline static auto& states=*new std::map<ID3D11Multithread*,State>;
    inline static auto& gate=*new std::mutex;
    ComPtr<ID3D11Multithread> context;
public:
    bool Enable(ID3D11Device* device,ID3D11DeviceContext* immediate){
        if(device->GetCreationFlags()&D3D11_CREATE_DEVICE_SINGLETHREADED)return false;
        if(FAILED(immediate->QueryInterface(IID_PPV_ARGS(&context))))return false;
        std::lock_guard<std::mutex> lock(gate);
        auto& state=states[context.Get()];
        if(state.users++==0)state.previous=context->SetMultithreadProtected(TRUE);
        return true;
    }
    ~ContextProtection(){
        if(!context)return;
        std::lock_guard<std::mutex> lock(gate);
        auto entry=states.find(context.Get());
        if(entry!=states.end()&&--entry->second.users==0){
            context->SetMultithreadProtected(entry->second.previous);states.erase(entry);
        }
    }
};
}
