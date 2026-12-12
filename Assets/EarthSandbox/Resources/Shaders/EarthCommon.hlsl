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
float4 _ESCloud; // advected offset, cloud cover, precipitation
float4 _ESShower;
float4 _ESSky; // humidity, precipitation at the eye, background flow
Texture2D _ESFractus, _ESWind, _ESWaveWind;
SamplerState sampler_ESFractus, sampler_ESWind;

float4 AirAt(float2 p)
{
    return _ESWind.SampleLevel(sampler_ESWind,p/388.0+.5,0);
}

float2 WindOnWater(float2 p)
{
    return _ESWaveWind.SampleLevel(sampler_ESWind,p/388.0+.5,0).xy;
}

float ShowerAt(float2 p)
{
    return _ESShower.w * (1-smoothstep(.35,1.2,length(p-_ESShower.xy)/max(6,_ESShower.z)));
}

float3 CloudNoise(float2 p, float level)
{
    return _ESFractus.SampleLevel(sampler_ESFractus,p,level).rgb;
}

float CloudShade(float3 world)
{
    float h = 725-world.y;
    float2 p = world.xz + _Sunward.xz*h/max(.25,_Sunward.y);
    float2 uv = (p-_ESCloud.xy)*.00043;
    float f = CloudNoise(uv,1.8).x;
    float shadow = .37*smoothstep(.77,.98,f+.51*_ESCloud.z);
    float low = max(_ESCloud.w,ShowerAt(world.xz));
    return lerp(1 - (1-shadow)*(1-saturate(.37*_ESCloud.z*_ESCloud.z))*(1-low*.69),0,
        smoothstep(500,900,world.y));
}

float3 SkyGradient(float3 r)
{
    float mu = saturate(dot(r,_Sunward));
    float clear = pow(saturate(r.y),.49);
    float3 horizon = float3(.78,.884,1.02);
    float3 zenith = float3(.061,.202,.465);
    float3 sky = lerp(horizon,zenith,saturate(clear*1.16));
    sky += float3(1,.832,.56) * (.28*pow(mu,5)+.72*pow(mu,39));
    float storm = saturate(max(_ESCloud.z*_ESCloud.z*.66,_ESSky.y*.83));
    return lerp(sky,float3(.35,.436,.55)*(1.32-.69*clear),storm);
}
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
    float sky = 1-CloudShade(GetAbsolutePositionWS(relativeWS));
    if (_DirectionalLightCount == 0 || _DirectionalLightDatas[0].shadowIndex < 0) return sky;
    HDShadowContext ctx = InitShadowContext();
    return sky * GetDirectionalShadowAttenuation(ctx, pixel, relativeWS, normal,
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
    float3 indirect = lerp(float3(.219,.192,.175), float3(.347,.469,.581), up * up) * lerp(.26,1,ao) * lerp(.18,1,ssao);
    indirect *= 1 - .20 * _ESCloud.w;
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
        float3 haze = lerp(float3(.433,.565,.729),float3(.33,.42,.51),_ESSky.y) + .18 * pow(saturate(dot(-v,_Sunward)),4);
        float path = d * lerp(.00129,.00084,saturate(w.y / 350)) * (.78+.49*_ESSky.x+6*_ESSky.y);
        c = lerp(c, haze, 1 - exp(-path * float3(.94,1,1.18)));
    }
    return c;
}

#endif
