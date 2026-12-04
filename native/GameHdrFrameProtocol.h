#pragma once
#include <cstdint>
#include <cstddef>

// Separate from the existing 32-byte SDR channel. Never reinterpret SDR bytes
// as HDR or infer HDR from texture bit depth alone. Windows x86/x64 little endian.
namespace gamehdr {
constexpr std::uint32_t Magic=0x32485253,Version=2,HeaderBytes=128;
constexpr std::uint64_t MaxPayloadBytes=512ull*1024*1024;
enum class Status:std::uint32_t {Active=0,SizeChanged=1,ResourcesChanged=2,ColorSpaceChanged=3,Ended=4};
enum class Transfer:std::uint32_t {Linear=1,Pq=2,Hlg=3};
enum class Primaries:std::uint32_t {Rec709=1,Rec2020=2};
enum class Range:std::uint32_t {Full=1,Limited=2};
constexpr std::uint32_t Opaque=1;
#pragma pack(push,8)
struct Header {
    std::uint32_t magic,version,headerBytes,status;
    std::uint32_t width,height,rowBytes,dxgiFormat;
    std::uint32_t dxgiColorSpace,transfer,primaries,range;
    std::uint64_t payloadBytes,sequence,generation,qpc,qpcFrequency;
    float linearUnitNits;
    std::uint32_t flags;
    std::uint32_t reserved[8];
};
#pragma pack(pop)
static_assert(sizeof(Header)==128&&offsetof(Header,payloadBytes)==48&&
    offsetof(Header,sequence)==56&&offsetof(Header,generation)==64&&
    offsetof(Header,qpc)==72&&offsetof(Header,linearUnitNits)==88&&offsetof(Header,reserved)==96);
inline bool Valid(const Header& h,std::uint64_t mappedBytes) {
    if(h.magic!=Magic||h.version!=Version||h.headerBytes!=HeaderBytes||h.status!=0||
       h.width<16||h.height<16||h.width>16384||h.height>16384||
       !h.sequence||!h.generation||!h.qpcFrequency||h.flags!=Opaque)return false;
    for(auto value:h.reserved)if(value)return false;
    unsigned pixelBytes=0;
    if(h.dxgiFormat==10&&h.dxgiColorSpace==1&&h.transfer==1&&h.primaries==1&&h.linearUnitNits==80.f)pixelBytes=8;
    if(h.dxgiFormat==24&&h.dxgiColorSpace==12&&h.transfer==2&&h.primaries==2&&h.linearUnitNits==0.f)pixelBytes=4;
    bool hlg=h.dxgiFormat==104&&h.transfer==3&&h.primaries==2&&h.linearUnitNits==0.f&&
        ((h.dxgiColorSpace==18&&h.range==2)||(h.dxgiColorSpace==19&&h.range==1))&&!(h.width&1)&&!(h.height&1);
    if(hlg)pixelBytes=2;
    return pixelBytes&&(hlg||h.range==1)&&h.rowBytes>=std::uint64_t(h.width)*pixelBytes&&h.rowBytes%pixelBytes==0&&
        h.payloadBytes==std::uint64_t(h.rowBytes)*(hlg?h.height+h.height/2:h.height)&&h.payloadBytes<=MaxPayloadBytes&&
        mappedBytes>=HeaderBytes&&h.payloadBytes<=mappedBytes-HeaderBytes;
}
}
