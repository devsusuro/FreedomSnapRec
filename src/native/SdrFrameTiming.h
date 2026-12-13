#pragma once
#include <windows.h>
#include <cstdint>
#include <cstring>

namespace sdrframe {
// The 32-byte header and BGRA payload stay readable by existing consumers.
// This flag advertises a signed QPC value immediately after the pixel payload.
constexpr std::uint64_t Timed=0x1000000000ull;
constexpr unsigned TimingBytes=sizeof(std::int64_t);

inline std::int64_t Now() noexcept {
    LARGE_INTEGER ticks{};
    return QueryPerformanceCounter(&ticks)?ticks.QuadPart:0;
}

inline void WriteTimestamp(void* pixels,unsigned width,unsigned height,std::int64_t timestamp) noexcept {
    auto bytes=static_cast<std::size_t>(width)*height*4;
    std::memcpy(static_cast<unsigned char*>(pixels)+bytes,&timestamp,sizeof(timestamp));
}
}
