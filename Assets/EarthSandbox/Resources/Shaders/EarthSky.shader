Shader "EarthSandbox/Clouds"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Geometry+200" "RenderType"="Opaque" }
        Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #include "EarthCommon.hlsl"

        struct Varyings
        {
            float4 pos : SV_Position;
            float3 rws : TEXCOORD0;
        };
        Varyings Vert(float3 p : POSITION)
        {
            Varyings o;
            o.rws = TransformObjectToWorld(p);
            o.pos = TransformWorldToHClip(o.rws);
            // Leave depth in front of HDRP's background pass while a 100 km flight
            // can still render in front of this camera-centred dome.
            #if UNITY_REVERSED_Z
                o.pos.z=4.4e-8*o.pos.w;
            #else
                o.pos.z=.99999994*o.pos.w;
            #endif
            return o;
        }

        #include "Orbit.hlsl"

        float4 Earth(Varyings i) : SV_Target
        {
            float3 d = normalize(i.rws);
            float3 eye = _WorldSpaceCameraPos;
            float mu = saturate(dot(d,_Sunward));
            float3 sun = float3(1,.882,.67);
            float3 base = SkyGradient(d);
            float3 c = base;
            float atmosphere = exp(-max(0,eye.y-800)*.000092);
            c *= atmosphere;
            c += sun*(.54*pow(mu,80) + 6*pow(mu,1360) + 113*smoothstep(.999972,.999993,mu));
            if (d.y>.005 && eye.y<4300)
            {
                float2 p=eye.xz+d.xz*((4630-eye.y)/max(.055,d.y));
                float2 high=(p-_ESCloud.xy*1.67)*.000127;
                float3 wisps=CloudNoise(high*.71,.81);
                float2 strokes=high*float2(.64,2.24)+.23*wisps.xz;
                float cirrus=CloudNoise(strokes,.92).r;
                float veil=smoothstep(.50,.88,.68*cirrus+.38*wisps.x)*.25*smoothstep(.09,.51,d.y);
                c=lerp(c,base*.55+sun*.77,veil);
            }
            if (d.y < -.005) c = lerp(c,float3(.084,.154,.203),smoothstep(.01,.32,-d.y));
            if (eye.y<3560)
                c=LowClouds(c,d,eye,i.pos.xy,mu,10200);
            if (_ESShower.w>.001 && d.y>.001 && eye.y<189)
            {
                float2 water=eye.xz+d.xz*(189-eye.y)/max(.041,d.y);
                float rain=ShowerAt(water);
                float plume=CloudNoise((water-_ESCloud.xy)*.0027,.79).x;
                c=lerp(c,float3(.142,.189,.246)+.164*plume,smoothstep(.02,.71,rain)*.87);
            }
            c = lerp(c,float3(.32,.4,.49),saturate(.92*_ESSky.y*(1-.32*d.y)));
            if (eye.y>780) c=Orbital(d,eye,c);
            else if (_ESDirect.w>.01) c+=float3(.11,.145,.18)*_ESDirect.w*(.028+pow(saturate(dot(d,_ESDirect.xyz)),5));
            if (_ESView.y > .5) c = lerp(float3(.024,.104,.12),c,float3(.37,.67,.68));
            return float4(c,1);
        }
        ENDHLSL
        Pass
        {
            Name "DepthForwardOnly"
            Tags { "LightMode"="DepthForwardOnly" }
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Depth
            float4 Depth(Varyings i) : SV_Target { return PackNormalES(normalize(-i.rws)); }
            ENDHLSL
        }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite On
            ZTest LEqual
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Earth
            ENDHLSL
        }
    }
}
