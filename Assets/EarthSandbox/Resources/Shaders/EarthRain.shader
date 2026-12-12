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
                float3 vel = float3(air.x*.39,-8,air.y*.39);
                float width = .008+length(rws)*.0013;
                float3 side = normalize(cross(rws,vel));
                rws += width*uv.x*side+uv.y*vel*.033;
                o.pos = TransformWorldToHClip(rws);
                o.uv = uv;
                float4 water = WaterAt(p.xz);
                float over = step(water.x,p.y)+step(water.y,0);
                float fade = 1-smoothstep(11,20,length(rws));
                o.alpha = air.w * (.21+.26*seed.z) * fade * saturate(over) * smoothstep(.7,2,length(rws)) *
                    (1-smoothstep(105,157,p.y))*(1-_ESView.y);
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
