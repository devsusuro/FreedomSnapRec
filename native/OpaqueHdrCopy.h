#pragma once
#include <cstddef>
#include <cstdint>
#include <cstring>
#include <emmintrin.h>

namespace gamehdr {
// IGNORE/UNSPECIFIED swap-chain alpha is opaque. Keep the RGB bits exactly,
// including FP16 values outside the SDR range, and skip the source row padding.
inline void CopyOpaque(unsigned char* output,const unsigned char* input,unsigned rowBytes,unsigned rows,unsigned pitch,bool fp16)
{
    const auto alpha=fp16?_mm_set_epi16(0x3c00,0,0,0,0x3c00,0,0,0):_mm_set1_epi32(-1073741824);
    const auto mask=fp16?_mm_set_epi16(0,-1,-1,-1,0,-1,-1,-1):_mm_set1_epi32(-1);
    for(unsigned y=0;y<rows;++y){
        unsigned offset=0;
        for(;offset+16<=rowBytes;offset+=16){
            auto pixels=_mm_loadu_si128(reinterpret_cast<const __m128i*>(input+offset));
            _mm_storeu_si128(reinterpret_cast<__m128i*>(output+offset),_mm_or_si128(_mm_and_si128(pixels,mask),alpha));
        }
        if(fp16){
            for(;offset<rowBytes;offset+=8){
                std::uint64_t pixel;std::memcpy(&pixel,input+offset,sizeof(pixel));
                pixel=(pixel&0x0000ffffffffffffULL)|0x3c00000000000000ULL;
                std::memcpy(output+offset,&pixel,sizeof(pixel));
            }
        }else{
            for(;offset<rowBytes;offset+=4){
                std::uint32_t pixel;std::memcpy(&pixel,input+offset,sizeof(pixel));pixel|=0xc0000000U;
                std::memcpy(output+offset,&pixel,sizeof(pixel));
            }
        }
        output+=rowBytes;input+=pitch;
    }
}
}
