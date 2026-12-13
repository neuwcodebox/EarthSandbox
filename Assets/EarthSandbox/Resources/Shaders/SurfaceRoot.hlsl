// Match the rendered and collision triangle, even at the centre of a quad.
Texture2D<float> _ESHeight,_ESBed;
Texture2D _ESTrails;
SamplerState sampler_ESTrails;

float ContactHeight(float2 root,out float2 slope,out float disturbed)
{
    float2 grid=clamp((root+_ESDomain.x)*2,0,_ESDomain.y*2-.001);
    int2 cell=(int2)floor(grid);
    float2 uv=frac(grid);
    int farCorner=uv.x+uv.y>1 ? 1 : 0;
    int2 corner=cell+farCorner;
    int2 x=cell+int2(1-farCorner,farCorner);
    int2 z=cell+int2(farCorner,1-farCorner);
    float2 blend=farCorner!=0 ? 1-uv : uv;
    float3 weight=float3(1-blend.x-blend.y,blend);
    float3 surface=float3(_ESHeight.Load(int3(corner,0)),_ESHeight.Load(int3(x,0)),_ESHeight.Load(int3(z,0)));
    float3 bed=float3(_ESBed.Load(int3(corner,0)),_ESBed.Load(int3(x,0)),_ESBed.Load(int3(z,0)));
    disturbed=abs(dot(surface-bed,weight));
    slope=(surface.yz-surface.x)*(farCorner!=0 ? -2 : 2);
    return dot(surface,weight);
}
