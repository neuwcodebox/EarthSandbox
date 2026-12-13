Shader "EarthSandbox/Jointed rock and wood"
{
    Properties
    {
        [HideInInspector] _ESBackShift("Previous position", Vector) = (0,0,0,0)
        [HideInInspector] _ESBackTurn("Previous rotation", Vector) = (0,0,0,0)
        _ESAnchored("Supported", Float) = 0
        _ESFormation("Formation frame", Vector) = (0,0,0,0)
        _ESRecent("Recent waterline", Vector) = (0,0,0,0)
        _ESDeepest("Highest waterline", Vector) = (0,0,0,0)
        _ESDipped("Contact history", Vector) = (0,0,0,0)
        _ESFinish("Finish", Vector) = (0,0,0,0)
        _ESSize("Scale", Vector) = (1,1,1,288)
        _ESDetail("Treatment", Vector) = (0,0,0,0)
        _ESHotSpot("Heat origin", Vector) = (0,0,0,0)
        _ESHotArea("Heated material", Vector) = (0,0,0,0)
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
            float4 _ESSize, _ESLocal, _ESDetail, _ESHotSpot, _ESHotArea;
            float4 _ESBackShift, _ESBackTurn;
        CBUFFER_END
        #include "DisplayMotion.hlsl"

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
            o.normal = TransformObjectToWorldNormal(a.normal);
            MoveBetweenSamples(o.rws,o.normal);
            o.pos = TransformWorldToHClip(o.rws);
            o.local = a.position * _ESSize.xyz + _ESLocal.xyz;
            o.cut = a.cut.x;
            o.localN = a.normal;
            return o;
        }

        #include "TreeBark.hlsl"
        Texture2D _ESGranite, _ESGraniteN, _ESTimber, _ESTimberN, _ESMoss, _ESStrata, _ESStrataN, _ESScree;
        #define TEX(map,uv) map.Sample(sampler_ESBark,uv).rgb

        #include "Timber.hlsl"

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
            // Built pieces retain their own rain exposure under moving roofs.
            if (_ESDetail.x<.5) wet = max(wet,AirAt(world.xz).z);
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
                bool conifer=_ESFormation.w>.5;
                float h=saturate(p.y/_ESLocal.w+.5);
                float2 side=float2(atan2(p.z,p.x)*.159155,h*7.2);
                float2 d;
                if (conifer)
                {
                    float shade=Hash21(_ESFormation.xz*.264);
                    col=ForestBark(side,h,shade,d);
                    ao=lerp(.47,.93,saturate(h*4));
                }
                else
                {
                    side.y=p.y*.6875;
                    col=TEX(_ESBark,side+variation)*.91;
                    d=TEX(_ESBarkN,side+variation).xy*2-1;
                    ao=lerp(.69,1,saturate(p.y+_ESLocal.w*.5));
                }
                slope=float3(-mainN.z*d.x,d.y,mainN.x*d.x);
                if (wt.y>.035 || i.cut>.5)
                {
                    float radius=_ESDetail.w*(conifer ? .46-.38*h : .487);
                    float3 relief;
                    float3 cut=EndGrain(p.xz,radius,variation,i.cut<.5 ? 1 : 0,i.cut>1.5 ? 1 : 0,relief);
                    col=lerp(col,cut,max(saturate(i.cut),wt.y));
                    slope=lerp(slope,relief,max(saturate(i.cut),wt.y));
                }
            }
            else if (kind == 2)
            {
                float3 size=_ESFormation.xyz;
                if (_ESDetail.x>=2)
                    col=Boards(p,mainN,size,_ESDetail.x,_ESDetail.y,variation,slope);
                else
                {
                    // Rails and stringers may be long along any of the three axes.
                    float3 axis=size.z>max(size.x,size.y) ? float3(0,0,1)
                        : size.y>size.x ? float3(0,1,0) : float3(1,0,0);
                    float ends=dot(wt,axis);
                    float3 transverse=1-axis;
                    float2 wood=float2(dot(p,transverse),dot(p,axis));
                    float2 uv=float2(.1+wood.x*.57+floor(variation*4.99)*.2,wood.y*.49+variation);
                    col=TEX(_ESTimber,uv)*float3(2.18,1.6,1.26)*lerp(.77,1.46,variation);
                    col=lerp(col,float3(.24,.135,.067)*(.92+.22*fine),ends);
                    float2 g=TEX(_ESTimberN,uv).xy*2-1;
                    slope=axis*g.y+transverse*g.x;
                    if (_ESDetail.x<.5 && axis.x>.5 && _ESSize.z>.19)
                    {
                        float2 pin=abs(p.xz)-float2(.96,.075);
                        float hole=1-smoothstep(.009,.015,length(pin));
                        col*=1-.73*(1-smoothstep(.008,.031,length(pin)));
                        col=lerp(col,float3(.083,.065,.056),hole);
                        wet=max(wet,hole);
                    }
                    if (_ESDetail.x==1) col*=float3(.31,.37,.42);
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
                    float3 alt=BrokenBeds(fold);
                    float blend=BedBlend(geo);
                    rock=lerp(rock,TEX(_ESStrata,alt.zy)*wt.x+TEX(_ESStrata,alt.xz)*wt.y+TEX(_ESStrata,alt.xy)*wt.z,blend);
                    la=lerp(la,TEX(_ESStrataN,alt.zy).xy*2-1,blend);
                    lb=lerp(lb,TEX(_ESStrataN,alt.xz).xy*2-1,blend);
                    lc=lerp(lc,TEX(_ESStrataN,alt.xy).xy*2-1,blend);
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
                if (kind==3)
                {
                    float2 panel=wt.y>.5 ? p.xz : wt.z>.5 ? p.xy : p.zy;
                    float3 extents=_ESFormation.xyz*.5;
                    float3 edgeDistance=max(0,extents-abs(p));
                    float3 steelBevel=(1-smoothstep(.0004,.0043,edgeDistance))*sign(p)*(1-wt);
                    float edge=max(abs(steelBevel.x),max(abs(steelBevel.y),abs(steelBevel.z)));
                    float coat=Noise(panel*3.5+variation);
                    float3 enamel=float3(.038,.048,.052);
                    float weathering=Noise(panel*float2(22.7,1.48)+variation);
                    float speck=Noise(panel*float2(158,131)+variation);
                    float fade=saturate(.22+.28*coat+.45*weathering+.26*speck);
                    if (_ESDetail.x==6)
                    {
                        // Profile across the seam and the rolled lip on each side.
                        float join=panel.x*2.57;
                        float a=abs(frac(join)-.5);
                        float rib=(1-smoothstep(.007,.019+fwidth(join)*.43,a))*saturate(mainN.y);
                        slope.x+=rib*(frac(join)>.5 ? 1.21 : -.81);
                        enamel=lerp(float3(.067,.087,.094),float3(.24,.067,.035),step(.58,frac(.33*_ESDetail.y)));
                        enamel*=1-rib*.58;
                        float oxidized=smoothstep(.79,.98,fade+.21*abs(panel.y/3.4)-.18)*saturate(mainN.y);
                        enamel=lerp(enamel,float3(.124,.076,.037),oxidized);
                    }
                    else
                    {
                        float drip=smoothstep(.61,.93,weathering)*smoothstep(.42,.84,speck+.16*coat);
                        float foot=1-smoothstep(.013,.31,p.y+extents.y);
                        float wear=drip*(.19+.63*foot)+.29*edge*speck;
                        enamel=lerp(enamel,float3(.28,.082,.022),wear);
                    }
                    col=enamel*(.68+.37*coat+.18*grains+.19*speck);
                    col=lerp(col,float3(.168,.164,.155)*(.32+speck),.56*edge);
                    slope+=steelBevel*.86;
                    if (_ESDetail.x==9)
                    {
                        float2 q=panel/(_ESFormation.xy*.5);
                        float2 trim=abs(q-float2(-.071,.24))-float2(.61,.38);
                        float door=max(trim.x,trim.y);
                        float rim=1-smoothstep(.008,.024,abs(door-.056));
                        float insert=1-smoothstep(-.016,.013,door);
                        float vent=step(-.72,q.y)*step(q.y,-.45)*step(abs(q.x),.63);
                        vent*=1-smoothstep(.14,.23,abs(frac((q.x+.69)*7)-.5));
                        float3 soot=lerp(col,col*.26+float3(.009,.008,.003),insert);
                        soot=lerp(soot,float3(.056,.042,.031),rim);
                        col=lerp(col,soot*(1-.93*vent),saturate(-mainN.z));
                    }
                    wet=max(.56,wet);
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
                    float2 form=wt.z>.5 ? p.xy : wt.x>.5 ? p.zy : p.xz;
                    float formJoint=abs(frac((form.y+variation)*3)-.5);
                    float casting=1-smoothstep(.004,.015+fwidth(formJoint)*.32,formJoint);
                    float lines=Noise(form*float2(51,2.5)+variation);
                    float aggregate=Noise(form*92+variation*65);
                    float running=Noise(form*float2(13,1.56)+variation*31);
                    float pore=smoothstep(.74,.95,aggregate+.11*(fine-.53));
                    float foot=1-smoothstep(.42,1.29,p.y+_ESLocal.w*.5+.24*(running-.5));
                    float tide=foot*smoothstep(.27,.84,lines*.43+running*.57+foot*.16);
                    float2 anchor=float2(form.x,frac((form.y+_ESLocal.w*.5)*1.5)-.5);
                    float tie=(1-smoothstep(.012,.019,length(anchor)))*(1-wt.y);
                    col*=.73+.22*fine+.18*lines-.17*casting-.22*pore;
                    col*=1-.39*smoothstep(.72,.91,lines)*running-.61*tie;
                    col=lerp(col,col*float3(.43,.448,.278),tide*.94);
                    slope*=.29;
                    slope+=float3(.12,.094,.065)*(pore-.26*lines+casting);
                }
                ao = lerp(.67,1,saturate(p.y / _ESSize.y + .59));
            }
            if (i.cut>.5)
            {
                if (kind==2)
                {
                    float3 dim=_ESFormation.xyz;
                    float2 section=dim.z>max(dim.x,dim.y) ? p.xy : dim.x>dim.y ? p.yz : p.xz;
                    float lignin = Noise(section*8+variation);
                    float fibres = Noise(section*float2(105,33)+lignin*.83);
                    float edge=length(section+float2(.19,.63));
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
            float coals=0;
            col *= lerp(1,.47,wet);
            [branch] if (burnt>.001 && (kind==1 || kind==2))
            {
                float3 relief;
                float3 charColour=Charcoal(p,mainN,_ESFormation.xyz,.48*_ESDetail.w,variation,
                    kind==1 ? 1 : 0,_ESFinish.w,wet,glow,length(i.rws),relief,coals);
                col=lerp(col,charColour,burnt);
                slope=lerp(slope,relief+.26*slope,burnt*.77);
            }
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
            [branch] if (_ESSize.w>660 && (kind==1 || kind==2))
            {
                float vein=CloudNoise(q*.89,.2).z;
                float coal=pow(saturate(.53*vein+.62*fine+.04*grains),11);
                float breath=.68+.32*sin(_ESView.x*6.31+vein*9+q.y*37);
                float radiant=burnt*((.071+edge*.81)*(.031+coal)+coals*breath*(.16+.35*edge+.39*_ESHotSpot.w));
                float3 diff=p-_ESHotArea.xyz;
                float warmthAt=exp2(-dot(diff,diff)/max(.03,_ESHotArea.w));
                float charHeat=_ESSize.w+(vein-.52)*126+(ash-.57)*74;
                charHeat-=197*(1-warmthAt)*(1-burnt);
                float warmth=saturate(1.24-range*1.16);
                float core=burnt*(.029+.11*coal)+.14*warmth*warmth;
                lit+=ThermalGlow(charHeat)*(core+radiant*1.84);
            }
            else if (_ESSize.w>660)
            {
                float plates=CloudNoise(q*.26,.29).z;
                float skin=smoothstep(.37,.85,.69*plates+.43*ash);
                float metal=kind==4 ? 1 : 0;
                float3 offset=p-_ESHotArea.xyz;
                float spread=exp2(-dot(offset,offset)/max(.03,_ESHotArea.w));
                float intensity=saturate((_ESSize.w-580)*.0011);
                float distanceLoss=(_ESSize.w-321)*(1-spread)*.89;
                float mottling=lerp(312,126,metal)*(.52*ash+.48*mottled-.46);
                float localK=_ESSize.w-distanceLoss+intensity*(mottling+(skin-.5)*141);
                float emissivity=lerp(.28+.84*skin,.74+.24*skin,metal);
                lit*=1-.35*smoothstep(680,1180,localK);
                lit+=ThermalGlow(localK)*emissivity;
            }
            lit=AerialClouds(lit,i.rws,i.pos.xy);
            return float4(LayerColour(lit,world,_ESSize.w-273.15),1);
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
