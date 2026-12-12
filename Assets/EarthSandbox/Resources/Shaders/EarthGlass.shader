Shader "EarthSandbox/Window panes"
{
    Properties
    {
        _ESAnchored("Supported", Float) = 0
        _ESFinish("Finish",Vector)=(0,0,0,0)
        _ESSize("Scale",Vector)=(1,1,1,288)
        _ESDetail("Treatment",Vector)=(0,0,0,0)
        _ESLocal("Offset",Vector)=(0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent-55" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Pane
            #include "EarthCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _ESAnchored;
                float4 _ESSize, _ESDetail, _ESFinish, _ESLocal;
            CBUFFER_END

            struct Input
            {
                float3 p:POSITION;
                float3 n:NORMAL;
                float2 edge:TEXCOORD0;
            };

            struct Data
            {
                float4 pos:SV_Position;
                float3 rws:TEXCOORD0;
                float3 n:TEXCOORD1;
                float2 panel:TEXCOORD2;
                float rim:TEXCOORD3;
            };

            Data Vert(Input a)
            {
                Data d;
                d.rws=TransformObjectToWorld(a.p);
                if (_ESAnchored>0) d.rws+=MotionAt(GetAbsolutePositionWS(d.rws).xz).xyz;
                d.pos=TransformWorldToHClip(d.rws);
                d.n=TransformObjectToWorldNormal(a.n);
                d.panel=a.p.xy*_ESSize.xy+_ESLocal.xy;
                d.rim=saturate(a.edge.x + 1-abs(a.n.z));
                return d;
            }

            float4 Pane(Data i):SV_Target
            {
                float3 w=GetAbsolutePositionWS(i.rws);
                float3 v=normalize(i.rws);
                float wet=max(_ESFinish.z,AirAt(w.xz).z);
                float2 u=i.panel;
                float dust=Noise(u*43)*.27+Noise(u*2)*.73;
                float runnel=Noise(u*float2(49,7)+float2(0,_ESView.x*.61));
                float streak=smoothstep(.61,.875,runnel)*wet*wet;
                float3 n=normalize(i.n+float3(.62,.85,.31)*(.01*dust+streak*.13));
                float3 r=reflect(v,n);
                float grazing=pow(1-saturate(dot(-v,n)),4);
                float2 azimuth=r.xz/max(.01,length(r.xz));
                float horizon=Noise(azimuth*9)*.12+Noise(azimuth*76)*.054-.022;
                float3 shade=lerp(float3(.056,.073,.052),SkyGradient(r),smoothstep(horizon-.013,horizon+.013,r.y));
                float3 reflection=shade*float3(.45,.64,.69)*(.45+.35*grazing+.16*dust);
                float sun=pow(saturate(dot(r,_Sunward)),860);
                reflection+=float3(6,4.7,3.1)*sun*SunMask(i.rws,n,i.pos.xy);
                float2 fracture=u-.09;
                float bearing=atan2(fracture.y,fracture.x)*1.91;
                float hair=abs(frac(bearing+Noise(u*19)*.057)-.5);
                float crack=(1-smoothstep(.003,.016,hair))*smoothstep(.08,.52,_ESDetail.z)
                    *(1-smoothstep(.03,.64,length(fracture)));
                reflection=lerp(reflection,float3(.59,.81,.89),crack*.74+i.rim*.52);
                float opacity=saturate(.32+.54*grazing+.14*dust+streak*.41+crack*.23+i.rim*.32);
                if (_ESView.y>.5) reflection=InWater(reflection,i.rws,0);
                return float4(reflection,opacity);
            }
            ENDHLSL
        }
    }
}
