Shader "EarthSandbox/Entry wake"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent-36" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Light
            #include "EarthCommon.hlsl"

            struct Varyings
            {
                float4 pos : SV_Position;
                float3 relative : TEXCOORD0;
                float4 uv : TEXCOORD1;
                float2 layer : TEXCOORD2;
            };

            Varyings Vert(float3 p:POSITION,float4 uv:TEXCOORD0,float2 layer:TEXCOORD1)
            {
                Varyings o;
                o.relative=TransformObjectToWorld(p);
                o.pos=TransformWorldToHClip(o.relative);
                o.uv=uv;
                o.layer=layer;
                return o;
            }

            float4 Light(Varyings i) : SV_Target
            {
                float3 p=GetAbsolutePositionWS(i.relative);
                float2 uv=i.uv.xy;
                float age=i.uv.z;
                float flux=i.uv.w;
                float seed=i.layer.y;
                int layer=(int)(i.layer.x+.5);
                float r2=dot(uv,uv);
                float distanceM=length(i.relative);
                float high=smoothstep(0,20000,_WorldSpaceCameraPos.y);
                float shadow=1;
                if (p.y>750 && _WorldSpaceCameraPos.y<725)
                {
                    float2 intercept=_WorldSpaceCameraPos.xz+i.relative.xz*(725-_WorldSpaceCameraPos.y)/max(1,i.relative.y);
                    float f=CloudNoise((intercept-_ESCloud.xy)*.00043,.8).r;
                    shadow=1-.94*smoothstep(.77,1.023,f+.52*_ESCloud.z);
                }
                shadow*=lerp(1,.23,_ESView.y);
                if (layer==0)
                {
                    // Angular size is compensated at long range. Noise stays tied to the
                    // moving gas in world space while the hot component cools independently.
                    float2 axis=float2(p.y+.13*p.z,p.x+p.z*.77);
                    float2 warp=CloudNoise(axis*.00061+seed,1).rg-.5;
                    float2 cell=axis*.0068+warp*.08;
                    float3 air=CloudNoise(cell*.47+float2(seed,uv.x*.064),.35);
                    float3 fine=CloudNoise(cell*1.17+float2(uv.x*.16,seed),1.1);
                    float heat=exp2(-max(0,age)*24);
                    float low=smoothstep(13,163,p.y);
                    float breakup=smoothstep(.12,1.97,age);
                    float gate=lerp(smoothstep(3,42,p.y)*exp2(-age*2.68),1,low);
                    float ragged=1-.79*breakup*smoothstep(.31,.78,fine.r+.23*air.g);
                    shadow*=gate*ragged*smoothstep(0,.33,1-abs(uv.x));
                    float x=abs(uv.x+(air.x-.5)*(.22+.6*(1-heat))+(fine.x-.5)*.33);
                    float centre=exp2(-x*x*9.6);
                    float rim=saturate(1-abs(uv.x));
                    float drift=smoothstep(.19,.96,.47*air.x+.49*fine.b+.12*centre);
                    float cloud=saturate(centre*.31+drift*rim*1.28);
                    float alpha=cloud*flux*shadow*saturate(1.16-age*.028)*(.51+.36*air.b);
                    float core=heat*pow(centre,3.1)*flux*(.061+1.21*fine.b);
                    float3 hot=lerp(float3(1.9,.33,.056),float3(2.28,2.93,3.6),heat*centre);
                    float3 smoke=lerp(float3(.21,.19,.16),float3(1.4,1.54,1.68),saturate(.07+.61*air.x+.44*fine.z));
                    smoke*=lerp(1,.71,high);
                    float3 plasma=hot*core*flux*2.2+float3(1.4,.278,.091)*heat*flux*rim*rim*(.34+.67*air.x);
                    return float4(smoke*alpha+plasma*shadow,alpha);
                }

                clip(1-r2);
                float r=sqrt(r2);
                float3 v=CloudNoise(uv*.27+seed+_ESView.x*.183,1);
                if (layer==2)
                {
                    // Silhouette of the dark residual between emission and bed contact.
                    clip(.71+.27*v.b-r);
                    float3 normal=normalize(float3(uv,sqrt(saturate(1-r2)))+.41*(v-.5));
                    float3 rock=float3(.067,.051,.038)*(.37+v.r)*saturate(dot(normal,normalize(float3(-1,2,.5))));
                    float opacity=saturate(flux*1.26)*shadow;
                    return float4((rock+float3(1,.11,.003)*(1-flux))*opacity,opacity);
                }

                float fading=1-smoothstep(.58,1,r);
                float size=layer==3 ? .041 : .054;
                float angular=max(0,r2-size*size);
                float bulb=exp2(-angular*417)*fading;
                float inner=exp2(-r2*(layer==3 ? 16 : 35));
                float haze=.53*exp2(-r2*6.3)*fading;
                float star=exp(-abs(uv.y)*161)*exp(-abs(uv.x)*6.52)*fading;
                float3 white=float3(1.2,1.11,1.02);
                float3 fringe=lerp(float3(1,.32,.07),float3(.32,.65,1.24),saturate((flux-.52)*2.3+high*.29));
                float3 c=white*(13*bulb+1.43*inner)+fringe*(haze+inner*.45+star*.49);
                if (layer==3)
                {
                    float3 curl=CloudNoise(uv*float2(.64,1.17)+v.xy*.095+seed*.13,.67);
                    float plumes=smoothstep(.02,.93,curl.x*.81+v.g*.41);
                    float edge=smoothstep(-.74,-.09,uv.y+curl.b*.16);
                    float radial=exp2(-r2*(8+8*v.b))*fading;
                    c=float3(1.41,.57,.21)*radial*(.5+2.8*plumes)*edge;
                    c+=float3(1.38,.74,.33)*exp2(-r2*76)*fading*(.68+2.9*plumes);
                }
                return float4(c*flux*flux*shadow,0);
            }
            ENDHLSL
        }
    }
}
