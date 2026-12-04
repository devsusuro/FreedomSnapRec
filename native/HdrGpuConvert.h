#include <d3dcompiler.h>
#include <d3d11_4.h>
#include <memory>
// HDR conversion only. CPU capture/composition and all SDR paths remain unchanged.
struct HdrGpuConvert {
    com_ptr<ID3D11Device> device;com_ptr<ID3D11DeviceContext> context;
    com_ptr<ID3D11ComputeShader> shader;com_ptr<ID3D11Buffer> input,output,readback,constants;
    com_ptr<ID3D11ShaderResourceView> srv;com_ptr<ID3D11UnorderedAccessView> uav;
    int width=0,height=0;bool fullChroma=false,packedP010=false,rowChroma=false;
    struct ReadSlot{com_ptr<ID3D11Buffer> buffer;com_ptr<ID3D11Query> ready;unsigned long long value=0;};
    ReadSlot slots[3];int readIndex=0,writeIndex=0,pending=0;bool asynchronous=false;
    com_ptr<ID3D11Fence> completionFence;com_ptr<ID3D11DeviceContext4> asyncContext;
    HANDLE readyEvent=nullptr;unsigned long long serial=0;
    ~HdrGpuConvert(){if(readyEvent)CloseHandle(readyEvent);}
    long long outputBytes() const{return (long long)width*height*(fullChroma?6:rowChroma?4:3);}
    void init(int w,int h,IDXGIAdapter* adapter=nullptr,bool useFullChroma=false,bool useHlg=false,bool useP010=false,bool use422=false){
        if(w<2||h<2||(w&1)||(h&1)||w>16384||h>16384||(long long)w*h*(useFullChroma?12:8)>INT_MAX)throw hresult_error(E_INVALIDARG);
        if(useP010&&useFullChroma)throw hresult_error(E_INVALIDARG);
        rowChroma=use422;width=w;height=h;fullChroma=useFullChroma;packedP010=useP010;D3D_FEATURE_LEVEL level;
        check_hresult(D3D11CreateDevice(adapter,adapter?D3D_DRIVER_TYPE_UNKNOWN:D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,device.put(),&level,context.put()));
        if(level<D3D_FEATURE_LEVEL_11_0)throw hresult_error(E_NOTIMPL);
        context.as<ID3D11Multithread>()->SetMultithreadProtected(TRUE);
        const char* code=R"hlsl(
ByteAddressBuffer source : register(t0);
RWStructuredBuffer<uint> target : register(u0);
cbuffer Dimensions : register(b0) {uint width;uint height;uint fullChroma;uint useHlg;};
float pq(float n){float p=pow(saturate(n/10000.0),2610.0/16384.0);return n<=0?0:pow((3424.0/4096.0+2413.0/128.0*p)/(1+2392.0/128.0*p),2523.0/32.0);}
float hlg(float v){v=saturate(v);return v<=1.0/12.0?sqrt(3*v):.17883277*log(12*v-.28466892)+.55991073;}
uint quant(float value,float lo,float hi){return (uint)clamp(floor(value+0.5),lo,hi);}
[numthreads(8,8,1)]void main(uint3 id:SV_DispatchThreadID){
 uint x=id.x*2,y=id.y*2;if(x>=width||y>=height)return;
 float cb=0,cr=0;bool packed=(fullChroma&2)!=0,allChroma=(fullChroma&1)!=0,rows=(fullChroma&4)!=0;
 [unroll]for(uint dy=0;dy<2;dy++){uint ypair=0;float rowCb=0,rowCr=0;
 [unroll]for(uint dx=0;dx<2;dx++){
  uint pixel=(y+dy)*width+x+dx;uint2 v=source.Load2(pixel*8);
  float3 rgb=float3(f16tof32(v.x&65535),f16tof32(v.x>>16),f16tof32(v.y&65535));
  float3 linearColor=float3(dot(rgb,float3(.627403895934699,.329283038377883,.043313065687418)),dot(rgb,float3(.069097289358232,.919540395075459,.011362315566309)),dot(rgb,float3(.016391438875150,.088013307877226,.895595253247624)));
  float3 c;
  if(useHlg){
    float luminance=dot(linearColor,float3(.2627,.6780,.0593));
    float scale=luminance>0?.08*pow(luminance*.08,1.0/1.2-1.0):0;
    c=float3(hlg(linearColor.r*scale),hlg(linearColor.g*scale),hlg(linearColor.b*scale));
  }else c=float3(pq(80*linearColor.r),pq(80*linearColor.g),pq(80*linearColor.b));
  float l=dot(c,float3(.2627,.6780,.0593));uint ycode=quant(64+876*l,64,940);
  if(packed)ypair|=(ycode<<6)<<(dx*16);else target[pixel]=ycode;
  float u=(c.b-l)/(2*(1-.0593)),chromaV=(c.r-l)/(2*(1-.2627));
  if(allChroma){uint pixels=width*height;target[pixels+pixel]=quant(512+896*u,64,960);target[2*pixels+pixel]=quant(512+896*chromaV,64,960);}
  else{cb+=u;cr+=chromaV;rowCb+=u;rowCr+=chromaV;}
 }if(packed)target[((y+dy)*width+x)/2]=ypair;
 if(rows){uint p=width*height,k=(y+dy)*(width/2)+id.x;uint ucode=quant(512+896*rowCb/2,64,960),vcode=quant(512+896*rowCr/2,64,960);if(packed)target[p/2+k]=(ucode<<6)|(vcode<<22);else{target[p+k]=ucode;target[p+p/2+k]=vcode;}}
 }
 if(allChroma||rows)return;
 uint p=width*height,k=id.y*(width/2)+id.x;
 uint ucode=quant(512+896*cb/4,64,960),vcode=quant(512+896*cr/4,64,960);
 if(packed)target[p/2+k]=(ucode<<6)|(vcode<<22);
 else{target[p+k]=ucode;target[p+p/4+k]=vcode;}
})hlsl";
        com_ptr<ID3DBlob> blob,errors;check_hresult(D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"main","cs_5_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,blob.put(),errors.put()));
        check_hresult(device->CreateComputeShader(blob->GetBufferPointer(),blob->GetBufferSize(),nullptr,shader.put()));
        D3D11_BUFFER_DESC d{};d.ByteWidth=w*h*8;d.Usage=D3D11_USAGE_DEFAULT;d.BindFlags=D3D11_BIND_SHADER_RESOURCE;d.MiscFlags=D3D11_RESOURCE_MISC_BUFFER_ALLOW_RAW_VIEWS;
        check_hresult(device->CreateBuffer(&d,nullptr,input.put()));
        D3D11_SHADER_RESOURCE_VIEW_DESC sd{};sd.Format=DXGI_FORMAT_R32_TYPELESS;sd.ViewDimension=D3D11_SRV_DIMENSION_BUFFEREX;sd.BufferEx.NumElements=d.ByteWidth/4;sd.BufferEx.Flags=D3D11_BUFFEREX_SRV_FLAG_RAW;
        check_hresult(device->CreateShaderResourceView(input.get(),&sd,srv.put()));
        d.ByteWidth=static_cast<UINT>(outputBytes()*(packedP010?1:2));d.BindFlags=D3D11_BIND_UNORDERED_ACCESS;d.MiscFlags=D3D11_RESOURCE_MISC_BUFFER_STRUCTURED;d.StructureByteStride=4;
        check_hresult(device->CreateBuffer(&d,nullptr,output.put()));check_hresult(device->CreateUnorderedAccessView(output.get(),nullptr,uav.put()));
        d.Usage=D3D11_USAGE_STAGING;d.BindFlags=d.MiscFlags=0;d.StructureByteStride=0;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;check_hresult(device->CreateBuffer(&d,nullptr,readback.put()));
        d={};d.ByteWidth=16;d.Usage=D3D11_USAGE_IMMUTABLE;d.BindFlags=D3D11_BIND_CONSTANT_BUFFER;unsigned int dims[4]={(unsigned int)w,(unsigned int)h,(fullChroma?1u:0u)|(packedP010?2u:0u)|(rowChroma?4u:0u),useHlg?1u:0u};D3D11_SUBRESOURCE_DATA data{dims,0,0};check_hresult(device->CreateBuffer(&d,&data,constants.put()));
    }
    void dispatch(const unsigned char* src){
        context->UpdateSubresource(input.get(),0,nullptr,src,0,0);auto s=srv.get();auto u=uav.get();auto c=constants.get();
        context->CSSetShader(shader.get(),nullptr,0);context->CSSetShaderResources(0,1,&s);context->CSSetUnorderedAccessViews(0,1,&u,nullptr);context->CSSetConstantBuffers(0,1,&c);
        context->Dispatch((width/2+7)/8,(height/2+7)/8,1);
        s=nullptr;u=nullptr;context->CSSetShaderResources(0,1,&s);context->CSSetUnorderedAccessViews(0,1,&u,nullptr);
    }
    void copyMapped(const D3D11_MAPPED_SUBRESOURCE& map,unsigned short* dest){
        if(packedP010)memcpy(dest,map.pData,(size_t)outputBytes());
        else{auto values=(const unsigned int*)map.pData;for(size_t i=0,n=(size_t)outputBytes()/2;i<n;i++)dest[i]=(unsigned short)values[i];}
    }
    void convert(const unsigned char* src,unsigned short* dest){
        if(pending)throw hresult_error(E_UNEXPECTED);
        dispatch(src);context->CopyResource(readback.get(),output.get());
        D3D11_MAPPED_SUBRESOURCE map{};check_hresult(context->Map(readback.get(),0,D3D11_MAP_READ,0,&map));
        copyMapped(map,dest);context->Unmap(readback.get(),0);
    }
    void enableAsync(){
        if(asynchronous)return;
        D3D11_BUFFER_DESC desc{};readback->GetDesc(&desc);
        D3D11_QUERY_DESC query{D3D11_QUERY_EVENT,0};
        ReadSlot prepared[3];
        for(int i=0;i<3;i++){if(i==0)prepared[i].buffer=readback;else check_hresult(device->CreateBuffer(&desc,nullptr,prepared[i].buffer.put()));check_hresult(device->CreateQuery(&query,prepared[i].ready.put()));}
        auto extendedDevice=device.as<ID3D11Device5>();auto extendedContext=context.as<ID3D11DeviceContext4>();
        com_ptr<ID3D11Fence> fence;check_hresult(extendedDevice->CreateFence(0,D3D11_FENCE_FLAG_NONE,__uuidof(ID3D11Fence),fence.put_void()));
        HANDLE event=CreateEventW(nullptr,FALSE,FALSE,nullptr);if(!event)throw_last_error();
        for(int i=0;i<3;i++)slots[i]=std::move(prepared[i]);
        completionFence=std::move(fence);asyncContext=std::move(extendedContext);readyEvent=event;asynchronous=true;
    }
    HRESULT submit(const unsigned char* src){
        if(!asynchronous)return E_UNEXPECTED;if(pending==3)return S_FALSE;
        auto& slot=slots[writeIndex];dispatch(src);context->CopyResource(slot.buffer.get(),output.get());context->End(slot.ready.get());slot.value=++serial;check_hresult(asyncContext->Signal(completionFence.get(),slot.value));
        // The recorder may now wait for another capture frame. Submit even without Present/Map.
        context->Flush();writeIndex=(writeIndex+1)%3;pending++;return S_OK;
    }
    HANDLE waitHandle(){
        if(!asynchronous||!pending)throw hresult_error(E_UNEXPECTED);
        if(!ResetEvent(readyEvent))throw_last_error();
        check_hresult(completionFence->SetEventOnCompletion(slots[readIndex].value,readyEvent));return readyEvent;
    }
    HRESULT tryRead(unsigned short* dest){
        if(!asynchronous)return E_UNEXPECTED;if(!pending)return S_FALSE;
        auto& slot=slots[readIndex];HRESULT hr=context->GetData(slot.ready.get(),nullptr,0,D3D11_ASYNC_GETDATA_DONOTFLUSH);
        if(hr==S_FALSE)return S_FALSE;check_hresult(hr);
        D3D11_MAPPED_SUBRESOURCE map{};hr=context->Map(slot.buffer.get(),0,D3D11_MAP_READ,D3D11_MAP_FLAG_DO_NOT_WAIT,&map);
        if(hr==DXGI_ERROR_WAS_STILL_DRAWING)return S_FALSE;check_hresult(hr);
        copyMapped(map,dest);context->Unmap(slot.buffer.get(),0);readIndex=(readIndex+1)%3;pending--;return S_OK;
    }
};
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_open_p010(int w,int h,int selectAdapter,unsigned int low,int high,int hlg,HdrGpuConvert** result){
    if(!result)return E_INVALIDARG;*result=nullptr;
    try{com_ptr<IDXGIAdapter> adapter;if(selectAdapter){com_ptr<IDXGIFactory4> factory;check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory4),factory.put_void()));check_hresult(factory->EnumAdapterByLuid(LUID{low,high},__uuidof(IDXGIAdapter),adapter.put_void()));}
        auto p=std::make_unique<HdrGpuConvert>();p->init(w,h,adapter.get(),false,hlg!=0,true);*result=p.release();return S_OK;
    }catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_open(int w,int h,HdrGpuConvert** result){if(!result)return E_INVALIDARG;*result=nullptr;try{auto p=std::make_unique<HdrGpuConvert>();p->init(w,h);*result=p.release();return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_open_adapter(int w,int h,unsigned int low,int high,HdrGpuConvert** result){
    if(!result)return E_INVALIDARG;
    *result=nullptr;
    try{
        com_ptr<IDXGIFactory4> factory;
        check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory4),factory.put_void()));
        com_ptr<IDXGIAdapter> adapter;
        check_hresult(factory->EnumAdapterByLuid(LUID{low,high},__uuidof(IDXGIAdapter),adapter.put_void()));
        auto converter=std::make_unique<HdrGpuConvert>();
        converter->init(w,h,adapter.get());
        *result=converter.release();
        return S_OK;
    }catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_open_444(int w,int h,int selectAdapter,unsigned int low,int high,HdrGpuConvert** result){
    if(!result)return E_INVALIDARG;
    *result=nullptr;
    try{
        com_ptr<IDXGIAdapter> adapter;
        if(selectAdapter){
            com_ptr<IDXGIFactory4> factory;
            check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory4),factory.put_void()));
            check_hresult(factory->EnumAdapterByLuid(LUID{low,high},__uuidof(IDXGIAdapter),adapter.put_void()));
        }
        auto converter=std::make_unique<HdrGpuConvert>();
        converter->init(w,h,adapter.get(),true);
        *result=converter.release();
        return S_OK;
    }catch(...){return to_hresult();}
}
static int open_hdr_gpu_hlg(int w,int h,int selectAdapter,unsigned int low,int high,bool fullChroma,HdrGpuConvert** result){
    if(!result)return E_INVALIDARG;
    *result=nullptr;
    try{
        com_ptr<IDXGIAdapter> adapter;
        if(selectAdapter){
            com_ptr<IDXGIFactory4> factory;
            check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory4),factory.put_void()));
            check_hresult(factory->EnumAdapterByLuid(LUID{low,high},__uuidof(IDXGIAdapter),adapter.put_void()));
        }
        auto converter=std::make_unique<HdrGpuConvert>();
        converter->init(w,h,adapter.get(),fullChroma,true);
        *result=converter.release();
        return S_OK;
    }catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_open_hlg(int w,int h,int selectAdapter,unsigned int low,int high,HdrGpuConvert** result){
    return open_hdr_gpu_hlg(w,h,selectAdapter,low,high,false,result);
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_open_hlg_444(int w,int h,int selectAdapter,unsigned int low,int high,HdrGpuConvert** result){
    return open_hdr_gpu_hlg(w,h,selectAdapter,low,high,true,result);
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_default_adapter(wchar_t* name,int count){
    if(!name||count<1)return E_INVALIDARG;
    try{
        com_ptr<ID3D11Device> device;
        check_hresult(D3D11CreateDevice(nullptr,D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,device.put(),nullptr,nullptr));
        com_ptr<IDXGIAdapter> adapter;
        check_hresult(device.as<IDXGIDevice>()->GetAdapter(adapter.put()));
        DXGI_ADAPTER_DESC desc{};
        check_hresult(adapter->GetDesc(&desc));
        wcsncpy_s(name,count,desc.Description,_TRUNCATE);
        return S_OK;
    }catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_convert(HdrGpuConvert* c,const unsigned char* src,int length,unsigned short* dest,int capacity){if(!c||!src||!dest||(long long)c->width*c->height*8!=length||c->outputBytes()>capacity)return E_INVALIDARG;try{c->convert(src,dest);return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) void __cdecl rr_hdr_gpu_close(HdrGpuConvert* c){delete c;}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_adapter(HdrGpuConvert* c,wchar_t* name,int count){if(!c||!name||count<1)return E_INVALIDARG;try{com_ptr<IDXGIAdapter> adapter;check_hresult(c->device.as<IDXGIDevice>()->GetAdapter(adapter.put()));DXGI_ADAPTER_DESC desc{};check_hresult(adapter->GetDesc(&desc));wcsncpy_s(name,count,desc.Description,_TRUNCATE);return S_OK;}catch(...){return to_hresult();}}

extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_enable_async(HdrGpuConvert* c){if(!c)return E_INVALIDARG;try{c->enableAsync();return S_OK;}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_submit(HdrGpuConvert* c,const unsigned char* src,int length){if(!c||!src||(long long)c->width*c->height*8!=length)return E_INVALIDARG;try{return c->submit(src);}catch(...){return to_hresult();}}
extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_try_read(HdrGpuConvert* c,unsigned short* dest,int capacity){if(!c||!dest||c->outputBytes()>capacity)return E_INVALIDARG;try{return c->tryRead(dest);}catch(...){return to_hresult();}}

extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_vendor(HdrGpuConvert* c,unsigned int* vendor){
    if(!c||!vendor)return E_INVALIDARG;
    try{com_ptr<IDXGIAdapter> adapter;check_hresult(c->device.as<IDXGIDevice>()->GetAdapter(adapter.put()));DXGI_ADAPTER_DESC desc{};check_hresult(adapter->GetDesc(&desc));*vendor=desc.VendorId;return S_OK;}catch(...){return to_hresult();}
}

extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_wait_handle(HdrGpuConvert* c,void** result){if(!c||!result)return E_INVALIDARG;*result=nullptr;try{*result=c->waitHandle();return S_OK;}catch(...){return to_hresult();}}

extern "C" __declspec(dllexport) int __cdecl rr_hdr_gpu_open_422(int w,int h,int selectAdapter,unsigned int low,int high,int hlg,int packed,HdrGpuConvert** result){
 if(!result)return E_INVALIDARG;*result=nullptr;
 try{com_ptr<IDXGIAdapter> adapter;if(selectAdapter){com_ptr<IDXGIFactory4> factory;check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory4),factory.put_void()));check_hresult(factory->EnumAdapterByLuid(LUID{low,high},__uuidof(IDXGIAdapter),adapter.put_void()));}
 auto p=std::make_unique<HdrGpuConvert>();p->init(w,h,adapter.get(),false,hlg!=0,packed!=0,true);*result=p.release();return S_OK;}catch(...){return to_hresult();}
}
