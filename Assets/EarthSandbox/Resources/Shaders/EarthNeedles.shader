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

        UNITY_INSTANCING_BUFFER_START(Forest)
            UNITY_DEFINE_INSTANCED_PROP(float4, _ESCanopy)
            UNITY_DEFINE_INSTANCED_PROP(float4, _ESCut)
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
            nointerpolation float shade : TEXCOORD5;
            nointerpolation float4 segment : TEXCOORD6;
        };

        Varyings Vert(Attributes a)
        {
            UNITY_SETUP_INSTANCE_ID(a);
            Varyings o;
            float3 centre = GetAbsolutePositionWS(TransformObjectToWorld(0));
            o.state = UNITY_ACCESS_INSTANCED_PROP(Forest, _ESCanopy);
            o.segment = UNITY_ACCESS_INSTANCED_PROP(Forest, _ESCut);
            o.shade = Hash21(centre.xz*.264);
            o.rws = TransformObjectToWorld(a.position);
            float h = a.tint.w;
            float gust = dot(centre.xz,float2(.25,.37)) + _ESView.x * 2.67;
            float sway = .48 + .23 * sin(gust*.53) + .14 * sin(gust * 1.37 + o.shade*3);
            float4 response=MotionAt(centre.xz);
            if (o.segment.z==0) o.rws+=response.xyz;
            float2 wind = AirAt(centre.xz).xy*.081+response.xz*4.9+response.w*float2(cos(gust),sin(gust))*.21;
            wind /= max(1,length(wind)*.70);
            o.rws.xz += wind * h*h * sway * (o.segment.z==0 ? 1 : .052);
            o.rws.y += (sin(8*_ESView.x + centre.x + 46*h)*.084 + sway*.064)*a.tint.z*length(wind);
            o.pos = TransformWorldToHClip(o.rws);
            o.normal = TransformObjectToWorldNormal(a.normal);
            o.uv = a.uv;
            o.leaf = a.tint;
            return o;
        }

        float4 Coverage(Varyings i)
        {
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
                float shed=charred*(.19+.92*Hash21(floor(i.uv*14)+i.shade+floor(i.leaf.w*13)))*(1-loss);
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
                float3 variation = lerp(float3(.67,1.02,.79), float3(1.31,1.26,.72),i.shade);
                col = tex.rgb * variation * lerp(.33,1.37,ao);
                col = lerp(col,col*float3(2.31,.79,.34),smoothstep(.62,.81,_ESSeason.x)*i.shade);
                float green = saturate((tex.g-tex.r)*25+.31);
                float light = dot(normalize(i.rws),_Sunward);
                trans = (.19+.66*pow(saturate(light),4))*ao*green;
            }
            else
            {
                col = _ESBark.Sample(sampler_ESBark,i.uv).rgb * 1.12;
                float2 d = _ESBarkN.Sample(sampler_ESBark,i.uv).xy*2-1;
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
