Shader "EarthSandbox/Showers"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+10" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Rain
            #include "EarthCommon.hlsl"
            int _ESRoofCount;
            float4 _ESRoof[32],_ESRoofU[32],_ESRoofV[32];
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float alpha : TEXCOORD1;
            };
            Varyings Vert(float3 seed : POSITION,float2 uv : TEXCOORD0)
            {
                Varyings o;
                float3 eye = _WorldSpaceCameraPos;
                float3 fall = float3(_ESCloud.x*.23,-_ESView.x*(7+2*seed.x),_ESCloud.y*.23);
                float3 box = float3(42,26,42);
                float3 rws = (frac(seed+(fall-eye)/box)-.5)*box;
                float3 p = eye+rws;
                float4 air = AirAt(p.xz);
                float rate=.56+.16*seed.z;
                float t=frac(_ESView.x*rate+seed.y+5*seed.x);
                float2 shift=(air.xy*.39-_ESSky.zw*.308)*(t-.5)/rate;
                rws.xz+=shift;
                p.xz+=shift;
                float descent=saturate((_ESFall.w-p.y)/max(1,_ESFall.w-_ESFall.z));
                float radius=length(p.xz-_ESShower.xy-_ESFall.xy*descent)/max(3,_ESShower.z);
                float local=_ESShower.w*(1-smoothstep(.47,1,radius))*smoothstep(0,.13,descent);
                float drops=max(local,_ESCloud.w*(1-smoothstep(270,613,p.y)));
                [loop] for (int k=0;k<_ESRoofCount;k++)
                {
                    float3 d=p-_ESRoof[k].xyz;
                    float4 u=_ESRoofU[k],v=_ESRoofV[k];
                    if (d.y>dot(d.xz,float2(u.w,v.w))+.1) continue;
                    if (abs(dot(d.xz,u.xy))<u.z && abs(dot(d.xz,v.xy))<v.z) drops=0;
                }
                float3 vel = float3(air.x*.39,-7-2*seed.x,air.y*.39);
                float width = .008+length(rws)*.0013;
                float3 side = normalize(cross(rws,vel));
                rws += width*uv.x*side+uv.y*vel*.033;
                o.pos = TransformWorldToHClip(rws);
                o.uv = uv;
                float4 water = WaterAt(p.xz);
                float over = step(water.x,p.y)+step(water.y,0);
                float fade = 1-smoothstep(11,20,length(rws));
                o.alpha = drops * (.23+.29*seed.z) * fade * saturate(over) * smoothstep(.7,2,length(rws)) *
                    smoothstep(0,.105,min(t,1-t))*(1-_ESView.y);
                return o;
            }
            float4 Rain(Varyings i) : SV_TARGET
            {
                float2 w = saturate(1-abs(i.uv)*2);
                return float4(.69,.806,.93,w.x*w.y*i.alpha);
            }
            ENDHLSL
        }
    }
}
