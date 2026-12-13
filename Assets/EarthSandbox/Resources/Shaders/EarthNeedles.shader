Shader "EarthSandbox/Conifers"
{
    Properties { _Pine("Sprays", 2D) = "white" {} }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="AlphaTest" "RenderType"="TransparentCutout" }
        Cull Off
        HLSLINCLUDE
        #pragma target 4.5
        #include "EarthCommon.hlsl"
        #include "SurfaceRoot.hlsl"

        UNITY_INSTANCING_BUFFER_START(Forest)
            UNITY_DEFINE_INSTANCED_PROP(float4, _ESCanopy)
            UNITY_DEFINE_INSTANCED_PROP(float4, _ESCut)
            UNITY_DEFINE_INSTANCED_PROP(float4, _ESStand)
        UNITY_INSTANCING_BUFFER_END(Forest)
        Texture2D _Pine, _ESBark, _ESBarkN;
        SamplerState sampler_Pine, sampler_ESBark;

        struct Attributes
        {
            float3 position : POSITION;
            float3 normal : NORMAL;
            float2 uv : TEXCOORD0;
            float4 tint : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 pos : SV_Position;
            float3 rws : TEXCOORD0;
            float3 normal : TEXCOORD1;
            float2 uv : TEXCOORD2;
            float4 leaf : TEXCOORD3;
            nointerpolation float4 state : TEXCOORD4;
            nointerpolation float2 variation : TEXCOORD5;
            nointerpolation float4 segment : TEXCOORD6;
        };

        Varyings Vert(Attributes a)
        {
            UNITY_SETUP_INSTANCE_ID(a);
            Varyings o;
            float3 centre = GetAbsolutePositionWS(TransformObjectToWorld(0));
            o.state = UNITY_ACCESS_INSTANCED_PROP(Forest, _ESCanopy);
            o.segment = UNITY_ACCESS_INSTANCED_PROP(Forest, _ESCut);
            float4 stand=UNITY_ACCESS_INSTANCED_PROP(Forest, _ESStand);
            float shade=Hash21(stand.xy*.264);
            o.variation=float2(shade,stand.z);
            float3 p=a.position;
            // Apply asymmetry in the original stem frame, even after fracture.
            if (a.tint.x>.5)
            {
                float breadth=.79+.48*Hash21(stand.yx*.378);
                float sector=dot(p.xz,float2(cos(shade*6.28),sin(shade*6.28)));
                p.xz*=breadth*clamp(1+sector*1.16,.81,1.19);
                p.y+=a.tint.z*(shade-.51)*.41*length(p.xz);
            }
            o.rws=TransformObjectToWorld(p);
            float h = a.tint.w;
            if (stand.w>.5)
            {
                float2 slope;
                float cut;
                float bed=ContactHeight(GetAbsolutePositionWS(o.rws).xz,slope,cut);
                float3 offset=TransformObjectToWorldDir(float3(p.x,0,p.z),false);
                float reach=.14+length(offset.xz)*1.16;
                o.rws.y+=clamp(bed-centre.y-offset.y,-reach,reach)*a.tint.z;
            }
            float gust = dot(centre.xz,float2(.25,.37)) + _ESView.x * 2.67;
            float sway = .48 + .23 * sin(gust*.53) + .14 * sin(gust * 1.37 + shade*3);
            float4 response=MotionAt(centre.xz);
            if (o.segment.z==0) o.rws+=response.xyz;
            float2 wind = AirAt(centre.xz).xy*.081+response.xz*4.9+response.w*float2(cos(gust),sin(gust))*.21;
            wind /= max(1,length(wind)*.70);
            o.rws.xz += wind * h*h * sway * (o.segment.z==0 ? 1 : .052);
            float flutter=sin(8*_ESView.x+stand.x+46*h)*.084+sway*.064;
            if (a.tint.x>.5)
                o.rws.y+=flutter*a.tint.z*length(wind)*(o.segment.z==0 ? 1 : .24);
            o.pos = TransformWorldToHClip(o.rws);
            o.normal = TransformObjectToWorldNormal(a.normal);
            o.uv = a.uv;
            o.leaf = a.tint;
            return o;
        }

        float4 Coverage(Varyings i)
        {
            // One complementary screen-door mask for colour, depth and shadows.
            if (i.variation.y!=0)
            {
                float dither=frac(52.982*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))));
                clip(i.variation.y>0 ? i.variation.y-dither : dither+i.variation.y);
            }
            if (i.segment.z>.5)
            {
                // A severed trunk has a convex mesh of its own. Carry only those
                // branch whorls actually attached within this fragment's interval.
                clip(i.leaf.x-.5);
                clip(min(i.leaf.w-i.segment.x,i.segment.y-i.leaf.w));
            }
            float4 c = _Pine.Sample(sampler_Pine,i.uv);
            if (i.leaf.x > .5)
            {
                if (i.segment.w>.5)
                {
                    uint branch=(uint)round(i.leaf.x)-1u;
                    if (((uint)i.segment.w & (1u << branch))!=0u) discard;
                }
                float cutoff = lerp(.38,.26,saturate(length(i.rws)/140));
                float charred=smoothstep(.2,.88,i.state.x);
                float loss=smoothstep(.035,.69,i.leaf.w-i.state.x);
                float shed=charred*(.19+.92*Hash21(floor(i.uv*14)+i.variation.x+floor(i.leaf.w*13)))*(1-loss);
                clip(c.a-cutoff-max(shed,(1-saturate(i.state.w*2))*.77));
            }
            return c;
        }

        float4 Earth(Varyings i) : SV_Target
        {
            float4 tex = Coverage(i);
            float3 n = normalize(i.normal);
            float3 nn = n;
            float3 col;
            float ao = i.leaf.y;
            float trans = 0;
            if (i.leaf.x > .5)
            {
                float3 variation = lerp(float3(.67,1.02,.79), float3(1.31,1.26,.72),i.variation.x);
                col = tex.rgb * variation * lerp(.33,1.37,ao);
                col = lerp(col,col*float3(2.31,.79,.34),smoothstep(.62,.81,_ESSeason.x)*i.variation.x);
                float green = saturate((tex.g-tex.r)*25+.31);
                float light = dot(normalize(i.rws),_Sunward);
                trans = (.19+.66*pow(saturate(light),4))*ao*green;
            }
            else
            {
                float2 bark=i.uv+float2(0,i.variation.x*3.1);
                col=_ESBark.Sample(sampler_ESBark,bark).rgb*1.34;
                float2 d=_ESBarkN.Sample(sampler_ESBark,bark).xy*2-1;
                float split=CloudNoise(bark*float2(.124,.07),.62).r;
                float low=1-smoothstep(.016,.145,i.leaf.w);
                float moss=smoothstep(.48,.79,split+.11*(.5-d.y))*low;
                float3 green=col.g*float3(.73,1.23,.29)+float3(.013,.021,.007);
                col=lerp(col,green,.65*moss);
                col*=lerp(.84,1.11,i.variation.x);
                if (i.leaf.x<-.5) col*=float3(.81,.77,.69);
                nn = normalize(n + float3(-n.z*d.x,d.y,n.x*d.x));
            }
            float wet = saturate(max(i.state.y,AirAt(GetAbsolutePositionWS(i.rws).xz).z));
            col *= lerp(1,.56,wet);
            float3 world=GetAbsolutePositionWS(i.rws);
            float2 projected=world.xz*.61+world.y*float2(.48,.88);
            float irregular=CloudNoise(projected*.057,.8).x;
            float charring=i.state.x*2.43-i.leaf.w+.52*(irregular-.5);
            float burnt=smoothstep(-.12,.22,charring)*saturate(i.state.x*16);
            col=lerp(col, col*.078+float3(.019,.016,.014),burnt*.92);
            float3 c = SurfaceLight(col,nn,n,i.rws,i.pos.xy,ao,wet*.44);
            c += col*float3(1.31,1.03,.49)*trans;
            if (i.state.z>518)
            {
                float coal=CloudNoise(projected*.53,.25).z;
                float rim=1-smoothstep(.018,.31,abs(charring-.095));
                float glow=burnt*rim*pow(saturate(coal+.28*irregular),5);
                c+=float3(1.62,.12,.008)*glow*smoothstep(558,1130,i.state.z);
            }
            c=AerialClouds(c,i.rws,i.pos.xy);
            return float4(c,1);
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
            float4 Depth(Varyings i) : SV_Target { Coverage(i); return PackNormalES(i.normal); }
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
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode"="ShadowCaster" }
            ZWrite On
            ColorMask 0
            Cull Off
            HLSLPROGRAM
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling nolightprobe nolightmap
            #pragma vertex Vert
            #pragma fragment Shadow
            float4 Shadow(Varyings i) : SV_Target { Coverage(i); return 0; }
            ENDHLSL
        }
    }
}
