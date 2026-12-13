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
float4 _ESDomain; // radius, span, motion and wind texture spans (including half-texel borders)
float4 _ESBasin; // lake level, mouth, upper reach

float MeanWaterLevel(float z)
{
    return _ESBasin.x*smoothstep(_ESBasin.y,_ESBasin.z,z);
}
float3 _Sunward;
float4 _ESDirect; // dominant light direction and entry radiance
float4 _ESCloud; // advected offset, cloud cover, precipitation
float4 _ESShower; // horizontal source, radius, strength
float4 _ESFall; // displacement until impact, surface height, local cloud base
float4 _ESSky; // humidity, precipitation at the eye, background flow
Texture2D _ESFractus, _ESWind, _ESWaveWind;
SamplerState sampler_ESFractus, sampler_ESWind;

Texture2D<float4> _ESMotion;
SamplerState sampler_ESMotion;
float _ESShaking;

float4 MotionAt(float2 p)
{
    float4 motion = float4(0,0,0,0);
    [branch] if (_ESShaking>=.5 && max(abs(p.x),abs(p.y))<_ESDomain.x)
        motion = _ESMotion.SampleLevel(sampler_ESMotion,p/_ESDomain.z+.5,0);
    return motion;
}

float4 AirAt(float2 p)
{
    return _ESWind.SampleLevel(sampler_ESWind,p/_ESDomain.w+.5,0);
}

float2 WindOnWater(float2 p)
{
    return _ESWaveWind.SampleLevel(sampler_ESWind,p/_ESDomain.w+.5,0).xy;
}

float ShowerAt(float2 p)
{
    return _ESShower.w * (1-smoothstep(.39,1.14,length(p-_ESShower.xy-_ESFall.xy)/max(3,_ESShower.z)));
}

float3 CloudNoise(float2 p, float level)
{
    return _ESFractus.SampleLevel(sampler_ESFractus,p,level).rgb;
}

#include "Clouds.hlsl"

