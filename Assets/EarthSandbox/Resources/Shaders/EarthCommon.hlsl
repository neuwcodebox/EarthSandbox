#ifndef ES_COMMON
#define ES_COMMON

#include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/ShaderLibrary/ShaderVariables.hlsl"
#define PUNCTUAL_SHADOW_LOW
#define DIRECTIONAL_SHADOW_LOW
#define AREA_SHADOW_LOW
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Lighting/Lighting.hlsl"
#include "Packages/com.unity.render-pipelines.high-definition/Runtime/Material/NormalBuffer.hlsl"

float4 _ESView; // t, submerged, wind xz
float4 _ESSeason;
float3 _Sunward;
Texture2D<float4> _ESWater;
SamplerState sampler_ESWater;

float2 BasinUV(float2 p)
{
    return p / 385.0 + .5;
}

float4 WaterAt(float2 p)
{
    return _ESWater.SampleLevel(sampler_ESWater, BasinUV(p), 0);
}

float Hash21(float2 p)
{
    float3 p3 = frac(p.xyx * float3(.1031,.1030,.0973));
    p3 += dot(p3,p3.yzx + 33.33);
    return frac((p3.x+p3.y)*p3.z);
}

float Noise(float2 p)
{
    float2 cell = floor(p);
    float2 w = frac(p);
    w *= w * (3.0 - 2.0 * w);
    return lerp(lerp(Hash21(cell), Hash21(cell + float2(1,0)), w.x),
                lerp(Hash21(cell + float2(0,1)), Hash21(cell + 1.0), w.x), w.y);
}

float SunMask(float3 relativeWS, float3 normal, float2 pixel)
{
    if (_DirectionalLightCount == 0 || _DirectionalLightDatas[0].shadowIndex < 0) return 1;
    HDShadowContext ctx = InitShadowContext();
    return GetDirectionalShadowAttenuation(ctx, pixel, relativeWS, normal,
        _DirectionalLightDatas[0].shadowIndex, _Sunward);
}

float4 PackNormalES(float3 n)
{
    float4 output;
    NormalData data;
    data.normalWS = normalize(n);
    data.perceptualRoughness = .74;
    EncodeIntoNormalBuffer(data, output);
    return output;
}

float3 SurfaceLight(float3 albedo, float3 n, float3 baseNormal, float3 relativeWS, float2 pixel, float ao, float wet)
{
    float3 w = GetAbsolutePositionWS(relativeWS);
    float3 v = normalize(-relativeWS);
    float shadow = SunMask(relativeWS, baseNormal, pixel);
    float ndl = saturate(dot(n, _Sunward));
    float3 halfDir = normalize(v + _Sunward);
    float ssao = 1 - LOAD_TEXTURE2D_X(_AmbientOcclusionTexture, (uint2)pixel).x;
    float up = saturate(n.y * .5 + .5);
    float3 indirect = lerp(float3(.108,.086,.072), float3(.22,.312,.43), up * up) * ao * ssao;
    float3 direct = float3(1.76,1.48,1.14) * shadow * lerp(.7,1,ssao);
    float shine = pow(saturate(dot(n, halfDir)), lerp(18, 100, wet));
    float3 c = albedo * (indirect + ndl * direct) + shine * lerp(.009,.22,wet) * ndl * direct;
    if (_ESView.y > .5)
    {
        float fog = 1 - exp(-length(relativeWS) * .085);
        c = lerp(c * float3(.49,.87,.86), float3(.024,.112,.121), fog);
    }
    else
    {
        float d = max(0, length(relativeWS) - 22);
        float3 haze = float3(.34,.475,.615) + .18 * pow(saturate(dot(-v,_Sunward)),4);
        float path = d * lerp(.00122,.00069, saturate(w.y / 250));
        c = lerp(c, haze, 1 - exp(-path * float3(.94,1,1.18)));
    }
    return c;
}

#endif
