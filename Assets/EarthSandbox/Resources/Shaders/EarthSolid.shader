Shader "EarthSandbox/Jointed rock and wood"
{
    Properties
    {
        _ESAnchored("Supported", Float) = 0
        _ESFormation("Formation frame", Vector) = (0,0,0,0)
        _ESRecent("Recent waterline", Vector) = (0,0,0,0)
        _ESDeepest("Highest waterline", Vector) = (0,0,0,0)
        _ESDipped("Contact history", Vector) = (0,0,0,0)
        _ESFinish("Finish", Vector) = (0,0,0,0)
        _ESSize("Scale", Vector) = (1,1,1,288)
        _ESDetail("Treatment", Vector) = (0,0,0,0)
        _ESHotSpot("Heat origin", Vector) = (0,0,0,0)
        _ESLocal("Original frame", Vector) = (0,0,0,1)
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        HLSLINCLUDE
        #pragma target 4.5
        #include "EarthCommon.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _ESAnchored;
            float4 _ESFinish, _ESFormation;
            float4 _ESRecent, _ESDeepest, _ESDipped;
            float4 _ESSize, _ESLocal, _ESDetail, _ESHotSpot;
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
            if (_ESAnchored>0) o.rws += MotionAt(GetAbsolutePositionWS(o.rws).xz).xyz;
            o.pos = TransformWorldToHClip(o.rws);
            o.normal = TransformObjectToWorldNormal(a.normal);
            o.local = a.position * _ESSize.xyz + _ESLocal.xyz;
            o.cut = a.cut.x;
            o.localN = a.normal;
            return o;
        }

        Texture2D _ESBark, _ESBarkN, _ESGranite, _ESGraniteN, _ESTimber, _ESTimberN, _ESMoss, _ESStrata, _ESStrataN, _ESScree;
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
            float wet = smoothstep(-.16,.023,water.x-world.y-4*saturate(-water.y));
            wet = max(wet,AirAt(world.xz).z);
            float3 col, slope;
            float ao = 1;
            float2 q = p.xz + p.y * float2(.52,.19) + variation * 5;
            float broad = Noise(q * .84);
            float grains = Noise(q * 4.7);
            float fine = Noise(q * 23);
            float mottled = .47 * broad + .34 * grains + .19 * fine;
            if (_ESDipped.x>0)
            {
                float4 local=float4(p,1);
                float2 immersionLine=float2(dot(_ESRecent,local),dot(_ESDeepest,local));
                float wick=(mottled-.5)*.12+.047*(fine-.5);
                float2 damp=smoothstep(-.085,.018,immersionLine+wick)*(1-smoothstep(3,31,_ESView.x-_ESDipped.xy));
                float warmth=1-smoothstep(340,397,_ESSize.w);
                wet=max(wet,max(damp.x,damp.y)*warmth);
                wet=max(wet,min(_ESFinish.z,_ESDipped.w));
            }
            else wet=max(wet,_ESFinish.z);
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
                bool vertical = _ESLocal.w > _ESDetail.w;
                float2 wood = vertical ? float2(p.x + p.z, p.y) : float2(p.z + p.y, p.x);
                float2 uv = float2(.1 + wood.x * .482 + floor(variation*4.99)*.2, wood.y*.49 + variation);
                col = TEX(_ESTimber,uv) * float3(2.18,1.6,1.26) * lerp(.77,1.46,variation);
                float ends = vertical ? wt.y : wt.x;
                col = lerp(col,float3(.24,.135,.067)*(.92+.22*fine),ends);
                float2 g = TEX(_ESTimberN,uv).xy * 2 - 1;
                slope = vertical ? float3(g.x,g.y,g.x) : float3(g.y,g.x,g.x);
                if (_ESDetail.x<.5 && !vertical && _ESSize.z > .19)
                {
                    float2 pin = abs(p.xz) - float2(.96,.075);
                    float hole = 1 - smoothstep(.009,.015,length(pin));
                    col *= 1 - .73 * (1 - smoothstep(.008,.031,length(pin)));
                    col = lerp(col,float3(.083,.065,.056),hole);
                    wet = max(wet,hole);
                }
                if (_ESDetail.x==1) col *= float3(.31,.37,.42);
                if (_ESDetail.x>=2)
                {
                    bool deck = _ESDetail.x==4;
                    float2 plane = deck ? p.zx : p.xy;
                    float joint = plane.x*(deck ? 5.45 : 6.62);
                    float groove = abs(frac(joint)-.5);
                    float gap = 1-smoothstep(.016,.03+fwidth(joint)*.39,groove);
                    float slat = Hash21(float2(floor(joint),variation));
                    float2 tex = plane*float2(.41,.37) + float2(slat,variation);
                    float3 woodTex = TEX(_ESTimber,tex);
                    woodTex = lerp(woodTex,float3(.31,.235,.17),.19);
                    float3 stain = lerp(float3(2.45,1.54,.93),float3(.95,.63,.47),frac(_ESDetail.y*.53));
                    if (_ESDetail.x==3) stain=float3(.69,.45,.39);
                    if (deck) stain=float3(1.92,1.54,1.17);
                    col = woodTex*stain*(.92+.29*slat)*lerp(1,.36,gap);
                    float grain = Noise(plane*float2(83,2.85));
                    col *= .89+.27*grain;
                    float2 texNormal = TEX(_ESTimberN,tex).xy*2-1;
                    float bevel = gap*(frac(joint)<.5 ? 1 : -1);
                    slope = deck ? float3(texNormal.y,0,texNormal.x+bevel*.32) : float3(texNormal.x+bevel*.51,texNormal.y,0);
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
                if (kind == 7) col = TEX(_ESScree,q*.27) * float3(.64,.55,.48);
                float2 ax = TEX(_ESGraniteN,uv.zy).xy * 2 - 1;
                float2 ay = TEX(_ESGraniteN,uv.xz).xy * 2 - 1;
                float2 az = TEX(_ESGraniteN,uv.xy).xy * 2 - 1;
                slope = (float3(0,ax.y,ax.x)*wt.x + float3(ay.x,0,ay.y)*wt.y + float3(az,0)*wt.z);
                slope *= (kind == 3 || kind == 4) ? .033 : 1.43;
                if (kind==0)
                {
                    float yawSin,yawCos;
                    sincos(_ESFormation.w,yawSin,yawCos);
                    float3 geo=_ESFormation.xyz+float3(yawCos*p.x+yawSin*p.z,p.y,yawCos*p.z-yawSin*p.x);
                    float2 g=geo.xz+geo.y*float2(.034,.082);
                    float lithology=Noise(g*.21+13.5);
                    float3 fold=BeddingUV(geo,lithology);
                    float3 rock=TEX(_ESStrata,fold.zy)*wt.x+TEX(_ESStrata,fold.xz)*wt.y+TEX(_ESStrata,fold.xy)*wt.z;
                    float2 la=TEX(_ESStrataN,fold.zy).xy*2-1,lb=TEX(_ESStrataN,fold.xz).xy*2-1;
                    float2 lc=TEX(_ESStrataN,fold.xy).xy*2-1;
                    float3 relief=float3(0,la.y,la.x)*wt.x+float3(lb.x,0,lb.y)*wt.y+float3(lc,0)*wt.z;
                    float3 joint=Joints(geo,length(i.rws));
                    float share=smoothstep(.4,2.4,_ESDetail.w);
                    float wear=smoothstep(.47,.72,mottled+.068*mainN.y-.055*variation);
                    float3 bed=rock*float3(.67,.902,1.19)*(.74+.42*Noise(g*.036)+.21*grains);
                    col=lerp(col,bed,share*.74);
                    col*=1-.71*joint.x;
                    col=lerp(col,TEX(_ESMoss,uv.xz+uv.y*.52)*float3(.78,.83,.55),wear*.52);
                    slope=lerp(slope,relief*1.47+slope*.56,share);
                    slope+=float3(joint.z*.15,joint.y*.52,joint.z*.43);
                    ao=lerp(.63,1,saturate(.68+mainN.y+grains*.31));
                }
                if (_ESDetail.x==5 || _ESDetail.x==6)
                {
                    float coat = Noise(p.xz*3.5+p.y*1.8+variation);
                    float3 enamel = float3(.038,.048,.052);
                    if (_ESDetail.x==6)
                    {
                        float join = p.x*2.57;
                        float a = abs(frac(join)-.5);
                        float rib = 1-smoothstep(.009,.026+fwidth(join)*.45,a);
                        slope.x += rib*(frac(join)>.5 ? .93 : -.87);
                        enamel = lerp(float3(.059,.083,.094),float3(.263,.074,.036),step(.58,frac(.33*_ESDetail.y)));
                        enamel *= 1-rib*.55;
                    }
                    float exposed=smoothstep(.85,1.08,coat+.12*fine+.03*grains);
                    col = enamel*(.48+.62*coat+.24*grains);
                    col = lerp(col,float3(.29,.104,.026),exposed*.22);
                    wet=max(.58,wet);
                }
                if (kind==6)
                {
                    float2 u=p.xz+p.y*.19+variation*12;
                    float3 inclusions=CloudNoise(u*.34,.19);
                    float2 fracture=u*2.49+.065*inclusions.xz;
                    float2 base=floor(fracture);
                    float2 site=frac(fracture);
                    float nearest=3,second=3;
                    [unroll] for (int v=-1;v<=1;v++)
                    [unroll] for (int h=-1;h<=1;h++)
                    {
                        float2 r=float2(v,h);
                        float2 j=float2(Hash21(base+r),Hash21(base+r+51));
                        float2 q2=r+.13+.74*j-site;
                        float ds=dot(q2,q2);
                        second=min(second,max(nearest,ds));
                        nearest=min(nearest,ds);
                    }
                    float edge=second-nearest;
                    float crack=1-smoothstep(.002,.018+fwidth(edge)*.23,edge);
                    float white=pow(saturate(.54*inclusions.x+.68*inclusions.z+.2*fine),4);
                    float frost=smoothstep(.74,.95,inclusions.x*.59+fine*.54);
                    float trapped=smoothstep(.82,.95,Noise(u*183))*inclusions.z;
                    float border=1-abs(mainN.y);
                    float3 cold=lerp(float3(.027,.126,.173),float3(.41,.64,.71),white);
                    col=lerp(cold,float3(.62,.77,.82),saturate(crack*.67+trapped+frost*.8+border*.28));
                    slope=(inclusions-.5)*.029+(fine-.5)*.042+crack*.046;
                }
                if (kind==5)
                {
                    float2 form=float2(p.x+p.z,p.y);
                    float formwork=abs(frac((form.y+variation)*3)-.5);
                    col *= .82+.21*fine-.26*(1-smoothstep(.005,.015,formwork));
                    col *= 1-.39*smoothstep(.75,.93,Noise(float2(form.x*38,form.y*2.1)+variation));
                }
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
            float3 fromHeat = (p-_ESHotSpot.xyz)/max(.38,_ESSize.xyz);
            float range=length(fromHeat);
            float front=_ESFinish.w*1.82+.13-range+.38*(grains-.5)+.14*(fine-.5);
            float burnt=smoothstep(-.14,.076,front)*saturate(_ESFinish.w*15);
            float ash=Noise(q*57)*.46+fine*.54;
            float edge=1-smoothstep(.08,.53,abs(front));
            float glow=smoothstep(541,1095,_ESSize.w);
            float dark=burnt*smoothstep(.59,.79,ash+.31*_ESFinish.w);
            col*=1-.43*burnt;
            col *= lerp(1,.47,wet);
            col = lerp(col,float3(.014,.011,.009)*(.52 + grains)+dark*.043,burnt);
            float3 normal = normalize(n + TransformObjectToWorldDir(slope,false) / max(.01,max(_ESSize.x,max(_ESSize.y,_ESSize.z))));
            float3 lit = SurfaceLight(col,normal,n,i.rws,i.pos.xy,ao,wet);
            if (_ESView.y<.5 && wet>.21 && kind<3 && world.y>water.x-.08)
            {
                float3 eye=normalize(-i.rws);
                float3 film=normalize(lerp(n,normal,.43));
                float fresnel=.011+.19*pow(1-saturate(dot(eye,film)),4);
                lit+=SkyGradient(reflect(-eye,film))*wet*wet*fresnel*ao*(.52+.72*mottled);
            }
            if (kind == 3 || kind == 4 || kind == 6)
            {
                float3 r = reflect(normalize(i.rws),n);
                float3 sky = lerp(float3(.046,.082,.056), float3(.41,.65,.94), smoothstep(-.18,.38,r.y));
                float fresnel = pow(1-abs(dot(n,normalize(i.rws))),4);
                lit += sky * lerp(kind == 4 ? .43 : kind==3 ? .034 : .089,.49,fresnel);
                if (kind==6)
                {
                    float depth=max(0,water.x-world.y);
                    float3 slab=lerp(float3(.039,.136,.169),float3(.013,.075,.104),saturate(depth*5));
                    lit=lerp(lit+slab,lit*1.97+.11*SkyGradient(normal),saturate(1.64*col.r));
                    if (_ESView.y<.5)
                    {
                        float3 transmission=exp(-depth*float3(8.9,5.2,4.2));
                        lit=lerp(float3(.007,.096,.111),lit,transmission);
                    }
                    lit+=float3(1.29,1.32,1.33)*pow(saturate(dot(r,_Sunward)),89)*SunMask(i.rws,n,i.pos.xy);
                }
                if (kind==3) lit+=float3(.62,.56,.47)*pow(saturate(dot(r,_Sunward)),61)*SunMask(i.rws,n,i.pos.xy);
            }
            if (kind==1 || kind==2)
            {
                float vein=CloudNoise(q*.89,.2).z;
                float coal=pow(saturate(.53*vein+.62*fine+.04*grains),11);
                float radiant=burnt*(.071+edge*.81)*(.031+coal);
                lit+=glow*glow*float3(1.26,.072,.006)*radiant;
            }
            else if (_ESSize.w>622)
            {
                float heat=smoothstep(671,1560,_ESSize.w+(mottled-.48)*416);
                float hot=saturate(1.03-range*.71)*(.16+.84*smoothstep(.46,.79,ash));
                float plates=CloudNoise(q*.26,.29).z;
                float skin=smoothstep(.46,.91,plates+.26*ash);
                lit+=hot*heat*heat*float3(2.74,.36*heat,.032)*(.19+.81*skin);
            }
            lit=AerialClouds(lit,i.rws,i.pos.xy);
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
