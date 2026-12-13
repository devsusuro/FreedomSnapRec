#pragma once
#include "third_party/nvEncodeAPI.h"
#include "GpuVideoCapture.h"
#include "GpuVideoLayers.h"
#include <d3d11_3.h>
#include <string>
#include <algorithm>
#include <cmath>
// All uncompressed video resources remain on this D3D11 device. Only NVENC packets leave it.
struct GpuVideoConfig {int width,height,fps,codec,depth,hdr,hlg,preset,qp,gop,profile;unsigned low;int high;};
struct GpuVideoPipeline {
    std::unique_ptr<GpuVideoCapture> capture;std::unique_ptr<GpuVideoLayers> layers;
    unsigned long long rawUploads=0,rawDownloads=0,overlayUploads=0,packetBytes=0,differenceBytes=0;
    GpuVideoConfig cfg{};com_ptr<ID3D11Device> device;com_ptr<ID3D11DeviceContext> context;
    com_ptr<ID3D11Texture2D> scene,yuv,lastScene,uploadedBackground;com_ptr<ID3D11ShaderResourceView> lastView;bool lastReady=false,lastYuvReady=false;com_ptr<ID3D11ShaderResourceView> sceneView;
    com_ptr<ID3D11RenderTargetView> sceneTarget;com_ptr<ID3D11UnorderedAccessView1> yPlane,uvPlane;
    com_ptr<ID3D11ComputeShader> convertShader;com_ptr<ID3D11Buffer> constants;
    com_ptr<ID3D11ComputeShader> difference;com_ptr<ID3D11Buffer> differenceFlag,differenceRead;com_ptr<ID3D11UnorderedAccessView> differenceView;
    HANDLE frameTimer=nullptr;
    HMODULE nvModule=nullptr;NV_ENCODE_API_FUNCTION_LIST api{};void* encoder=nullptr;
    NV_ENC_REGISTERED_PTR registered=nullptr;NV_ENC_OUTPUT_PTR bitstream=nullptr;NV_ENC_BUFFER_FORMAT format{};
    struct DelayedFrame {
        com_ptr<ID3D11Texture2D> texture;
        NV_ENC_REGISTERED_PTR registered=nullptr;
        NV_ENC_INPUT_PTR mapped=nullptr;
        NV_ENC_OUTPUT_PTR bitstream=nullptr;
    };
    std::vector<DelayedFrame> delayed;
    size_t submitted=0,received=0,available=0;
    int bFrames=0;
    bool finishing=false;
    std::vector<unsigned char> packet;long long packetTime=0;bool packetKey=false;int sequence=0;
    void nv(NVENCSTATUS status){if(status!=NV_ENC_SUCCESS){std::string text="NVENC status "+std::to_string(status);if(encoder&&api.nvEncGetLastErrorString){const char* detail=api.nvEncGetLastErrorString(encoder);if(detail)text+=" "+std::string(detail);}throw hresult_error(E_FAIL,to_hstring(text));}}
    ~GpuVideoPipeline(){
        if(frameTimer)CloseHandle(frameTimer);
        if(encoder){
            if(!finishing&&received<submitted){
                NV_ENC_PIC_PARAMS eos{};
                eos.version=NV_ENC_PIC_PARAMS_VER;eos.encodePicFlags=NV_ENC_PIC_FLAG_EOS;
                api.nvEncEncodePicture(encoder,&eos);
            }
            for(auto& slot:delayed){
                if(slot.mapped)api.nvEncUnmapInputResource(encoder,slot.mapped);
                if(slot.registered)api.nvEncUnregisterResource(encoder,slot.registered);
                if(slot.bitstream)api.nvEncDestroyBitstreamBuffer(encoder,slot.bitstream);
            }
            if(registered)api.nvEncUnregisterResource(encoder,registered);
            if(bitstream)api.nvEncDestroyBitstreamBuffer(encoder,bitstream);
            api.nvEncDestroyEncoder(encoder);
        }
        if(nvModule)FreeLibrary(nvModule);
    }
    void initializeEncoder(GUID codec,NV_ENC_INITIALIZE_PARAMS& init){
        // Reserve room for complex SDR H.264 frames, even in portrait orientation.
        if(cfg.codec==0&&!cfg.hdr&&cfg.depth==8&&cfg.qp>0&&cfg.qp<=14){
            auto supports=[&](NV_ENC_CAPS capability,unsigned requested){
                NV_ENC_CAPS_PARAM caps{};
                caps.version=NV_ENC_CAPS_PARAM_VER;
                caps.capsToQuery=capability;
                int limit=0;
                return api.nvEncGetEncodeCaps(encoder,codec,&caps,&limit)==NV_ENC_SUCCESS&&limit>0&&requested<=(unsigned)limit;
            };
            unsigned height=cfg.height+cfg.height/2;
            unsigned width=cfg.width+cfg.width/2;
            if(supports(NV_ENC_CAPS_HEIGHT_MAX,height)){
                init.maxEncodeHeight=height;
                if(api.nvEncInitializeEncoder(encoder,&init)==NV_ENC_SUCCESS)return;
                init.maxEncodeHeight=cfg.height;
            }
            if(supports(NV_ENC_CAPS_WIDTH_MAX,width)){
                init.maxEncodeWidth=width;
                if(api.nvEncInitializeEncoder(encoder,&init)==NV_ENC_SUCCESS)return;
                init.maxEncodeWidth=cfg.width;
            }
            // The FFmpeg path checks for damage before committing the file.
            throw hresult_error(E_NOTIMPL);
        }
        nv(api.nvEncInitializeEncoder(encoder,&init));
    }
    void init(const GpuVideoConfig& options,int reorder=0){
        cfg=options;if(cfg.width<16||cfg.height<16||(cfg.width&1)||(cfg.height&1)||cfg.fps<1||cfg.fps>240||cfg.codec< -1||cfg.codec>2||cfg.depth!=8&&cfg.depth!=10)throw hresult_error(E_INVALIDARG);
        if(reorder<0||reorder>3||reorder&&(cfg.codec!=0||cfg.hdr||cfg.profile==1))throw hresult_error(E_INVALIDARG);
        bFrames=reorder;
        com_ptr<IDXGIFactory4> factory;check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory4),factory.put_void()));com_ptr<IDXGIAdapter> adapter;check_hresult(factory->EnumAdapterByLuid(LUID{cfg.low,cfg.high},__uuidof(IDXGIAdapter),adapter.put_void()));DXGI_ADAPTER_DESC desc{};check_hresult(adapter->GetDesc(&desc));if(desc.VendorId!=0x10de)throw hresult_error(E_INVALIDARG);
        check_hresult(D3D11CreateDevice(adapter.get(),D3D_DRIVER_TYPE_UNKNOWN,nullptr,D3D11_CREATE_DEVICE_BGRA_SUPPORT,nullptr,0,D3D11_SDK_VERSION,device.put(),nullptr,context.put()));context.as<ID3D11Multithread>()->SetMultithreadProtected(TRUE);
        D3D11_TEXTURE2D_DESC t{};t.Width=cfg.width;t.Height=cfg.height;t.MipLevels=t.ArraySize=1;t.Format=cfg.hdr?DXGI_FORMAT_R16G16B16A16_FLOAT:DXGI_FORMAT_B8G8R8A8_UNORM;t.SampleDesc.Count=1;t.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_RENDER_TARGET;
        check_hresult(device->CreateTexture2D(&t,nullptr,scene.put()));check_hresult(device->CreateShaderResourceView(scene.get(),nullptr,sceneView.put()));check_hresult(device->CreateRenderTargetView(scene.get(),nullptr,sceneTarget.put()));t.BindFlags=D3D11_BIND_SHADER_RESOURCE;check_hresult(device->CreateTexture2D(&t,nullptr,lastScene.put()));check_hresult(device->CreateShaderResourceView(lastScene.get(),nullptr,lastView.put()));
        t.Format=cfg.depth==10?DXGI_FORMAT_P010:DXGI_FORMAT_NV12;t.BindFlags=D3D11_BIND_SHADER_RESOURCE|D3D11_BIND_UNORDERED_ACCESS;check_hresult(device->CreateTexture2D(&t,nullptr,yuv.put()));
        auto d3=device.as<ID3D11Device3>();D3D11_UNORDERED_ACCESS_VIEW_DESC1 u{};u.ViewDimension=D3D11_UAV_DIMENSION_TEXTURE2D;u.Format=cfg.depth==10?DXGI_FORMAT_R16_UNORM:DXGI_FORMAT_R8_UNORM;check_hresult(d3->CreateUnorderedAccessView1(yuv.get(),&u,yPlane.put()));u.Texture2D.PlaneSlice=1;u.Format=cfg.depth==10?DXGI_FORMAT_R16G16_UNORM:DXGI_FORMAT_R8G8_UNORM;check_hresult(d3->CreateUnorderedAccessView1(yuv.get(),&u,uvPlane.put()));
        const char* shader=R"hlsl(
