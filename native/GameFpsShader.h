#pragma once
namespace gamefps {
// UI raster is straight-alpha sRGB. HDR UI white is 203 cd/m2; scRGB uses 80 cd/m2 per unit.
inline const char* Shader=R"(
cbuffer Parameters:register(b0){float4 rect;float opacity;float colorMode;float2 origin;};
struct Vertex{float4 pos:SV_Position;float2 uv:TEXCOORD0;};
Vertex VS(uint id:SV_VertexID){float2 uv[6]={float2(0,0),float2(1,0),float2(0,1),float2(0,1),float2(1,0),float2(1,1)};Vertex v;v.uv=uv[id];v.pos=float4(rect.xy+uv[id]*rect.zw,0,1);return v;}
Texture2D image:register(t0);Texture2D background:register(t1);SamplerState sampleImage:register(s0);
float3 linear709(float3 c){return lerp(c/12.92,pow((c+.055)/1.055,2.4),step(.04045,c));}
float3 pqDecode(float3 c){float3 p=pow(max(c,0),1.0/(2523.0/32.0));return 10000*pow(max(p-3424.0/4096.0,0)/max(2413.0/128.0-2392.0/128.0*p,1e-6),1.0/(2610.0/16384.0));}
float3 pqEncode(float3 c){float3 p=pow(saturate(c/10000),2610.0/16384.0);return pow((3424.0/4096.0+2413.0/128.0*p)/(1+2392.0/128.0*p),2523.0/32.0);}
float4 PS(Vertex v):SV_Target{float4 c=image.Sample(sampleImage,v.uv);c.a*=opacity;
 if(colorMode==1)c.rgb=linear709(c.rgb);
 if(colorMode==2)c.rgb=linear709(c.rgb)*(203.0/80.0);
 if(colorMode==3){float4 b=background.Load(int3(int2(v.pos.xy)-int2(origin),0));float3 ui=linear709(c.rgb);ui=mul(float3x3(.6274039,.3292830,.0433131,.0690973,.9195404,.0113623,.0163914,.0880133,.8955953),ui)*203.0;c.rgb=pqEncode(lerp(pqDecode(b.rgb),ui,c.a));c.a=1;}
 return c;}
)";
}
