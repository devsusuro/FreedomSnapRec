#pragma once
#include "LegacyCapture.h"
#include <vector>
namespace legacy {
struct GdiImage {UINT width{},height{};std::vector<unsigned char> pixels;UINT64 source{};std::int64_t capturedAt{};UINT64 contentVersion{};};
struct GdiInput {
    HWND window{};UINT64 serial{};std::shared_ptr<const GdiImage> image;std::int64_t capturedAt{};
    RECT destination{};int stretchMode{};
    RECT fullDestination{};SIZE fullSource{};
};
bool InstallGdiSources();
bool GdiSourceBusy() noexcept;
void BeginGdiSource(HDC dc,HWND window,RECT region);
GdiInput CurrentGdiSource(HDC dc);
void EndGdiSource(HDC dc,UINT64 serial);
bool PublishGdiSource(const GdiInput& input,const Output& primary,UINT operation=7);
void StopGdiSource(HWND window);
}