float CloudShade(float3 world)
{
    float h=CloudBottom+.258*CloudHeight-world.y;
    float3 samplePoint=world+_Sunward*(h/max(.25,_Sunward.y));
    float shadow=.412*smoothstep(-.042,.144,CloudCoreAt(samplePoint,1.3));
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
Texture2D<float4> _ESWater, _ESOptics, _ESHeat;
float4 _ESGlow[7];
int _ESGlowCount;
float _ESImmersion;
SamplerState sampler_ESWater, sampler_ESHeat;

float2 BasinUV(float2 p)
{
    return p / (_ESDomain.y+1) + .5;
}

float4 HeatAt(float2 p)
{
    float4 state=_ESHeat.SampleLevel(sampler_ESHeat,BasinUV(p),0);
    state.x+=max(0,state.x-125.0/255.0)*(.139/.0866-1);
    return state;
}

// Exposed linear radiance for the fixed daylight view. Compress the
// temperature range so the dark-red onset and hotter centres survive ACES.
// Keep this separate from reflected light, wetness and sun shadows.
float3 ThermalGlow(float kelvin)
{
    float onset=saturate((kelvin-665)*.00175);
    float amber=smoothstep(910,1480,kelvin);
    float gold=smoothstep(1430,2120,kelvin);
    float flux=onset*onset*(.96+1.23*onset)+3.64*smoothstep(1160,1730,kelvin)
        +5.1*smoothstep(1680,2430,kelvin);
    float3 colour=float3(1,.012+.116*amber+.41*gold,
        .0013+.013*amber*amber+.235*gold*gold);
    return flux*colour;
}

float3 FireLight(float3 p,float3 n)
{
    float strength=0;
    [loop] for (int k=0;k<_ESGlowCount;k++)
    {
        float3 toLight=_ESGlow[k].xyz-p;
        float sq=dot(toLight,toLight);
        float facing=saturate(dot(n,toLight)*rsqrt(sq+.002)*.86+.18);
        strength+=facing*max(0,1/(sq+.28)-.0078)*_ESGlow[k].w;
    }
    return min(19,strength)*float3(1,.293,.055);
}

float4 WaterAt(float2 p)
{
    return _ESWater.SampleLevel(sampler_ESWater, BasinUV(p), 0);
}

float4 SurfaceAt(float2 p)
{
    return _ESOptics.SampleLevel(sampler_ESWater,BasinUV(p),0);
}

// The thin end of a sediment plume is still optically important. Steepen
// the response of dilute water without making the dense core fully opaque.
float SuspendedMineral(float packed, float height)
{
    float load=packed*packed;
    float fine=.46*(1-exp2(-34*load));
    float coarse=.63*load*saturate(4.7/(.84+max(height,0)));
    return saturate(fine+coarse);
}

// A distant cloud must be seen through the clearer water in front of
// it. Sample a few points on the near ray instead of extruding the end
// column's colour all the way to the eye. Only used by submerged views.
float WaterPath(float3 rws,float endLoad)
{
    float d=length(rws);
    float3 run=rws*min(1,21/max(d,.01));
    float2 eye=_WorldSpaceCameraPos.xz;
    float3 eddy=CloudNoise((eye+.62*run.xz)*.135+run.y*.076+_ESView.x*.005,1.21)-.5;
    float a=SurfaceAt(eye+run.xz*.16+eddy.xy*.71).g;
    float b=SurfaceAt(eye+run.xz*.41+eddy.yz*1.22).g;
    float c=SurfaceAt(eye+run.xz*.72+eddy.zx*1.68).g;
    float local=dot(saturate(float3(a*a,b*b,c*c)*11),float3(.43,.34,.23));
    float particle=local*(.59+.22*eddy.y+.24*eddy.z);
    return particle+.58*endLoad*exp(-d*.116);
}

// Water scattering is in the same exposure space as these surfaces. The horizon
// tends to the same colour from either side of the submerged, grazing sightline.
float3 InWater(float3 light,float3 rws,float dirt)
{
    float3 dir = normalize(rws);
    float d = length(rws);
    float solar = pow(saturate(dot(dir,_Sunward)),5);
    float intensity = exp(-_ESImmersion*.047)*(1-.43*_ESCloud.w);
    float3 base = lerp(float3(.004,.035,.056),float3(.032,.191,.206),saturate(.51+dir.y*.84));
    base += solar*float3(.091,.16,.16);
    base = lerp(base,float3(.096,.101,.061),saturate(dirt*1.54));
    float3 decay = exp(-d*(float3(.203,.083,.073)+.42*dirt));
    float3 colour = lerp(base*intensity,light,decay);
    return colour;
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

// Beds and joints cross the surface of a bluff. A fallen block keeps
// these coordinates in the frame in which its rock was formed.
float3 BeddingUV(float3 p,float patches)
{
    float3 fold=p*float3(.107,.168,.107);
    fold.y+=p.x*.013+p.z*.008+.093*patches;
    return fold;
}

float3 Joints(float3 p,float rangeToEye)
{
    float2 q=float2(p.z+p.x*.57,p.y-p.x*.261);
    float3 fissures=CloudNoise(q*.073,1.21)-.5;
    float3 flakes=CloudNoise(q*.68,.16)-.5;
    float height=p.y+.135*p.z-.041*p.x+.31*fissures.x+.056*flakes.y;
    float layer=height*.506+.11;
    float across=(p.z+.34*p.x+.074*p.y+.64*fissures.y+.15*flakes.z)*.246;
    float a=Hash21(float2(floor(layer),18.4));
    float b=Hash21(float2(floor(across),11.7));
    float bed=frac(layer)-(.186+.628*a);
    float crossCut=frac(across)-(.263+.474*b)+(.5-b)*.23*frac(layer);
    float strength=1-smoothstep(38,93,rangeToEye);
    float taper=smoothstep(-.27,.113,fissures.z+.35*flakes.x+.31*(a-.5));
    float joints=(1-smoothstep(.001,.009+.018*b,abs(crossCut)))*smoothstep(-.22,.1,fissures.x+flakes.z*.38);
    float planes=(1-smoothstep(.001,.01+.023*a,abs(bed)))*(.12+.88*taper);
    float dark=max(joints,planes)*strength*.84;
    float3 ramp=float3(dark,planes*sign(bed),joints*sign(crossCut));
    return ramp*float3(1,strength,strength);
}

float SunMask(float3 relativeWS, float3 normal, float2 pixel)
{
    float sky = 1-CloudShade(GetAbsolutePositionWS(relativeWS));
    if (_DirectionalLightCount == 0 || _DirectionalLightDatas[0].shadowIndex < 0) return sky;
    HDShadowContext ctx = InitShadowContext();
    return sky * GetDirectionalShadowAttenuation(ctx, pixel, relativeWS, normal,
        _DirectionalLightDatas[0].shadowIndex, _ESDirect.xyz);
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
    float ndl = saturate(dot(n, _ESDirect.xyz));
    float3 halfDir = normalize(v + _ESDirect.xyz);
    float ssao = 1 - LOAD_TEXTURE2D_X(_AmbientOcclusionTexture, (uint2)pixel).x;
    float up = saturate(n.y * .5 + .5);
    float3 indirect = lerp(float3(.219,.192,.175), float3(.347,.469,.581), up * up) * lerp(.26,1,ao) * lerp(.18,1,ssao);
    float shade=1-shadow*ndl;
    indirect *= (1-.14*_ESCloud.w)*(1+.43*shade);
    indirect += float3(.048,.055,.061)*shade*ssao;
    float3 direct = float3(1.76,1.48,1.14) * shadow * lerp(.7,1,ssao);
    direct+=_ESDirect.w*float3(1.75,1.61,1.42)*shadow;
    indirect+=_ESDirect.w*float3(.031,.042,.061)*ssao;
    float shine = pow(saturate(dot(n, halfDir)), lerp(18, 100, wet));
    float3 c = albedo * (indirect + ndl * direct) + shine * lerp(.009,.22,wet) * ndl * direct;
    c+=float3(.0061,.0071,.0078)*shade*ssao*lerp(.35,1,ao);
    [branch] if (_ESGlowCount>0)
        c+=FireLight(w,n)*(albedo+.009+.041*wet);
    if (_ESView.y > .5)
    {
        float4 opt = SurfaceAt(w.xz);
        float4 column = WaterAt(w.xz);
        float depth = max(0,column.r-w.y);
        float3 sunlight = exp(-depth*float3(.195,.072,.06));
        float2 caustic = w.xz + depth * _Sunward.xz*.82;
        float a = CloudNoise(caustic*.079+_ESView.x*float2(.012,.016),.39).z;
        float b = CloudNoise(caustic*.118-_ESView.x*float2(.014,.003),.61).z;
        float ripple = smoothstep(.48,.884,a*b)*2.3;
        float2 shaft = w.xz - w.y*_Sunward.xz*.94;
        float columns = CloudNoise(shaft*float2(.071,.033)+_ESView.x*.0048,1.74).x;
        c *= (.58+sunlight*float3(.79,1.18,1.21))*(1+shadow*ripple);
        c += columns*columns*float3(.018,.05,.044)*shadow;
        c = InWater(c,relativeWS,WaterPath(relativeWS,SuspendedMineral(opt.g,column.y)));
    }
    else
    {
        float d = max(0, length(relativeWS) - 22);
        float3 haze = lerp(float3(.433,.565,.729),float3(.33,.42,.51),_ESSky.y) + .18 * pow(saturate(dot(-v,_Sunward)),4);
        float path = d * lerp(.00103,.00074,saturate(w.y / 350)) * (.78+.49*_ESSky.x+6*_ESSky.y);
        c = lerp(c, haze, 1 - exp(-path * float3(.94,1,1.18)));
    }
    return c;
}

#endif
