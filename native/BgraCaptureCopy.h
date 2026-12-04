#pragma once
#include <cstdint>
#include <cstring>
#include <emmintrin.h>

namespace sdrframe {
template<bool SwapRedBlue,bool OpaqueAlpha>
inline void CopyBgraRow(unsigned char* output,const unsigned char* input,unsigned width)
{
    const auto alpha=_mm_set1_epi32(-16777216);
    const auto keep=_mm_set1_epi32(-16711936);
    const auto red=_mm_set1_epi32(0x000000ff);
    const auto blue=_mm_set1_epi32(0x00ff0000);
    unsigned offset=0,bytes=width*4;
    for(;offset+16<=bytes;offset+=16){
        auto pixel=_mm_loadu_si128(reinterpret_cast<const __m128i*>(input+offset));
        if constexpr(SwapRedBlue){
            pixel=_mm_or_si128(_mm_and_si128(pixel,keep),
                _mm_or_si128(_mm_slli_epi32(_mm_and_si128(pixel,red),16),_mm_srli_epi32(_mm_and_si128(pixel,blue),16)));
        }
        if constexpr(OpaqueAlpha)pixel=_mm_or_si128(pixel,alpha);
        _mm_storeu_si128(reinterpret_cast<__m128i*>(output+offset),pixel);
    }
    for(;offset<bytes;offset+=4){
        std::uint32_t pixel;std::memcpy(&pixel,input+offset,sizeof(pixel));
        if constexpr(SwapRedBlue)pixel=(pixel&0xff00ff00U)|((pixel&0xffU)<<16)|((pixel>>16)&0xffU);
        if constexpr(OpaqueAlpha)pixel|=0xff000000U;
        std::memcpy(output+offset,&pixel,sizeof(pixel));
    }
}
}
