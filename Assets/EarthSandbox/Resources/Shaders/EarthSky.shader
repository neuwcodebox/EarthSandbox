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
            if (d.y > .003 && eye.y < 950)
            {
                float angle = max(.033,d.y);
                float2 p = eye.xz + d.xz*(725-eye.y)/angle;
                float2 uv = (p-_ESCloud.xy)*.00043;
                float2 high = d.xz*(1.1/angle) + (eye.xz-_ESCloud.xy*1.52)*.00031;
                float edge = smoothstep(.005,.24,d.y);
                float cirrus = CloudNoise(high*float2(.37,1.65),.17).r;
                float veil = smoothstep(.53,.91,cirrus) * .35 * edge;
                c = lerp(c,base*.57 + sun*.66,veil);
                float cover = _ESCloud.z;
                float3 f = CloudNoise(uv,0);
                float3 f2 = CloudNoise(uv*3.92 + _ESCloud.xy*.000063,0);
                float3 f3 = CloudNoise(uv*14.1-f.g*.12,0);
                float humidity = f.r + (f2.r-.5)*.31 + (f3.r-.5)*.083;
                humidity += .59*cover + .11*(1-f2.b)-.105;
                float thick = smoothstep(.696,.955,humidity);
                float alpha = smoothstep(.66,.867,humidity)*saturate(edge*1.38);
                float2 sunward = normalize(_Sunward.xz)*.028;
                float future = CloudNoise(uv+sunward,.85).r;
                float relief = saturate(.4+(f.r-future)*2.3+.48*(f3.b-.57)+.41*(f2.b-.58));
                float3 shade = lerp(float3(.526,.589,.713),float3(.156,.203,.255),saturate(cover*cover*.91));
                float3 white = sun*(1.28+relief*1.38+pow(mu,5)*2.41);
                float3 cloud = lerp(shade,white,saturate(.68*relief+.67*(1-thick))*(1-.78*cover*cover));
                cloud += pow(mu,8)*3.4*alpha*(1-alpha);
                c = lerp(c,cloud,alpha);
                float nearRain = ShowerAt(eye.xz+d.xz*(95-eye.y)/angle);
                c = lerp(c,float3(.142,.189,.246)+.19*f2.r,smoothstep(.02,.71,nearRain)*.87);
            }
            c = lerp(c,float3(.32,.4,.49),saturate(.92*_ESSky.y*(1-.32*d.y)));
            if (d.y < -.005) c = lerp(c,float3(.084,.154,.203),smoothstep(.01,.32,-d.y));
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
