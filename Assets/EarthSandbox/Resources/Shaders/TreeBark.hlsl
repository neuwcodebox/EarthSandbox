// The unit mesh and the split convex pieces use the same direction and height.
Texture2D _ESBark, _ESBarkN;
SamplerState sampler_ESBark;

float3 ForestBark(float2 uv,float h,float variation,out float2 facets)
{
    float2 bark=uv+float2(0,variation*3.1);
    float3 col=_ESBark.Sample(sampler_ESBark,bark).rgb*1.34;
    facets=_ESBarkN.Sample(sampler_ESBark,bark).xy*2-1;
    float split=CloudNoise(bark*float2(.124,.07),.62).r;
    float low=1-smoothstep(.016,.145,h);
    float moss=smoothstep(.48,.79,split+.11*(.5-facets.y))*low;
    float3 green=col.g*float3(.73,1.23,.29)+float3(.013,.021,.007);
    col=lerp(col,green,.65*moss);
    return col*lerp(.84,1.11,variation);
}
