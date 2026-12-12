Shader "EarthSandbox/Contact occlusion"
{
    Properties
    {
        [HideInInspector] _ESHeight("Ground", 2D) = "black" {}
        [HideInInspector] _ESBed("Initial surface", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Geometry+19" "RenderType"="Opaque" }
        Cull Back
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            Blend DstColor Zero
            ColorMask RGB
            ZWrite Off
            ZTest LEqual
            Offset -1,-1
            HLSLPROGRAM
            #pragma target 4.5
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
            #pragma vertex Vert
            #pragma fragment Shade
            #include "EarthCommon.hlsl"
            #include "SurfaceRoot.hlsl"
            #define CONTACT
            #include "Shingle.hlsl"

            float4 Shade(Varyings i) : SV_Target
            {
                float r=dot(i.colour.xy,i.colour.xy);
                float shade=1-.57*i.colour.a*(1-smoothstep(.04,.83,r));
                return float4(shade.xxx,1);
            }
            ENDHLSL
        }
    }
}
