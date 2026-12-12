Shader "EarthSandbox/Tool contour"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent+80" "RenderType"="Transparent" }
        Pass
        {
            Tags { "LightMode"="ForwardOnly" }
            Cull Off
            ZWrite Off
            ZTest Always
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Guide
            #include "EarthCommon.hlsl"
            struct Varyings { float4 position : SV_Position; float4 tint : COLOR; float z : TEXCOORD0; };
            Varyings Vert(float3 p: POSITION,float4 c: COLOR)
            {
                Varyings o;
                float3 q=TransformObjectToWorld(p);
                o.position=TransformWorldToHClip(q);
                o.z=-TransformWorldToView(q).z;
                o.tint=c;
                return o;
            }
            float4 Guide(Varyings i):SV_Target
            {
                float depth=LinearEyeDepth(SampleCameraDepth(i.position.xy*_ScreenSize.zw),_ZBufferParams);
                float behind=smoothstep(.06,.26,i.z-depth);
                float3 c=pow(saturate(i.tint.rgb),2.2)*1.94;
                return float4(c,i.tint.a*(1-.58*behind));
            }
            ENDHLSL
        }
    }
}
