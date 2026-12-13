#pragma once
#include <ddraw.h>

namespace legacy {
// Use only after a successful IDirectDrawSurface7::Lock with the same RECT.
class DirectDrawRectUnlock {
    IDirectDrawSurface7* surface;
    RECT rect;
public:
    DirectDrawRectUnlock(IDirectDrawSurface7* surface,const RECT& rect) noexcept:surface(surface),rect(rect){}
    DirectDrawRectUnlock(const DirectDrawRectUnlock&)=delete;
    DirectDrawRectUnlock& operator=(const DirectDrawRectUnlock&)=delete;
    HRESULT Release() noexcept
    {
        auto* locked=surface;
        surface=nullptr;
        return locked?locked->Unlock(&rect):DD_OK;
    }
    ~DirectDrawRectUnlock(){Release();}
};
}
