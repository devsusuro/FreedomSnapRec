#pragma once
#include "LegacyCapture.h"
struct IDirectDrawSurface7;struct IDirect3DDevice9;struct IDirect3DSwapChain9;
namespace dx8 {struct PresentParameters;}
namespace legacy {
struct FpsOverlayPass {virtual ~FpsOverlayPass()=default;virtual void Restore() noexcept=0;virtual void Presented(HRESULT result) noexcept=0;};
std::unique_ptr<FpsOverlayPass> DrawGameFps(IDXGISwapChain* swap,UINT flags,bool allowDraw=true) noexcept;
void StopGameFps(HWND window);
std::unique_ptr<FpsOverlayPass> DrawGameFps10(IDXGISwapChain* swap,UINT flags,bool allowDraw=true) noexcept;
void StopGameFps10(HWND window);
std::unique_ptr<FpsOverlayPass> DrawGameFpsDraw(IDirectDrawSurface7*,HWND,bool allow=true) noexcept;
bool GameFpsDrawActive(IDirectDrawSurface7*);void RestoreGameFpsDrawFront(IDirectDrawSurface7*);void StopGameFpsDraw(HWND);void ForgetGameFpsDraw(IDirectDrawSurface7*);
std::unique_ptr<FpsOverlayPass> DrawGameFps9(IDirect3DDevice9*,IDirect3DSwapChain9*,HWND,DWORD,bool allow=true) noexcept;
std::unique_ptr<FpsOverlayPass> DrawGameFps8(void*,HWND,bool allow=true) noexcept;
void RememberGameFps8(void*,const dx8::PresentParameters&);void ForgetGameFps8(void*);void StopGameFps8(HWND);
void StopGameFps9(HWND window);void ForgetGameFps9(IDirect3DDevice9*);
}
