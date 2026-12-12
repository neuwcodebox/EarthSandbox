Shader "EarthSandbox/Shingle"
{
    Properties
    {
        [HideInInspector] _ESHeight("Ground", 2D) = "black" {}
        [HideInInspector] _ESBed("Initial surface", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Geometry+5" "RenderType"="Opaque" }
        Cull Back
        HLSLINCLUDE
        #pragma target 4.5
        #include "EarthCommon.hlsl"
        #include "SurfaceRoot.hlsl"

        Texture2D _ESGranite, _ESGraniteN;
        SamplerState sampler_ESGranite;
        #include "Shingle.hlsl"

        float4 Earth(Varyings i) : SV_Target
        {
            float3 p=GetAbsolutePositionWS(i.rws);
            float2 uv=(p.xz+p.y*float2(.82,-.93))*2.31;
            float3 stone=_ESGranite.Sample(sampler_ESGranite,uv).rgb;
            float2 grain=_ESGraniteN.Sample(sampler_ESGranite,uv).xy*2-1;
            float4 water=WaterAt(p.xz);
            float wet=smoothstep(-.14,.01,water.x-p.y-4*saturate(-water.y));
            wet=max(wet,max(AirAt(p.xz).z,SurfaceAt(p.xz).a));
            float3 n=normalize(i.n);
            float3 normal=normalize(n+float3(grain.x,0,grain.y)*lerp(.43,.19,wet));
            float ao=saturate(.07+i.colour.a);
            float3 col=i.colour.rgb*lerp(.26,1,ao)*(.34+stone*2.93)*lerp(1,.46,wet);
            float3 lit=SurfaceLight(col,normal,n,i.rws,i.pos.xy,ao,wet);
            if (_ESView.y<.5 && p.y>water.x-.04)
            {
                float3 eye=normalize(-i.rws);
                float fresnel=.017+.24*pow(1-saturate(dot(eye,normal)),4);
                lit+=SkyGradient(reflect(-eye,normal))*wet*wet*fresnel*ao*.78;
            }
            return float4(lit,1);
        }
        ENDHLSL
        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode"="DepthForwardOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
            #pragma vertex Vert
            #pragma fragment Depth
            float4 Depth(Varyings i) : SV_Target { return PackNormalES(normalize(i.n)); }
            ENDHLSL
        }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite On
            ZTest LEqual
            Stencil { WriteMask 3 Ref 0 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
            #pragma vertex Vert
            #pragma fragment Earth
            ENDHLSL
        }
    }
}
