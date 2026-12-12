Shader "EarthSandbox/Ground cover"
{
    Properties
    {
        [HideInInspector] _ESHeight("Ground", 2D) = "black" {}
        [HideInInspector] _ESBed("Initial surface", 2D) = "black" {}
        [HideInInspector] _ESBasin("Stage model", Vector) = (0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Geometry+5" "RenderType"="Opaque" }
        Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #include "EarthCommon.hlsl"
        Texture2D<float> _ESHeight,_ESBed;
        Texture2D _ESTrails;
        SamplerState sampler_ESTrails;
        CBUFFER_START(UnityPerMaterial)
        float4 _ESBasin;
        CBUFFER_END

        struct InputData
        {
            float3 position : POSITION;
            float4 blade : TEXCOORD0;
            float4 tint : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 pos : SV_Position;
            float3 rws : TEXCOORD0;
            float4 colour : TEXCOORD1;
            float4 stem : TEXCOORD2;
        };

        Varyings Vert(InputData a)
        {
            UNITY_SETUP_INSTANCE_ID(a);
            Varyings o=(Varyings)0;
            float3 rel=TransformObjectToWorld(float3(a.blade.x,0,a.blade.y));
            float2 root=GetAbsolutePositionWS(rel).xz;
            float2 grid=clamp((root+192)*2,0,767.999);
            int2 cell=(int2)floor(grid);
            float2 uv=frac(grid);
            float h00=_ESHeight.Load(int3(cell,0));
            float h10=_ESHeight.Load(int3(cell+int2(1,0),0));
            float h01=_ESHeight.Load(int3(cell+int2(0,1),0));
            float h11=_ESHeight.Load(int3(cell+1,0));
            float bed=_ESBed.Load(int3(cell,0));
            float h=uv.x+uv.y<=1 ? h00+(h10-h00)*uv.x+(h01-h00)*uv.y :
                h11+(h01-h11)*(1-uv.x)+(h10-h11)*(1-uv.y);
            float stage=_ESBasin.x*smoothstep(_ESBasin.y,_ESBasin.z,root.y);
            float slope=2*length(float2(h10,h01)-h00);
            float path=_ESTrails.SampleLevel(sampler_ESTrails,root/384.5+.5,0).r;
            float3 tuft=CloudNoise(root*.018,.7);
            float breakup=CloudNoise(root*.138,.63).x;
            float hrel=h-stage;
            float meadow=smoothstep(.54,1.73,hrel);
            float lush=saturate(.78*tuft.y+.37*tuft.x+.45*breakup-.23);
            float reed=smoothstep(.08,.42,hrel)*(1-smoothstep(.53,1.92,hrel))*smoothstep(.34,.76,lush);
            float cover=lerp(.61,1.16,_ESSeason.y)*(.71+.44*_ESSeason.z);
            float mass=cover*(lush*meadow*(1-smoothstep(.49,1.14,slope))+reed*.76);
            float altered=saturate(1-abs(bed-h00)*14);
            float4 heat=HeatAt(root);
            float4 air=AirAt(root);
            float charred=saturate(heat.y*1.53*lerp(.68,1.43,breakup)+heat.w*4);
            float alive=(1-smoothstep(.065,.39,path))*altered;
            float height=a.blade.z;
            float size=smoothstep(-.08,.197,mass-a.tint.b*.91)*alive;
            size*=1-smoothstep(.032,.9,charred);
            float3 basePoint=float3(root.x,h,root.y);
            float distance=length(GetCameraRelativePositionWS(basePoint));
            float fade=a.tint.a>.5 ? 21 : 44;
            size*=1-smoothstep(fade*.61,fade,distance);
            if (size<.024 || hrel<.075 || max(abs(root.x),abs(root.y))>=191.99)
            {
                o.pos=float4(0,0,-1,-1);
                return o;
            }

            float3 p=basePoint;
            float3 local=a.position-float3(a.blade.x,0,a.blade.y);
            float3 d=TransformObjectToWorldDir(local,false);
            d.y*=.49+lush*.83+reed*.96;
            float weather=air.w*.22+air.z*.12;
            float phase=dot(root,float2(.69,.47));
            float gust=_ESView.x*2.62-phase;
            float sway=.54+.25*sin(gust)+.21*cos(gust*1.53+tuft.y*2);
            float4 response=MotionAt(root);
            p+=response.xyz;
            float2 wind=air.xy+response.xz*95+float2(sin(phase),cos(phase))*response.w*4.5;
            float speed=length(wind);
            float bend=saturate(speed*.052)*(.55+.61*sway);
            float2 across=wind/(1+speed);
            d.xz+=across*d.y*(.17+bend+weather)*height;
            d.y*=1-saturate(.57*bend+.43*weather)*height;
            d.xz+=height*height*across*sin(17*_ESView.x+phase*18)*min(.019,speed*.0017);
            p+=d*size;
            p.y-=.013;
            o.rws=GetCameraRelativePositionWS(p);
            o.pos=TransformWorldToHClip(o.rws);
            float straw=saturate(a.tint.r*.69+(.41-lush)*.82+smoothstep(.59,.94,_ESSeason.x)*.66
                +(1-_ESSeason.z)*.27+heat.x*.92);
            float3 green=lerp(float3(.04,.086,.021),float3(.145,.224,.048),tuft.x);
            float3 gold=float3(.36,.201,.063)*(.66+.55*tuft.y);
            float3 alb=lerp(green,gold,smoothstep(.04,.97,straw));
            alb*=.74+.78*a.tint.g;
            if (a.blade.w>1.5) alb*=float3(.73,.95,1.56);
            alb=lerp(alb,float3(.021,.014,.008),smoothstep(.012,.41,charred));
            o.colour=float4(alb,air.z);
            o.stem=float4(height,a.blade.w,a.tint.g,charred);
            return o;
        }
        float4 Earth(Varyings i) : SV_Target
        {
            float height=saturate(i.stem.x);
            float ao=.18+height*.82;
            float3 n=normalize(cross(ddy(i.rws),ddx(i.rws)));
            n=n.y<0 ? -n : n;
            float3 upward=normalize(lerp(n,float3(0,1,0),.67));
            float wet=i.colour.a;
            float3 leaf=i.colour.rgb;
            leaf*=lerp(.36,1.08,sqrt(height))*lerp(1,.61,wet);
            if (i.stem.y>.5 && i.stem.y<1.5)
                leaf=lerp(leaf,float3(.329,.244,.103),smoothstep(.83,.99,height)*i.stem.z*(1-i.stem.w));
            float3 lit=SurfaceLight(leaf,upward,upward,i.rws,i.pos.xy,ao,wet*.31);
            float back=saturate(dot(normalize(i.rws),_Sunward));
            lit+=leaf*float3(.87,.67,.17)*pow(back,3)*ao*SunMask(i.rws,float3(0,1,0),i.pos.xy);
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
            float4 Depth(Varyings i) : SV_Target { return PackNormalES(float3(0,.95,.11)); }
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
