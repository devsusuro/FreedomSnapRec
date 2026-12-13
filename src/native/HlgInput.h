// P010 HLG (BT.2020 NCL, top-left chroma) -> opaque FP16 scRGB.
// Uses a compute shader rather than vendor-specific HLG video processor support.
struct HlgInput {
    com_ptr<ID3D11Device> device;com_ptr<ID3D11DeviceContext> context;
    com_ptr<ID3D11ComputeShader> shader;com_ptr<ID3D11Buffer> input,output,readback,constants;
    com_ptr<ID3D11ShaderResourceView> srv;com_ptr<ID3D11UnorderedAccessView> uav;
    int width{},height{};
    void init(int w,int h,IDXGIAdapter* adapter){
        if(w<16||h<16||w>16384||h>16384||(w&1)||(h&1)||(long long)w*h*8>512ll*1024*1024)throw hresult_error(E_INVALIDARG);
        width=w;height=h;D3D_FEATURE_LEVEL level;
        check_hresult(D3D11CreateDevice(adapter,adapter?D3D_DRIVER_TYPE_UNKNOWN:D3D_DRIVER_TYPE_HARDWARE,nullptr,0,nullptr,0,D3D11_SDK_VERSION,device.put(),&level,context.put()));
        if(level<D3D_FEATURE_LEVEL_11_0)throw hresult_error(E_NOTIMPL);
        context.as<ID3D11Multithread>()->SetMultithreadProtected(TRUE);
        const char* code=R"hlsl(
ByteAddressBuffer source:register(t0);RWStructuredBuffer<uint2> target:register(u0);
cbuffer Dimensions:register(b0){uint width;uint height;uint fullRange;uint unused;};
uint sample10(uint i){uint v=source.Load((i/2)*4);return ((i&1)?v>>16:v&65535)>>6;}
float inverseHlg(float v){v=saturate(v);return v<=.5?v*v/3:(exp((v-.55991073)/.17883277)+.28466892)/12;}
[numthreads(8,8,1)]void main(uint3 id:SV_DispatchThreadID){
 if(id.x>=width||id.y>=height)return;
 uint p=id.y*width+id.x,uv=width*height+(id.y/2)*width+(id.x&~1u);
 float y=(float(sample10(p))-(fullRange?0:64))/(fullRange?1023:876);
 float u=(float(sample10(uv))-512)/(fullRange?1023:896),v=(float(sample10(uv+1))-512)/(fullRange?1023:896);
 float3 rgb=float3(inverseHlg(y+1.4746*v),inverseHlg(y-(.2627*1.4746/.6780)*v-(.0593*1.8814/.6780)*u),inverseHlg(y+1.8814*u));
 float l=dot(rgb,float3(.2627,.6780,.0593));rgb*=l>0?12.5*pow(l,.2):0;
 float3 c=float3(dot(rgb,float3(1.6604910021,-.5876411388,-.0728498633)),dot(rgb,float3(-.1245504745,1.1328998971,-.0083494226)),dot(rgb,float3(-.0181507634,-.1005788980,1.1187296614)));
 target[p]=uint2(f32tof16(c.r)|(f32tof16(c.g)<<16),f32tof16(c.b)|(0x3c00u<<16));
})hlsl";
        com_ptr<ID3DBlob> blob,errors;check_hresult(D3DCompile(code,strlen(code),nullptr,nullptr,nullptr,"main","cs_5_0",D3DCOMPILE_OPTIMIZATION_LEVEL3,0,blob.put(),errors.put()));
        check_hresult(device->CreateComputeShader(blob->GetBufferPointer(),blob->GetBufferSize(),nullptr,shader.put()));
        D3D11_BUFFER_DESC d{};d.ByteWidth=w*h*3;d.Usage=D3D11_USAGE_DEFAULT;d.BindFlags=D3D11_BIND_SHADER_RESOURCE;d.MiscFlags=D3D11_RESOURCE_MISC_BUFFER_ALLOW_RAW_VIEWS;check_hresult(device->CreateBuffer(&d,nullptr,input.put()));
        D3D11_SHADER_RESOURCE_VIEW_DESC sd{};sd.Format=DXGI_FORMAT_R32_TYPELESS;sd.ViewDimension=D3D11_SRV_DIMENSION_BUFFEREX;sd.BufferEx.NumElements=d.ByteWidth/4;sd.BufferEx.Flags=D3D11_BUFFEREX_SRV_FLAG_RAW;check_hresult(device->CreateShaderResourceView(input.get(),&sd,srv.put()));
        d.ByteWidth=w*h*8;d.BindFlags=D3D11_BIND_UNORDERED_ACCESS;d.MiscFlags=D3D11_RESOURCE_MISC_BUFFER_STRUCTURED;d.StructureByteStride=8;check_hresult(device->CreateBuffer(&d,nullptr,output.put()));check_hresult(device->CreateUnorderedAccessView(output.get(),nullptr,uav.put()));
        d.Usage=D3D11_USAGE_STAGING;d.BindFlags=d.MiscFlags=d.StructureByteStride=0;d.CPUAccessFlags=D3D11_CPU_ACCESS_READ;check_hresult(device->CreateBuffer(&d,nullptr,readback.put()));
        d={};d.ByteWidth=16;d.Usage=D3D11_USAGE_DEFAULT;d.BindFlags=D3D11_BIND_CONSTANT_BUFFER;check_hresult(device->CreateBuffer(&d,nullptr,constants.put()));
    }
    void convert(const unsigned char* src,unsigned char* dest,int full){
        UINT dims[4]={(UINT)width,(UINT)height,full?1u:0u,0};context->UpdateSubresource(constants.get(),0,nullptr,dims,0,0);context->UpdateSubresource(input.get(),0,nullptr,src,0,0);
        auto s=srv.get();auto u=uav.get();auto c=constants.get();context->CSSetShader(shader.get(),nullptr,0);context->CSSetShaderResources(0,1,&s);context->CSSetUnorderedAccessViews(0,1,&u,nullptr);context->CSSetConstantBuffers(0,1,&c);
        context->Dispatch((width+7)/8,(height+7)/8,1);s=nullptr;u=nullptr;context->CSSetShaderResources(0,1,&s);context->CSSetUnorderedAccessViews(0,1,&u,nullptr);
        context->CopyResource(readback.get(),output.get());D3D11_MAPPED_SUBRESOURCE map{};check_hresult(context->Map(readback.get(),0,D3D11_MAP_READ,0,&map));memcpy(dest,map.pData,(size_t)width*height*8);context->Unmap(readback.get(),0);
    }
};
extern "C" __declspec(dllexport) int __cdecl rr_hlg_input_open(int w,int h,int selected,unsigned int low,int high,HlgInput** result){
    if(!result)return E_INVALIDARG;*result=nullptr;
    try{com_ptr<IDXGIAdapter> adapter;if(selected){com_ptr<IDXGIFactory4> factory;check_hresult(CreateDXGIFactory1(__uuidof(IDXGIFactory4),factory.put_void()));check_hresult(factory->EnumAdapterByLuid(LUID{low,high},__uuidof(IDXGIAdapter),adapter.put_void()));}
        auto p=std::make_unique<HlgInput>();p->init(w,h,adapter.get());*result=p.release();return S_OK;
    }catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) int __cdecl rr_hlg_input_convert(HlgInput* p,const unsigned char* src,int length,int full,unsigned char* dest,int capacity){
    if(!p||!src||!dest||length!=(long long)p->width*p->height*3||capacity!=(long long)p->width*p->height*8||(full!=0&&full!=1))return E_INVALIDARG;
    try{p->convert(src,dest,full);return S_OK;}catch(...){return to_hresult();}
}
extern "C" __declspec(dllexport) void __cdecl rr_hlg_input_close(HlgInput* p){delete p;}
