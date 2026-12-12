Shader "EarthSandbox/Jointed rock and wood"
{
    Properties
    {
        _ESFinish("Finish", Vector) = (0,0,0,0)
        _ESSize("Scale", Vector) = (1,1,1,288)
        _ESLocal("Original frame", Vector) = (0,0,0,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        HLSLINCLUDE
        #pragma target 4.5
        #include "EarthCommon.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _ESFinish;
            float4 _ESSize, _ESLocal;
        CBUFFER_END

        struct Attributes
        {
            float3 position : POSITION;
            float3 normal : NORMAL;
            float2 cut : TEXCOORD0;
        };
        struct Varyings
        {
            float4 pos : SV_Position;
            float3 rws : TEXCOORD0;
            float3 normal : TEXCOORD1;
            float3 local : TEXCOORD2;
            float3 localN : TEXCOORD3;
            float cut : TEXCOORD4;
        };

        Varyings Vert(Attributes a)
        {
            Varyings o;
            o.rws = TransformObjectToWorld(a.position);
            o.pos = TransformWorldToHClip(o.rws);
            o.normal = TransformObjectToWorldNormal(a.normal);
            o.local = a.position * _ESSize.xyz + _ESLocal.xyz;
            o.cut = a.cut.x;
            o.localN = a.normal;
            return o;
        }

        Texture2D _ESBark, _ESBarkN, _ESGranite, _ESGraniteN, _ESTimber, _ESTimberN, _ESMoss, _ESStrata, _ESScree;
        SamplerState sampler_ESBark;
        #define TEX(map,uv) map.Sample(sampler_ESBark,uv).rgb

        float4 Earth(Varyings i) : SV_Target
        {
            float3 world = GetAbsolutePositionWS(i.rws);
            float3 p = i.local;
            float3 n = normalize(i.normal);
            float3 mainN = normalize(i.localN / _ESSize.xyz);
            float3 wt = pow(abs(mainN),5);
            wt /= max(.0001, wt.x+wt.y+wt.z);
            float kind = _ESFinish.x;
            float variation = _ESFinish.y;
            float4 water = WaterAt(world.xz);
            float wet = max(_ESFinish.z,smoothstep(-.23,.04,water.x - world.y - 4*saturate(-water.y)));
            wet = max(wet,AirAt(world.xz).z);
            float3 col, slope;
            float ao = 1;
            float2 q = p.xz + p.y * float2(.52,.19) + variation * 5;
            float broad = Noise(q * .84);
            float grains = Noise(q * 4.7);
            float fine = Noise(q * 23);
            float mottled = .47 * broad + .34 * grains + .19 * fine;
            if (kind == 1)
            {
                float2 side = float2(atan2(p.x,p.z) * .159155 + .5, p.y * .6875) + variation;
                float3 bark = TEX(_ESBark,side);
                float2 radial = p.xz * 3.7 + variation * .1;
                float ring = length(radial) + .009 * grains;
                float3 cut = float3(.57,.36,.185) * (.8 + .125 * sin(ring*153) + .11*fine);
                col = lerp(bark * .74,cut,wt.y);
                float2 g = TEX(_ESBarkN,side).xy * 2 - 1;
                slope = float3(mainN.z*g.x,g.y,-mainN.x*g.x) * (1-wt.y);
                ao = lerp(.64,1,saturate(p.y + _ESLocal.w*.5));
            }
            else if (kind == 2)
            {
                bool vertical = _ESSize.y > _ESSize.x;
                float2 wood = vertical ? float2(p.x + p.z, p.y) : float2(p.z + p.y, p.x);
                float2 uv = float2(.1 + wood.x * .482 + floor(variation*4.99)*.2, wood.y*.49 + variation);
                col = TEX(_ESTimber,uv) * float3(2.18,1.6,1.26) * lerp(.77,1.46,variation);
                float ends = vertical ? wt.y : wt.x;
                col = lerp(col,float3(.24,.135,.067)*(.92+.22*fine),ends);
                float2 g = TEX(_ESTimberN,uv).xy * 2 - 1;
                slope = vertical ? float3(g.x,g.y,g.x) : float3(g.y,g.x,g.x);
                if (!vertical && _ESSize.z > .19)
                {
                    float2 pin = abs(p.xz) - float2(.96,.075);
                    float hole = 1 - smoothstep(.009,.015,length(pin));
                    col *= 1 - .73 * (1 - smoothstep(.008,.031,length(pin)));
                    col = lerp(col,float3(.083,.065,.056),hole);
                    wet = max(wet,hole);
                }
                ao = .76 + grains * .21;
            }
            else
            {
                float3 uv = p * .34 + variation;
                float3 a = TEX(_ESGranite,uv.zy), b = TEX(_ESGranite,uv.xz), c = TEX(_ESGranite,uv.xy);
                float3 stone = a*wt.x + b*wt.y + c*wt.z;
                float3 shift = lerp(float3(.51,.49,.51),float3(.76,.78,.81),variation);
                float3 strata = TEX(_ESStrata, float2(uv.x + uv.z, uv.y * 1.53));
                col = lerp(stone * shift, strata*float3(.69,.86,1.06), .48) * (.69 + .58 * mottled);
                float moss = smoothstep(.61,.895,mottled+.055*mainN.y);
                col = lerp(col,TEX(_ESMoss,uv.xz+uv.y*.3)*float3(.69,.86,.57),moss);
                if (kind == 3) col = float3(.097,.126,.137)*(.7+.56*mottled);
                if (kind == 4) col = float3(.028,.062,.085);
                if (kind == 5) col = (.39+.55*stone)*float3(.48,.47,.45);
                if (kind == 6) col = (.51+.72*stone)*float3(.57,.78,.91);
                if (kind == 7) col = TEX(_ESScree,q*.27) * float3(.64,.55,.48);
                float2 ax = TEX(_ESGraniteN,uv.zy).xy * 2 - 1;
                float2 ay = TEX(_ESGraniteN,uv.xz).xy * 2 - 1;
                float2 az = TEX(_ESGraniteN,uv.xy).xy * 2 - 1;
                slope = (float3(0,ax.y,ax.x)*wt.x + float3(ay.x,0,ay.y)*wt.y + float3(az,0)*wt.z);
                slope *= (kind == 3 || kind == 4) ? .033 : 1.43;
                ao = lerp(.67,1,saturate(p.y / _ESSize.y + .59));
            }
            if (i.cut>.5)
            {
                if (kind==1 || kind==2)
                {
                    float2 section = kind==1 ? p.xz : (_ESSize.x>_ESSize.y ? p.yz : p.xz);
                    float lignin = Noise(section*8+variation);
                    float fibres = Noise(section*float2(105,33)+lignin*.83);
                    float edge = kind==1 ? length(section) : length(section+float2(.19,.63));
                    float rings = sin(215*edge+3.2*lignin+fibres);
                    col = float3(.57,.337,.151)*(.76+.22*rings+.26*fibres+.13*grains);
                    slope = float3(fibres-.5,lignin-.5,grains-.5)*.34;
                    if (i.cut>1.5)
                        col *= .48+.61*smoothstep(.08,.84,fibres);
                }
                if (kind==0 || kind==5)
                {
                    float3 fresh = TEX(_ESGranite,q*.78+variation);
                    col = lerp(col,fresh*float3(.79,.82,.83),.69);
                    col *= .89+smoothstep(.71,1,fine)*.93;
                }
            }
            float burnt = smoothstep(.0,.61,_ESFinish.w + .45 * (mottled-.5) * saturate(_ESFinish.w*5));
            col *= lerp(1,.47,wet);
            col = lerp(col,float3(.017,.014,.012)*(.57 + grains),burnt);
            float3 normal = normalize(n + TransformObjectToWorldDir(slope,false) / max(.01,max(_ESSize.x,max(_ESSize.y,_ESSize.z))));
            float3 lit = SurfaceLight(col,normal,n,i.rws,i.pos.xy,ao,wet);
            if (kind == 3 || kind == 4 || kind == 6)
            {
                float3 r = reflect(normalize(i.rws),n);
                float3 sky = lerp(float3(.046,.082,.056), float3(.41,.65,.94), smoothstep(-.18,.38,r.y));
                float fresnel = pow(1-abs(dot(n,normalize(i.rws))),4);
                lit += sky * lerp(kind == 4 ? .43 : .089,.8,fresnel);
            }
            float heat = smoothstep(655,1320,_ESSize.w + (mottled-.48)*268);
            lit += heat * heat * float3(8,1.34*heat,.09);
            return float4(lit,1);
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
            float4 Depth(Varyings i) : SV_Target { return PackNormalES(i.normal); }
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
            #pragma vertex Vert
            #pragma fragment Shadow
            float4 Shadow(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
