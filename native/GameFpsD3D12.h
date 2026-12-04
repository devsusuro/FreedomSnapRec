#pragma once
#include <windows.h>
#include <dxgi1_4.h>
#include <d3d12.h>
#include <memory>
namespace gamefps12 {
struct Pass {virtual ~Pass()=default;virtual void Presented(HRESULT result) noexcept=0;};
std::unique_ptr<Pass> Begin(IDXGISwapChain*,ID3D12CommandQueue*,bool enabled,UINT flags,bool allowDraw=true,int colorMode=0) noexcept;
void Stop(HWND window) noexcept;
HRESULT BeforeResize(IDXGISwapChain*) noexcept;
void Reset(IDXGISwapChain*) noexcept;
}
