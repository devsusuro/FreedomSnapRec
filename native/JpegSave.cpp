#define NOMINMAX
#include <windows.h>
#include <cstdio>
#include <cstdlib>
#include <csetjmp>
#include "lib/jpegli/encode.h"

// Static encoders have distinct jpegli_* / jpeg_* symbols. Neither encoder is
// installed globally, and PNG continues to use the separate WIC capture module.
struct EncoderApi {
    decltype(&jpeg_CreateCompress) create;
    decltype(&jpeg_set_defaults) defaults;
    decltype(&jpeg_set_quality) quality;
    decltype(&jpeg_start_compress) start;
    decltype(&jpeg_write_scanlines) write;
    decltype(&jpeg_finish_compress) finish;
    decltype(&jpeg_destroy_compress) destroy;
    decltype(&jpeg_stdio_dest) destination;
    decltype(&jpeg_std_error) errors;
};
static EncoderApi Api(bool jpegli){
    if(jpegli)return {jpegli_CreateCompress,jpegli_set_defaults,jpegli_set_quality,jpegli_start_compress,jpegli_write_scanlines,jpegli_finish_compress,jpegli_destroy_compress,jpegli_stdio_dest,jpegli_std_error};
    return {jpeg_CreateCompress,jpeg_set_defaults,jpeg_set_quality,jpeg_start_compress,jpeg_write_scanlines,jpeg_finish_compress,jpeg_destroy_compress,jpeg_stdio_dest,jpeg_std_error};
}
struct SaveContext {
    jpeg_compress_struct encoder{};
    jpeg_error_mgr errors{};
    jmp_buf jump;
    FILE* file=nullptr;
    unsigned char* row=nullptr;
    bool created=false;
};
static void ErrorExit(j_common_ptr c){auto state=reinterpret_cast<SaveContext*>(c);longjmp(state->jump,1);}
extern "C" __declspec(dllexport) int __cdecl rr_save_jpeg(const wchar_t* path,const unsigned char* bgra,int width,int height,int length,int quality,int sampling,int useJpegli,int dct,int smoothing){
    if(!path||!bgra||width<1||height<1||width>16384||height>16384||(long long)width*height*4!=length||quality<1||quality>100||(sampling!=444&&sampling!=422&&sampling!=420)||dct<0||dct>2||smoothing<0||smoothing>100)return E_INVALIDARG;
    auto state=static_cast<SaveContext*>(calloc(1,sizeof(SaveContext)));if(!state)return E_OUTOFMEMORY;
    EncoderApi api=Api(useJpegli!=0);state->encoder.err=api.errors(&state->errors);state->errors.error_exit=ErrorExit;state->encoder.client_data=state;
    if(setjmp(state->jump)){
        if(state->encoder.mem)api.destroy(&state->encoder);
        if(state->file)fclose(state->file);free(state->row);free(state);return E_FAIL;
    }
    if(_wfopen_s(&state->file,path,L"wb")||!state->file){free(state);return HRESULT_FROM_WIN32(ERROR_OPEN_FAILED);}
    state->row=static_cast<unsigned char*>(malloc(static_cast<size_t>(width)*3));
    if(!state->row){fclose(state->file);free(state);return E_OUTOFMEMORY;}
    api.create(&state->encoder,JPEG_LIB_VERSION,sizeof(jpeg_compress_struct));state->created=true;state->encoder.client_data=state;
    auto c=&state->encoder;c->image_width=width;c->image_height=height;c->input_components=3;c->in_color_space=JCS_RGB;
    api.defaults(c);api.quality(c,quality,TRUE);
    c->dct_method=useJpegli?JDCT_FLOAT:dct==1?JDCT_IFAST:dct==2?JDCT_FLOAT:JDCT_ISLOW;
    // libjpeg-turbo's fused smoother does not implement 4:2:2. Smooth that
    // input explicitly so the option is effective for every offered sampling.
    bool smooth422=!useJpegli&&sampling==422&&smoothing>0;
    c->smoothing_factor=smooth422?0:smoothing;c->optimize_coding=TRUE;
    c->comp_info[0].h_samp_factor=sampling==444?1:2;c->comp_info[0].v_samp_factor=sampling==420?2:1;
    for(int i=1;i<3;i++)c->comp_info[i].h_samp_factor=c->comp_info[i].v_samp_factor=1;
    api.destination(c,state->file);api.start(c,TRUE);
    while(c->next_scanline<c->image_height){
        const unsigned char* input=bgra+static_cast<size_t>(c->next_scanline)*width*4;
        for(int x=0;x<width;x++)for(int channel=0;channel<3;channel++){
            int component=2-channel,value=input[x*4+component];
            if(smooth422){
                int sum=0;for(int dy=-1;dy<=1;dy++)for(int dx=-1;dx<=1;dx++){
                    if(dx==0&&dy==0)continue;
                    int sx=x+dx,sy=static_cast<int>(c->next_scanline)+dy;
                    if(sx<0)sx=0;if(sx>=width)sx=width-1;if(sy<0)sy=0;if(sy>=height)sy=height-1;
                    sum+=bgra[(static_cast<size_t>(sy)*width+sx)*4+component];
                }
                value=(value*(1024-8*smoothing)+sum*smoothing+512)/1024;
            }
            state->row[x*3+channel]=static_cast<unsigned char>(value);
        }
        JSAMPROW row=state->row;api.write(c,&row,1);
    }
    api.finish(c);api.destroy(c);state->created=false;int closed=fclose(state->file);free(state->row);free(state);
    return closed?HRESULT_FROM_WIN32(ERROR_WRITE_FAULT):S_OK;
}