Texture2D<float4> source:register(t0);RWTexture2D<unorm float> luma:register(u0);RWTexture2D<unorm float2> chroma:register(u1);
cbuffer C:register(b0){uint w;uint h;uint hdr;uint hlgMode;uint ten;uint3 pad;};
float pq(float n){float p=pow(saturate(n/10000),2610.0/16384);return n<=0?0:pow((3424.0/4096+2413.0/128*p)/(1+2392.0/128*p),2523.0/32);}
float hlg(float v){v=saturate(v);return v<=1.0/12?sqrt(3*v):.17883277*log(12*v-.28466892)+.55991073;}
float3 color(float3 rgb){if(!hdr)return rgb;float3 v=float3(dot(rgb,float3(.627403895934699,.329283038377883,.043313065687418)),dot(rgb,float3(.069097289358232,.919540395075459,.011362315566309)),dot(rgb,float3(.016391438875150,.088013307877226,.895595253247624)));if(hlgMode){float l=dot(v,float3(.2627,.6780,.0593));float s=l>0?.08*pow(l*.08,1.0/1.2-1):0;return float3(hlg(v.r*s),hlg(v.g*s),hlg(v.b*s));}return float3(pq(v.r*80),pq(v.g*80),pq(v.b*80));}
[numthreads(8,8,1)]void main(uint3 p:SV_DispatchThreadID){uint2 xy=p.xy*2;if(xy.x>=w||xy.y>=h)return;float2 uv=0;float kr=hdr?.2627:.2126,kb=hdr?.0593:.0722;float scale=ten?64.0/65535:1.0/255;float yo=ten?64:16,ys=ten?876:219,cs=ten?896:224,center=ten?512:128;
[unroll]for(uint y=0;y<2;y++)[unroll]for(uint x=0;x<2;x++){uint2 q=xy+uint2(x,y);float3 c=color(source.Load(int3(q,0)).rgb);float l=dot(c,float3(kr,1-kr-kb,kb));luma[q]=clamp(floor(yo+ys*l+.5),yo,yo+ys)*scale;uv+=float2((c.b-l)/(2*(1-kb)),(c.r-l)/(2*(1-kr)));}chroma[p.xy]=clamp(floor(center+cs*uv/4+.5),ten?64:16,ten?960:240)*scale;}
)hlsl";
        com_ptr<ID3DBlob> code,error;check_hresult(D3DCompile(shader,strlen(shader),nullptr,nullptr,nullptr,"main","cs_5_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,code.put(),error.put()));check_hresult(device->CreateComputeShader(code->GetBufferPointer(),code->GetBufferSize(),nullptr,convertShader.put()));D3D11_BUFFER_DESC b{};b.ByteWidth=32;b.Usage=D3D11_USAGE_IMMUTABLE;b.BindFlags=D3D11_BIND_CONSTANT_BUFFER;unsigned dims[8]={(unsigned)cfg.width,(unsigned)cfg.height,(unsigned)cfg.hdr,(unsigned)cfg.hlg,(unsigned)(cfg.depth==10),0,0,0};D3D11_SUBRESOURCE_DATA data{dims,0,0};check_hresult(device->CreateBuffer(&b,&data,constants.put()));
        if(cfg.codec==-1)return;
        nvModule=LoadLibraryExW(L"nvEncodeAPI64.dll",nullptr,LOAD_LIBRARY_SEARCH_SYSTEM32);if(!nvModule)throw_last_error();auto create=(NVENCSTATUS(NVENCAPI*)(NV_ENCODE_API_FUNCTION_LIST*))GetProcAddress(nvModule,"NvEncodeAPICreateInstance");if(!create)throw hresult_error(E_NOINTERFACE);api.version=NV_ENCODE_API_FUNCTION_LIST_VER;nv(create(&api));NV_ENC_OPEN_ENCODE_SESSION_EX_PARAMS open{};open.version=NV_ENC_OPEN_ENCODE_SESSION_EX_PARAMS_VER;open.device=device.get();open.deviceType=NV_ENC_DEVICE_TYPE_DIRECTX;open.apiVersion=NVENCAPI_VERSION;nv(api.nvEncOpenEncodeSessionEx(&open,&encoder));
        GUID codec=cfg.codec==0?NV_ENC_CODEC_H264_GUID:cfg.codec==1?NV_ENC_CODEC_HEVC_GUID:NV_ENC_CODEC_AV1_GUID;GUID presets[]={NV_ENC_PRESET_P1_GUID,NV_ENC_PRESET_P2_GUID,NV_ENC_PRESET_P3_GUID,NV_ENC_PRESET_P4_GUID,NV_ENC_PRESET_P5_GUID,NV_ENC_PRESET_P6_GUID,NV_ENC_PRESET_P7_GUID};GUID preset=presets[std::clamp(cfg.preset,1,7)-1];NV_ENC_PRESET_CONFIG pc{};pc.version=NV_ENC_PRESET_CONFIG_VER;pc.presetCfg.version=NV_ENC_CONFIG_VER;nv(api.nvEncGetEncodePresetConfigEx(encoder,codec,preset,NV_ENC_TUNING_INFO_HIGH_QUALITY,&pc));auto ec=pc.presetCfg;ec.version=NV_ENC_CONFIG_VER;ec.frameIntervalP=1;if(cfg.gop>0)ec.gopLength=cfg.gop;ec.rcParams.rateControlMode=NV_ENC_PARAMS_RC_CONSTQP;ec.rcParams.constQP={unsigned(cfg.qp),unsigned(cfg.qp),unsigned(cfg.qp*.8+.5)};ec.rcParams.zeroReorderDelay=1;ec.rcParams.enableLookahead=0;ec.rcParams.lookaheadDepth=0;ec.rcParams.enableAQ=0;ec.rcParams.enableTemporalAQ=0;
        if(bFrames){
            NV_ENC_CAPS_PARAM caps{};caps.version=NV_ENC_CAPS_PARAM_VER;caps.capsToQuery=NV_ENC_CAPS_NUM_MAX_BFRAMES;
            int limit=0;nv(api.nvEncGetEncodeCaps(encoder,codec,&caps,&limit));
            if(bFrames>limit)throw hresult_error(E_NOTIMPL);
            ec.frameIntervalP=bFrames+1;ec.rcParams.zeroReorderDelay=0;
            ec.encodeCodecConfig.h264Config.useBFramesAsRef=NV_ENC_BFRAME_REF_MODE_DISABLED;
        }
        auto prim=static_cast<NV_ENC_VUI_COLOR_PRIMARIES>(cfg.hdr?9:1);auto trc=static_cast<NV_ENC_VUI_TRANSFER_CHARACTERISTIC>(cfg.hdr?(cfg.hlg?18:16):1);auto matrix=static_cast<NV_ENC_VUI_MATRIX_COEFFS>(cfg.hdr?9:1);auto depth=cfg.depth==10?NV_ENC_BIT_DEPTH_10:NV_ENC_BIT_DEPTH_8;
        auto vui=[&](NV_ENC_CONFIG_H264_VUI_PARAMETERS& v){v.videoSignalTypePresentFlag=1;v.videoFormat=static_cast<NV_ENC_VUI_VIDEO_FORMAT>(5);v.videoFullRangeFlag=0;v.colourDescriptionPresentFlag=1;v.colourPrimaries=prim;v.transferCharacteristics=trc;v.colourMatrix=matrix;if(cfg.hdr){v.chromaSampleLocationFlag=1;v.chromaSampleLocationTop=v.chromaSampleLocationBot=1;}};
        if(cfg.codec==0){auto& h=ec.encodeCodecConfig.h264Config;h.repeatSPSPPS=1;if(cfg.gop>0)h.idrPeriod=ec.gopLength;h.chromaFormatIDC=1;h.inputBitDepth=depth;h.outputBitDepth=depth;vui(h.h264VUIParameters);if(bFrames)h.h264VUIParameters.bitstreamRestrictionFlag=1;if(cfg.profile==1)ec.profileGUID=NV_ENC_H264_PROFILE_BASELINE_GUID;else if(cfg.profile==2)ec.profileGUID=NV_ENC_H264_PROFILE_MAIN_GUID;else if(cfg.depth==10)ec.profileGUID=NV_ENC_H264_PROFILE_HIGH_10_GUID;else ec.profileGUID=NV_ENC_H264_PROFILE_HIGH_GUID;}
        if(cfg.codec==1){auto& h=ec.encodeCodecConfig.hevcConfig;h.repeatSPSPPS=1;h.idrPeriod=ec.gopLength;h.chromaFormatIDC=1;h.inputBitDepth=depth;h.outputBitDepth=depth;vui(h.hevcVUIParameters);ec.profileGUID=cfg.depth==10?NV_ENC_HEVC_PROFILE_MAIN10_GUID:NV_ENC_HEVC_PROFILE_MAIN_GUID;}
        if(cfg.codec==2){auto& h=ec.encodeCodecConfig.av1Config;h.repeatSeqHdr=1;h.chromaFormatIDC=1;h.inputBitDepth=depth;h.outputBitDepth=depth;h.colorPrimaries=prim;h.transferCharacteristics=trc;h.matrixCoefficients=matrix;h.colorRange=0;ec.profileGUID=NV_ENC_AV1_PROFILE_MAIN_GUID;}
        NV_ENC_INITIALIZE_PARAMS init{};init.version=NV_ENC_INITIALIZE_PARAMS_VER;init.encodeGUID=codec;init.presetGUID=preset;init.encodeWidth=init.darWidth=init.maxEncodeWidth=cfg.width;init.encodeHeight=init.darHeight=init.maxEncodeHeight=cfg.height;init.frameRateNum=cfg.fps;init.frameRateDen=1;init.enablePTD=1;init.encodeConfig=&ec;init.tuningInfo=NV_ENC_TUNING_INFO_HIGH_QUALITY;
        initializeEncoder(codec,init);
        format=cfg.depth==10?NV_ENC_BUFFER_FORMAT_YUV420_10BIT:NV_ENC_BUFFER_FORMAT_NV12;
        if(bFrames){
            delayed.resize(bFrames+4);
            D3D11_TEXTURE2D_DESC desc{};yuv->GetDesc(&desc);desc.BindFlags=D3D11_BIND_SHADER_RESOURCE;
            for(auto& slot:delayed){
                check_hresult(device->CreateTexture2D(&desc,nullptr,slot.texture.put()));
                allocateEncodingBuffers(slot.texture.get(),slot.registered,slot.bitstream);
            }
        }else allocateEncodingBuffers(yuv.get(),registered,bitstream);
    }
    void allocateEncodingBuffers(ID3D11Texture2D* texture,NV_ENC_REGISTERED_PTR& input,NV_ENC_OUTPUT_PTR& output){
        NV_ENC_REGISTER_RESOURCE reg{};
        reg.version=NV_ENC_REGISTER_RESOURCE_VER;reg.resourceType=NV_ENC_INPUT_RESOURCE_TYPE_DIRECTX;
        reg.width=cfg.width;reg.height=cfg.height;reg.resourceToRegister=texture;reg.bufferFormat=format;reg.bufferUsage=NV_ENC_INPUT_IMAGE;
        nv(api.nvEncRegisterResource(encoder,&reg));input=reg.registeredResource;
        NV_ENC_CREATE_BITSTREAM_BUFFER bs{};bs.version=NV_ENC_CREATE_BITSTREAM_BUFFER_VER;
        nv(api.nvEncCreateBitstreamBuffer(encoder,&bs));output=bs.bitstreamBuffer;
    }
    void submitDelayed(long long timestamp,bool force,bool previous){
        if(!bFrames||finishing||submitted-received>=delayed.size()||(previous&&!lastReady))throw hresult_error(E_UNEXPECTED);
        if(!previous||!lastYuvReady){lastYuvReady=false;convert(previous);}
        auto& slot=delayed[submitted%delayed.size()];
        context->CopyResource(slot.texture.get(),yuv.get());
        context->Flush();
        NV_ENC_MAP_INPUT_RESOURCE map{};map.version=NV_ENC_MAP_INPUT_RESOURCE_VER;map.registeredResource=slot.registered;
        nv(api.nvEncMapInputResource(encoder,&map));slot.mapped=map.mappedResource;
        NV_ENC_PIC_PARAMS pic{};pic.version=NV_ENC_PIC_PARAMS_VER;pic.inputWidth=cfg.width;pic.inputHeight=cfg.height;
        pic.inputBuffer=slot.mapped;pic.bufferFmt=format;pic.outputBitstream=slot.bitstream;pic.pictureStruct=NV_ENC_PIC_STRUCT_FRAME;
        pic.inputTimeStamp=timestamp;pic.frameIdx=sequence++;if(force)pic.encodePicFlags=NV_ENC_PIC_FLAG_FORCEIDR;
        auto status=api.nvEncEncodePicture(encoder,&pic);
        if(status!=NV_ENC_SUCCESS&&status!=NV_ENC_ERR_NEED_MORE_INPUT){
            api.nvEncUnmapInputResource(encoder,slot.mapped);slot.mapped=nullptr;nv(status);
        }
        submitted++;
        if(status==NV_ENC_SUCCESS)available=submitted;
        if(!previous){context->CopyResource(lastScene.get(),scene.get());lastReady=true;}
        lastYuvReady=true;
    }
    void finishDelayed(){
        if(!bFrames||finishing)throw hresult_error(E_UNEXPECTED);
        NV_ENC_PIC_PARAMS eos{};eos.version=NV_ENC_PIC_PARAMS_VER;eos.encodePicFlags=NV_ENC_PIC_FLAG_EOS;
        nv(api.nvEncEncodePicture(encoder,&eos));finishing=true;available=submitted;
    }
    bool readDelayed(){
        // Let the GPU work ahead within the existing ring before locking an output.
        if(!bFrames||received>=available||(!finishing&&submitted-received<=(size_t)bFrames))return false;
        auto& slot=delayed[received%delayed.size()];
        NV_ENC_LOCK_BITSTREAM lock{};lock.version=NV_ENC_LOCK_BITSTREAM_VER;lock.outputBitstream=slot.bitstream;
        nv(api.nvEncLockBitstream(encoder,&lock));
        try{
            auto bytes=(const unsigned char*)lock.bitstreamBufferPtr;
            packet.assign(bytes,bytes+lock.bitstreamSizeInBytes);
            packetBytes+=packet.size();packetTime=lock.outputTimeStamp;packetKey=lock.pictureType==NV_ENC_PIC_TYPE_IDR;
        }catch(...){api.nvEncUnlockBitstream(encoder,slot.bitstream);throw;}
        nv(api.nvEncUnlockBitstream(encoder,slot.bitstream));
        nv(api.nvEncUnmapInputResource(encoder,slot.mapped));slot.mapped=nullptr;
        received++;
        return true;
    }
    bool changed(){if(!lastReady)return true;
        if(!difference){const char* src="Texture2D<float4> a:register(t0);Texture2D<float4> b:register(t1);RWStructuredBuffer<uint> flag:register(u0);[numthreads(8,8,1)]void main(uint3 p:SV_DispatchThreadID){uint w,h;a.GetDimensions(w,h);if(p.x<w&&p.y<h&&any(a.Load(int3(p.xy,0))!=b.Load(int3(p.xy,0))))InterlockedOr(flag[0],1);}";com_ptr<ID3DBlob> blob,error;check_hresult(D3DCompile(src,strlen(src),nullptr,nullptr,nullptr,"main","cs_5_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,blob.put(),error.put()));check_hresult(device->CreateComputeShader(blob->GetBufferPointer(),blob->GetBufferSize(),nullptr,difference.put()));D3D11_BUFFER_DESC d{};d.ByteWidth=d.StructureByteStride=4;d.Usage=D3D11_USAGE_DEFAULT;d.BindFlags=D3D11_BIND_UNORDERED_ACCESS;d.MiscFlags=D3D11_RESOURCE_MISC_BUFFER_STRUCTURED;check_hresult(device->CreateBuffer(&d,nullptr,differenceFlag.put()));check_hresult(device->CreateUnorderedAccessView(differenceFlag.get(),nullptr,differenceView.put()));d.Usage=D3D11_USAGE_STAGING;d.BindFlags=d.MiscFlags=d.StructureByteStride=0;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;check_hresult(device->CreateBuffer(&d,nullptr,differenceRead.put()));}
        unsigned clear[4]{};context->ClearUnorderedAccessViewUint(differenceView.get(),clear);ID3D11ShaderResourceView* views[]={sceneView.get(),lastView.get()};auto u=differenceView.get();context->CSSetShader(difference.get(),nullptr,0);context->CSSetShaderResources(0,2,views);context->CSSetUnorderedAccessViews(0,1,&u,nullptr);context->Dispatch((cfg.width+7)/8,(cfg.height+7)/8,1);views[0]=views[1]=nullptr;u=nullptr;context->CSSetShaderResources(0,2,views);context->CSSetUnorderedAccessViews(0,1,&u,nullptr);context->CopyResource(differenceRead.get(),differenceFlag.get());D3D11_MAPPED_SUBRESOURCE map{};check_hresult(context->Map(differenceRead.get(),0,D3D11_MAP_READ,0,&map));differenceBytes+=4;bool result=*(const unsigned*)map.pData!=0;context->Unmap(differenceRead.get(),0);return result;
    }
    void convert(bool previous=false){auto s=previous?lastView.get():sceneView.get();ID3D11UnorderedAccessView* u[]={yPlane.get(),uvPlane.get()};auto b=constants.get();context->CSSetShader(convertShader.get(),nullptr,0);context->CSSetShaderResources(0,1,&s);context->CSSetUnorderedAccessViews(0,2,u,nullptr);context->CSSetConstantBuffers(0,1,&b);context->Dispatch((cfg.width/2+7)/8,(cfg.height/2+7)/8,1);s=nullptr;u[0]=u[1]=nullptr;context->CSSetShaderResources(0,1,&s);context->CSSetUnorderedAccessViews(0,2,u,nullptr);context->Flush();}
    void encode(long long timestamp,bool force,bool previous=false){
        if(!encoder||(previous&&!lastReady))throw hresult_error(E_UNEXPECTED);
        if(!previous||!lastYuvReady){lastYuvReady=false;convert(previous);}
        NV_ENC_MAP_INPUT_RESOURCE map{};map.version=NV_ENC_MAP_INPUT_RESOURCE_VER;map.registeredResource=registered;nv(api.nvEncMapInputResource(encoder,&map));try{NV_ENC_PIC_PARAMS pic{};pic.version=NV_ENC_PIC_PARAMS_VER;pic.inputWidth=cfg.width;pic.inputHeight=cfg.height;pic.inputPitch=0;pic.inputBuffer=map.mappedResource;pic.bufferFmt=format;pic.outputBitstream=bitstream;pic.pictureStruct=NV_ENC_PIC_STRUCT_FRAME;pic.inputTimeStamp=timestamp;pic.frameIdx=sequence++;if(force)pic.encodePicFlags=NV_ENC_PIC_FLAG_FORCEIDR;unsigned char mastering[24]{};NV_ENC_SEI_PAYLOAD sei{};
if(cfg.hdr&&!cfg.hlg&&cfg.codec<2&&(sequence==1||force)){unsigned values[]={8500,39850,6550,2300,35400,14600,15635,16450};for(int i=0;i<8;i++){mastering[i*2]=(unsigned char)(values[i]>>8);mastering[i*2+1]=(unsigned char)values[i];}unsigned luminance=10000000;for(int i=0;i<4;i++)mastering[16+i]=(unsigned char)(luminance>>(24-i*8));mastering[23]=1;sei.payloadType=137;sei.payloadSize=24;sei.payload=mastering;if(cfg.codec==0){pic.codecPicParams.h264PicParams.seiPayloadArrayCnt=1;pic.codecPicParams.h264PicParams.seiPayloadArray=&sei;}else{pic.codecPicParams.hevcPicParams.seiPayloadArrayCnt=1;pic.codecPicParams.hevcPicParams.seiPayloadArray=&sei;}}
nv(api.nvEncEncodePicture(encoder,&pic));NV_ENC_LOCK_BITSTREAM lock{};lock.version=NV_ENC_LOCK_BITSTREAM_VER;lock.outputBitstream=bitstream;nv(api.nvEncLockBitstream(encoder,&lock));try{auto bytes=(const unsigned char*)lock.bitstreamBufferPtr;packet.assign(bytes,bytes+lock.bitstreamSizeInBytes);packetBytes+=packet.size();packetTime=lock.outputTimeStamp;packetKey=lock.pictureType==NV_ENC_PIC_TYPE_IDR||lock.pictureType==NV_ENC_PIC_TYPE_I;}catch(...){api.nvEncUnlockBitstream(encoder,bitstream);throw;}nv(api.nvEncUnlockBitstream(encoder,bitstream));}catch(...){api.nvEncUnmapInputResource(encoder,map.mappedResource);throw;}nv(api.nvEncUnmapInputResource(encoder,map.mappedResource));if(!previous){context->CopyResource(lastScene.get(),scene.get());lastReady=true;}lastYuvReady=true;}
};
thread_local std::wstring gpuVideoError;
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_error(wchar_t* text,int capacity){if(!text||capacity<1)return E_INVALIDARG;wcsncpy_s(text,capacity,gpuVideoError.c_str(),_TRUNCATE);return S_OK;}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_open(const GpuVideoConfig* cfg,GpuVideoPipeline** result){if(!cfg||!result)return E_INVALIDARG;*result=nullptr;try{auto p=std::make_unique<GpuVideoPipeline>();p->init(*cfg);*result=p.release();return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return E_FAIL;}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_open_b(const GpuVideoConfig* cfg,int bFrames,GpuVideoPipeline** result){if(!cfg||!result||bFrames<1)return E_INVALIDARG;*result=nullptr;try{auto p=std::make_unique<GpuVideoPipeline>();p->init(*cfg,bFrames);*result=p.release();return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return E_FAIL;}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_submit_b(GpuVideoPipeline* p,long long timestamp,int force,int repeat){if(!p)return E_INVALIDARG;try{p->submitDelayed(timestamp,force!=0,repeat!=0);return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return E_FAIL;}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_finish_b(GpuVideoPipeline* p){if(!p)return E_INVALIDARG;try{p->finishDelayed();return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return E_FAIL;}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_read_b(GpuVideoPipeline* p,unsigned char* output,int capacity,int* length,int* key,long long* timestamp){
    if(!p||!output||!length||!key||!timestamp)return E_INVALIDARG;
    try{
        if(!p->readDelayed())return S_FALSE;
        *length=(int)p->packet.size();*key=p->packetKey;*timestamp=p->packetTime;
        if(*length>capacity)return HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER);
        memcpy(output,p->packet.data(),*length);return S_OK;
    }catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return E_FAIL;}
}
extern "C" __declspec(dllexport) void __cdecl rr_gpu_video_close(GpuVideoPipeline* p){delete p;}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_upload(GpuVideoPipeline* p,const unsigned char* input,int length){if(!p||!input||length!=(long long)p->cfg.width*p->cfg.height*(p->cfg.hdr?8:4))return E_INVALIDARG;try{p->context->UpdateSubresource(p->scene.get(),0,nullptr,input,p->cfg.width*(p->cfg.hdr?8:4),0);p->rawUploads+=length;return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_retain_upload(GpuVideoPipeline* p){
    if(!p)return E_INVALIDARG;
    if(!p->uploadedBackground){
        D3D11_TEXTURE2D_DESC desc{};p->scene->GetDesc(&desc);desc.BindFlags=0;
        HRESULT hr=p->device->CreateTexture2D(&desc,nullptr,p->uploadedBackground.put());
        if(hr==E_OUTOFMEMORY)return S_FALSE; // The caller can re-upload the accepted CPU frame.
        if(FAILED(hr))return hr;
    }
    p->context->CopyResource(p->uploadedBackground.get(),p->scene.get());
    return S_OK;
}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_restore_upload(GpuVideoPipeline* p){
    if(!p||!p->uploadedBackground)return E_INVALIDARG;
    p->context->CopyResource(p->scene.get(),p->uploadedBackground.get());
    return S_OK;
}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_upload_region(GpuVideoPipeline* p,const unsigned char* input,int length,int width,int height){
    if(!p||!input||width<1||height<1||width>p->cfg.width||height>p->cfg.height)return E_INVALIDARG;
    int pixelBytes=p->cfg.hdr?8:4;
    if(length!=(long long)width*height*pixelBytes)return E_INVALIDARG;
    try{
        const float black[]={0,0,0,1};
        p->context->ClearRenderTargetView(p->sceneTarget.get(),black);
        D3D11_BOX source{0,0,0,(UINT)width,(UINT)height,1};
        p->context->UpdateSubresource(p->scene.get(),0,&source,input,width*pixelBytes,0);
        p->rawUploads+=length;
        return S_OK;
    }catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_encode(GpuVideoPipeline* p,long long timestamp,int force,unsigned char* output,int capacity,int* length,int* key){if(!p||!output||!length||!key)return E_INVALIDARG;try{p->encode(timestamp,force!=0);*length=(int)p->packet.size();*key=p->packetKey;if(*length>capacity)return HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER);memcpy(output,p->packet.data(),*length);return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return E_FAIL;}}

extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_packet(GpuVideoPipeline* p,unsigned char* output,int capacity){if(!p||!output||p->packet.size()>(size_t)capacity)return E_INVALIDARG;memcpy(output,p->packet.data(),p->packet.size());return S_OK;}

extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_capture_open(GpuVideoPipeline* p,int x,int y,int w,int h,int method,HWND window,int client,int diagnostic){if(!p)return E_INVALIDARG;try{auto c=std::make_unique<GpuVideoCapture>();c->init(p->device.get(),p->context.get(),x,y,w,h,method,window,client!=0,p->cfg.hdr!=0,diagnostic!=0);p->capture=std::move(c);return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_capture_read(GpuVideoPipeline* p){if(!p||!p->capture)return E_INVALIDARG;try{return p->capture->read();}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) void __cdecl rr_gpu_video_capture_accept(GpuVideoPipeline* p){if(p&&p->capture)p->capture->accept();}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_capture_composite_cursor(GpuVideoPipeline* p){return !p||!p->capture||p->capture->compositeCursor()?1:0;}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_capture_discard_before(GpuVideoPipeline* p,long long timestamp,int keepPrevious){if(!p||!p->capture||timestamp<0)return E_INVALIDARG;try{p->capture->discardBefore(timestamp,keepPrevious!=0);return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_capture_restore(GpuVideoPipeline* p){if(!p||!p->capture)return E_INVALIDARG;try{p->capture->restore(p->scene.get(),p->sceneTarget.get());return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_capture_move(GpuVideoPipeline* p,int x,int y){if(!p||!p->capture)return E_INVALIDARG;try{p->capture->move(x,y);return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) void __cdecl rr_gpu_video_capture_close(GpuVideoPipeline* p){if(p)p->capture=nullptr;}
extern "C" __declspec(dllexport) HMONITOR __cdecl rr_gpu_video_window_monitor(GpuVideoPipeline* p){return p&&p->capture&&p->capture->window?p->capture->monitor:nullptr;}

extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_layer(GpuVideoPipeline* p,int id,const unsigned char* data,int length,int stride,int left,int top,int w,int h,int x,int y,int opacity,double nits,int cursor){
 if(!p||id<0||id>=8||w<1||h<1||left<0||top<0||opacity<0||opacity>255||!std::isfinite(nits)||nits<=0||nits>10000||data&&((long long)(top+h-1)*stride+(left+w)*4>length))return E_INVALIDARG;
 try{if(!p->layers)p->layers=std::make_unique<GpuVideoLayers>(p->device.get(),p->context.get(),p->scene.get(),p->sceneTarget.get(),p->cfg.hdr!=0);p->layers->image(id,data,stride,left,top,w,h);if(data)p->overlayUploads+=(unsigned long long)w*h*4;if(cursor==2)return S_OK;p->layers->draw(id,x,y,w,h,opacity,nits,cursor==1);return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_repeat(GpuVideoPipeline* p,long long timestamp,int force,unsigned char* output,int capacity,int* length,int* key){if(!p||!output||!length||!key)return E_INVALIDARG;try{p->encode(timestamp,force!=0,true);*length=(int)p->packet.size();*key=p->packetKey;if(*length>capacity)return HRESULT_FROM_WIN32(ERROR_INSUFFICIENT_BUFFER);memcpy(output,p->packet.data(),*length);return S_OK;}catch(hresult_error const&e){gpuVideoError=e.message();return e.code();}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_scene_read(GpuVideoPipeline* p,unsigned char* output,int capacity){if(!p||!output||capacity!=(long long)p->cfg.width*p->cfg.height*(p->cfg.hdr?8:4))return E_INVALIDARG;try{D3D11_TEXTURE2D_DESC d{};p->scene->GetDesc(&d);d.Usage=D3D11_USAGE_STAGING;d.BindFlags=0;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;com_ptr<ID3D11Texture2D> staging;check_hresult(p->device->CreateTexture2D(&d,nullptr,staging.put()));p->context->CopyResource(staging.get(),p->scene.get());D3D11_MAPPED_SUBRESOURCE map{};check_hresult(p->context->Map(staging.get(),0,D3D11_MAP_READ,0,&map));int row=p->cfg.width*(p->cfg.hdr?8:4);for(int y=0;y<p->cfg.height;y++)memcpy(output+(size_t)y*row,(const unsigned char*)map.pData+(size_t)y*map.RowPitch,row);p->context->Unmap(staging.get(),0);p->rawDownloads+=capacity;return S_OK;}catch(...){return to_hresult();}}

extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_area_supported(GpuVideoPipeline* p,int x,int y,int w,int h,HWND window){if(!p)return E_INVALIDARG;try{RECT r{x,y,x+w,y+h};HMONITOR m=window?MonitorFromWindow(window,MONITOR_DEFAULTTONEAREST):MonitorFromRect(&r,MONITOR_DEFAULTTONULL);if(!m)return S_FALSE;com_ptr<IDXGIAdapter> adapter;check_hresult(p->device.as<IDXGIDevice>()->GetAdapter(adapter.put()));for(UINT i=0;;i++){com_ptr<IDXGIOutput> o;if(adapter->EnumOutputs(i,o.put())==DXGI_ERROR_NOT_FOUND)break;DXGI_OUTPUT_DESC d{};check_hresult(o->GetDesc(&d));if(d.Monitor==m&&d.Rotation==DXGI_MODE_ROTATION_IDENTITY&&(window||r.left>=d.DesktopCoordinates.left&&r.top>=d.DesktopCoordinates.top&&r.right<=d.DesktopCoordinates.right&&r.bottom<=d.DesktopCoordinates.bottom))return S_OK;}return S_FALSE;}catch(...){return to_hresult();}}

extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_changed(GpuVideoPipeline* p){if(!p)return E_INVALIDARG;try{return p->changed()?1:0;}catch(...){return to_hresult();}}

extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_yuv_read(GpuVideoPipeline* p,unsigned char* output,int capacity){int pixelBytes=p&&p->cfg.depth==10?2:1;if(!p||!output||capacity!=(long long)p->cfg.width*p->cfg.height*3/2*pixelBytes)return E_INVALIDARG;try{p->lastYuvReady=false;p->convert();D3D11_TEXTURE2D_DESC d{};p->yuv->GetDesc(&d);d.Usage=D3D11_USAGE_STAGING;d.BindFlags=0;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;com_ptr<ID3D11Texture2D> staging;check_hresult(p->device->CreateTexture2D(&d,nullptr,staging.put()));p->context->CopyResource(staging.get(),p->yuv.get());D3D11_MAPPED_SUBRESOURCE map{};check_hresult(p->context->Map(staging.get(),0,D3D11_MAP_READ,0,&map));int row=p->cfg.width*pixelBytes;for(int y=0;y<p->cfg.height*3/2;y++)memcpy(output+(size_t)y*row,(const unsigned char*)map.pData+(size_t)y*map.RowPitch,row);p->context->Unmap(staging.get(),0);p->rawDownloads+=capacity;return S_OK;}catch(...){return to_hresult();}}

extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_stats(GpuVideoPipeline* p,unsigned long long* values,int count){if(!p||!values||count!=6)return E_INVALIDARG;values[0]=p->rawUploads;values[1]=p->rawDownloads;values[2]=p->overlayUploads;values[3]=p->packetBytes;values[4]=p->differenceBytes;values[5]=p->sequence;return S_OK;}

extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_wait(GpuVideoPipeline* p,double seconds){if(!p||!std::isfinite(seconds))return E_INVALIDARG;try{if(!p->frameTimer){p->frameTimer=CreateWaitableTimerExW(nullptr,nullptr,CREATE_WAITABLE_TIMER_HIGH_RESOLUTION,TIMER_ALL_ACCESS);if(!p->frameTimer)p->frameTimer=CreateWaitableTimerW(nullptr,FALSE,nullptr);if(!p->frameTimer)throw_last_error();}LARGE_INTEGER due{};due.QuadPart=-(long long)((std::clamp)(seconds,.0001,.02)*10000000);check_bool(SetWaitableTimer(p->frameTimer,&due,0,nullptr,nullptr,FALSE));HANDLE handles[]={p->frameTimer,p->capture&&!p->capture->dxgi?p->capture->frameReady->handle:nullptr};DWORD result=WaitForMultipleObjects(handles[1]?2:1,handles,FALSE,25);if(result==WAIT_FAILED)throw_last_error();return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_gpu_video_pattern(GpuVideoPipeline* p,int frame){if(!p)return E_INVALIDARG;float phase=(frame%60)/60.f;float color[]={p->cfg.hdr?.3f+phase*3:.1f+phase*.7f,p->cfg.hdr?1.f:.4f,p->cfg.hdr?.6f:.7f,1};p->context->ClearRenderTargetView(p->sceneTarget.get(),color);return S_OK;}
