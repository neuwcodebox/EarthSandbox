Shader "EarthSandbox/Coastal rock and soil"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Geometry" "RenderType"="Opaque" }
        HLSLINCLUDE
        #pragma target 4.5
        #include "EarthCommon.hlsl"
        #include "Orbit.hlsl"

        struct Attributes
        {
            float3 position : POSITION;
            float3 normal : NORMAL;
            float2 extra : TEXCOORD0;
        };
        struct Varyings
        {
            float4 pos : SV_Position;
            float3 rws : TEXCOORD0;
            float3 normal : TEXCOORD1;
            float2 extra : TEXCOORD2;
            float bed : TEXCOORD3;
        };

        Varyings Vert(Attributes a)
        {
            Varyings o;
            o.rws = TransformObjectToWorld(a.position);
            o.rws += MotionAt(GetAbsolutePositionWS(o.rws).xz).xyz;
            o.pos = TransformWorldToHClip(o.rws);
            o.normal = TransformObjectToWorldNormal(a.normal);
            o.extra = a.extra;
            o.bed=a.position.y;
            return o;
        }

        Texture2D _ESTrails, _ESMeadow, _ESMeadowN, _ESMoss, _ESMossN, _ESScree, _ESScreeN, _ESStrata, _ESStrataN;
        Texture2D _ESLitter, _ESLitterN, _ESLitterMask;
        SamplerState sampler_ESMeadow;
        #define TEX(map,uv) map.Sample(sampler_ESMeadow,uv).rgb

        // Bed level comes from the physical mesh before its visual shake.
        // Reference height follows tectonic movement, so the second view
        // isolates cut, fill and sediment transport.
        float3 Relief(float3 p,float3 n,float h,float initial)
        {
            float light=.46+.58*saturate(dot(n,float3(-.49,.81,.31)));
            float edge=max(abs(p.x),abs(p.z));
            float3 colour;
            if (_ESLayers.x<6.5)
            {
                colour=lerp(float3(.02,.054,.21),float3(.08,.51,.66),smoothstep(-19,0,h));
                colour=lerp(colour,float3(.093,.57,.329),smoothstep(-.04,.45,h));
                colour=lerp(colour,float3(.67,.399,.14),smoothstep(2,54,h));
                colour=lerp(colour,float3(1.31,1.14,.93),smoothstep(54,114,h));
                float footprint=clamp(fwidth(h),.017,6);
                float minor=10*abs(frac(h*.1+.5)-.5);
                float major=50*abs(frac(h*.02+.5)-.5);
                float contourInk=1-smoothstep(.012,.012+footprint,minor);
                float index=1-smoothstep(.025,.025+footprint*1.45,major);
                colour*=1-max(.46*contourInk*(1-smoothstep(3,6,footprint)),.67*index);
            }
            else
            {
                float amount=h-initial;
                float v=saturate(log2(1+15*abs(amount))*.135);
                float3 raised=lerp(float3(.028,.73,.46),float3(.028,1.28,2.52),v);
                float3 cut=lerp(float3(1.18,.57,.077),float3(2.05,.064,.015),v);
                colour=lerp(float3(.098,.147,.19),amount<0 ? cut : raised,smoothstep(.004,.18,v));
            }
            colour*=light;
            colour=lerp(colour,float3(.059,.084,.112)*light,smoothstep(_ESDomain.x,_ESDomain.x+3,edge));
            return DomainLine(colour,p.xz);
        }

        float4 Earth(Varyings i) : SV_Target
        {
            float3 p = GetAbsolutePositionWS(i.rws);
            float3 n = normalize(i.normal);
            [branch] if (_ESLayers.x>5.5) return float4(Relief(p,n,i.bed,i.extra.x),1);
            float2 q = p.xz + p.y * float2(.034,.082);
            float broad = Noise(q * .036);
            float patches = Noise(q * .21 + 13.5);
            float gravel = Noise(q * 1.38);
            float irregular = .44 * broad + .35 * patches + .21 * gravel;
            float4 water = WaterAt(p.xz);
            float interior = 1 - step(_ESDomain.x+.1, max(abs(p.x),abs(p.z)));
            float waterline = lerp(0,water.r,interior);
            float delta = p.y - waterline;
            // Long-term beach deposits follow the bank, even where no hydraulic
            // cell is currently wet. Only the damp band follows the moving water.
            float height=i.extra.x-MeanWaterLevel(p.z);
            float margin=height+.69-1.07*irregular-.31*patches+.33*(.5-gravel);
            float coast = 1 - smoothstep(.13,1.14,margin);
            // Zero-depth vertices extend the sheet to clip against the bank.
            // They are not a water source. Fade the damp fringe with depth
            // instead of tracing the square outline of that extension.
            float contact=lerp(1,smoothstep(0,.07,water.g),interior);
            float wet = contact * (1 - smoothstep(.02,.31, delta + .12 * (gravel - .5)));
            float4 air = AirAt(p.xz);
            wet = max(wet,air.z);
            float cut = smoothstep(.08,.85, i.extra.x - p.y);
            float3 face=cross(ddy(i.rws),ddx(i.rws));
            float incline=min(n.y,abs(face.y)*rsqrt(max(1e-14,dot(face,face)))+.19);
            float rock = 1 - smoothstep(.49,.91,incline + (irregular - .5) * .4);
            rock = max(rock,smoothstep(1.1,3,i.extra.x - p.y));
            float meadow = smoothstep(.57,.86, n.y + .46 * (irregular - .5)) * (1-coast) * (1-cut);

            float2 floorUV = q * .237;
            float3 soil = TEX(_ESScree, floorUV);
            soil *= lerp(float3(.74,.69,.6),float3(1.85,1.76,1.59),coast) * lerp(.82,1.14,patches);
            float3 moss = TEX(_ESMoss, floorUV * .82);
            float3 grass = TEX(_ESMeadow, q * .116);
            float beds = smoothstep(.14,.8, irregular + (grass.g - .11)*1.8);
            float3 sod = lerp(moss * float3(.87,1.24,.88), grass * float3(.99,1.12,1.12), beds);
            float straw=smoothstep(.51,.98,_ESSeason.x+patches*.18)+(1-_ESSeason.z)*.11;
            sod=lerp(sod,sod*float3(1.86,1.14,.78),saturate(straw));
            sod *= lerp(float3(.74,.82,.72),float3(1.29,1.11,.79),broad);
            float accumulation=_ESLitterMask.Sample(sampler_ESMeadow,p.xz/_ESDomain.y+.5).r*interior;
            float2 needleUV=q*.44+float2(.173,.359);
            float3 litter=TEX(_ESLitter,needleUV);
            float needles=accumulation+.68*(patches-.5)+.71*(gravel-.5)+.82*(litter.r-.2)+.51*(moss.g-.18);
            float blanket=smoothstep(.27,.88,needles)*smoothstep(.02,.24,accumulation)*meadow;
            float3 mulch=litter*float3(.64,.617,.49)*lerp(.96,.54,accumulation)*(.65+.57*irregular+.46*(patches-.5));
            sod=lerp(sod,mulch,blanket);
            sod*=1-.39*smoothstep(.65,.994,accumulation)*blanket;
            float3 ground = lerp(soil, sod, meadow);
            float drift=coast*(1-cut)*smoothstep(.52,.87,n.y);
            float3 grit=TEX(_ESScree,q*.68+.37*irregular);
            float gravelBar=smoothstep(.29,.77,patches+.22*(gravel-.5)+.2*grit.r);
            float3 shingle=lerp(soil*float3(.71,.8,.91),grit*float3(2.06,1.8,1.48),gravelBar);
            ground = lerp(ground,shingle,drift*.64);

            float tread = _ESTrails.SampleLevel(sampler_ESMeadow,p.xz/(_ESDomain.y+.5)+.5,0).x * interior;
            tread = smoothstep(.12,.94,tread + (gravel-.5)*.42) * (1-cut);
            float3 trodden = TEX(_ESScree,q*.64)*float3(1.73,1.41,1.26);
            ground = lerp(ground,trodden*(.74+.54*patches),tread);
            meadow *= 1-tread;
            float3 wt = pow(abs(n),4);
            wt /= max(.0001, wt.x+wt.y+wt.z);
            float3 fold = BeddingUV(p,patches);
            float3 stone = TEX(_ESStrata, fold.zy) * wt.x + TEX(_ESStrata, fold.xz)*wt.y + TEX(_ESStrata,fold.xy)*wt.z;
            float3 alt=BrokenBeds(fold);
            float blend=BedBlend(p);
            float3 variation=TEX(_ESStrata,alt.zy)*wt.x+TEX(_ESStrata,alt.xz)*wt.y+TEX(_ESStrata,alt.xy)*wt.z;
            stone=lerp(stone,variation,blend);
            float seam=sin(p.y*1.69+p.x*.29+p.z*.14+irregular*5.3+broad*6+2.7*blend);
            stone *= float3(.71,.96,1.25) * (1.04 - .26 * smoothstep(.73,1,seam) * patches);
            stone *= .86 + broad * .45 + .28 * (moss.g-.2);
            float3 joint=0;
            [branch] if (rock>.001 && length(i.rws)<93)
                joint=Joints(p,length(i.rws));
            stone *= 1-.66*joint.x;
            float arid=1-step(.5,abs(_ESSeason.w-4)); // terraced sandstone
            stone*=lerp(1,float3(2.18,1.05,.57),arid);
            ground*=lerp(1,float3(1.49,1.04,.68),arid);
            float3 colour = lerp(ground, stone, rock);
            float4 sediment = SurfaceAt(p.xz)*interior;
            float layer=(sediment.b*255-128)/127*interior;
            // Soften the metre samples only for the high-water mark. Keep
            // sediment at its true position and anchor variation in world space.
            float2 bank=p.xz+.38*(CloudNoise(q*.35,.57).xy-.5);
            float2 tap=float2(.48,.48);
            float damp=.25*(SurfaceAt(bank-tap).a+SurfaceAt(bank+tap).a+
                SurfaceAt(bank+float2(tap.x,-tap.y)).a+SurfaceAt(bank+float2(-tap.x,tap.y)).a);
            float mottling=.64*(gravel-.5)+.36*(patches-.5);
            float soak=interior*saturate(damp+1.6*damp*(1-damp)*mottling);
            wet=max(wet,soak);
            float raised = smoothstep(.035,.31,p.y-i.extra.x);
            float3 fill = soil*float3(1.28,.93,.66) * (.83+.44*gravel);
            colour = lerp(colour,fill,raised*(.87+.13*patches));
            float3 sand = float3(.34,.224,.14)*(.68+irregular*.61+soil.r*.61);
            colour = lerp(colour, sand, saturate(layer)*(.68+.29*patches));
            colour = lerp(colour, lerp(soil,stone,.37),saturate(-layer)*.72);
            float alpine=1-step(.5,abs(_ESSeason.w-1));
            float snow = smoothstep(188-112*alpine,266-148*alpine,p.y+(103-45*alpine)*(irregular-.42)) * smoothstep(.28,.82,n.y+(patches-.5)*.53);
            colour = lerp(colour, float3(.84,.87,.91), snow);
            colour *= lerp(1,.49,wet);
            float2 perturb = lerp(TEX(_ESScreeN,floorUV).xy, TEX(_ESMeadowN,q*.116).xy, meadow) * 2 - 1;
            perturb=lerp(perturb,TEX(_ESLitterN,needleUV).xy*2-1,blanket*(1-tread));
            perturb+=drift*gravelBar*(TEX(_ESScreeN,q*.68+.37*irregular).xy*2-1)*.8;
            float3 fineN = float3(perturb.x, 0, perturb.y);
            float2 a = TEX(_ESStrataN,fold.zy).xy * 2 - 1;
            float2 b = TEX(_ESStrataN,fold.xz).xy * 2 - 1;
            float2 c = TEX(_ESStrataN,fold.xy).xy * 2 - 1;
            a=lerp(a,TEX(_ESStrataN,alt.zy).xy*2-1,blend);
            b=lerp(b,TEX(_ESStrataN,alt.xz).xy*2-1,blend);
            c=lerp(c,TEX(_ESStrataN,alt.xy).xy*2-1,blend);
            float3 cliffN = float3(0,a.y,a.x)*wt.x + float3(b.x,0,b.y)*wt.y + float3(c.xy,0)*wt.z;
            cliffN+=float3(joint.z*.114,joint.y*.43,joint.z*.33);
            float3 normal = normalize(n + lerp(fineN * .74, cliffN * 1.14, rock));
            float4 heat=HeatAt(p.xz)*interior;
            float3 glowing=0;
            [branch] if (heat.y+heat.w+heat.z>.001 || heat.x>.21)
            {
                float2 thermalUV=p.xz+float2(.44,.76)*p.y;
                float2 spot=thermalUV*.72;
                float3 grain=CloudNoise(spot*.42,.37);
                float edge=.54*gravel+.23*grain.x+.23*grain.z;
                [branch] if (heat.y+heat.z>.002)
                {
                    // The consumed litter still has a grain and a normal.
                    // Keep mineral flecks between the blackened fibres, with
                    // a narrow brown margin where only the tips have dried.
                    float detail=max(.42,log2(.2+length(i.rws)*.32));
                    float2 warped=thermalUV+.169*(grain.yx-.5)+.041*(litter.xy-.14);
                    float2 turned=float2(.71*warped.x+.41*warped.y,-.63*warped.x+.53*warped.y);
                    float3 coarse=CloudNoise(turned*.61,detail);
                    float3 flake=CloudNoise(warped*2.52+coarse.xy*.31,detail+.47);
                    float3 bits=CloudNoise(turned*8.91+flake.xy*.36,detail+1.16);
                    float shred=.23*coarse.z+.23*flake.y+.26*bits.x+.17*gravel+.11*grain.y;
                    float front=heat.y*(.62+.81*edge)+heat.z*.097;
                    float charred=smoothstep(.029,.246,front+.46*(shred-.5)*saturate(front*12));
                    float fringe=smoothstep(.006,.083,front)*(1-charred);
                    colour=lerp(colour,colour*float3(1.24,.69,.38),fringe);
                    float patch=.34*grain.x+.23*coarse.x+.23*shred+.2*flake.x;
                    float powder=smoothstep(.52,.83,patch+.063*heat.y-.097*heat.z-.18*wet);
                    float chips=smoothstep(.66,.98,.4*flake.x+.48*bits.x+.16*gravel);
                    float crevices=saturate(.32*coarse.x+.28*flake.x+.41*gravel+.55*(litter.r-.13));
                    float3 ash=float3(.028,.025,.024)*(.13+.68*crevices+.32*bits.x);
                    ash+=float3(.128,.127,.125)*powder*powder*(.21+crevices*.97);
                    ash+=float3(.092,.088,.082)*chips*chips;
                    ash*=lerp(1,.42,wet)*(.33+.98*saturate(gravel+.59*(litter.r-.17)+.37*(bits.x-.5)));
                    ash+=colour*float3(.11,.063,.048);
                    colour=lerp(colour,ash,charred);
                    normal=normalize(normal+charred*float3(bits.x-.5,0,bits.y-.5)*.32);
                    float kelvin=273+1834.53*heat.x;
                    float fire=heat.z+.19*charred;
                    float coals=smoothstep(.73,.981,.18*grain.x+.28*coarse.x+.32*bits.x+.35*flake.x);
                    glowing=ThermalGlow(kelvin+(coarse.y-.33)*119)*fire*
                        (1.71*coals*coals+.28*chips+.056*charred);
                }
                if (heat.w>.002 || heat.x>.21 && heat.y<.06)
                {
                    float exposed=smoothstep(.51,.986,heat.w);
                    float active=smoothstep(.472,.56,heat.w);
                    float3 pos=p*.26;
                    float t=_ESView.x*.093;
                    float3 drift=pos+float3(.26,.98,.23)*t;
                    float3 ripple=CloudNoise(drift.xz,.35)*wt.y+CloudNoise(drift.zy,.35)*wt.x
                        +CloudNoise(drift.xy,.35)*wt.z;
                    // Keep crust in rock coordinates while hot material moves beneath it.
                    float3 layer=pos*1.48+.28*(grain-.5)+.47*exposed*(ripple-.5);
                    float3 pat=CloudNoise(layer.xz,.28)*wt.y+CloudNoise(layer.zy,.28)*wt.x
                        +CloudNoise(layer.xy,.28)*wt.z;
                    float fracture=abs(pat.y-.51)+.078*abs(pat.x-.48);
                    float fissure=1-smoothstep(.003,.022+.046*exposed,fracture);
                    float irregularity=.43*grain.x+.29*pat.z+.28*edge;
                    float stain=smoothstep(.014,.42,heat.w*1.03+(irregularity-.52)*.35);
                    float crust=stain*(.63+.37*smoothstep(.38,.68,pat.x+.19*grain.z));
                    float3 basalt=stone*float3(.214,.181,.173)+float3(.014,.012,.017);
                    colour=lerp(colour,basalt*(.47+.76*grain.z+.42*pat.y),crust);
                    float mouth=smoothstep(.51,.82,.68*pat.z+.38*grain.x+.15*ripple.x)*exposed;
                    float flow=saturate(mouth+fissure*(.78+.24*active));
                    float temp=273+1834.53*heat.x;
                    float blanket=(1-flow)*crust;
                    float localK=temp+saturate((temp-620)*.0017)*
                        ((irregularity-.53)*448-blanket*(245-110*exposed)+flow*153);
                    float intensity=lerp(.66,.24,blanket)+.27*exposed+.72*flow;
                    // The dark chilled rind is continuous underwater. Light
                    // escapes through a moving network of narrow cracks.
                    float covered=stain*smoothstep(.08,.76,water.y)*smoothstep(.08,.7,water.x-p.y);
                    float seam=1-smoothstep(.006,.046,abs(pat.z+.12*(ripple.x-.5)-.52));
                    float cracks=max(fissure,saturate(seam*(.19+.91*pat.y)));
                    float3 pillows=ThermalGlow(temp+92*cracks-290*(1-cracks))
                        *(.015+.74*cracks*cracks);
                    glowing+=lerp(ThermalGlow(localK)*intensity,pillows,covered);
                }
            }
            float3 lit=SurfaceLight(colour,normal,n,i.rws,i.pos.xy,i.extra.y,wet);
            if (_ESView.y<.5 && wet>.14 && delta>-.06)
            {
                float3 eye=normalize(-i.rws);
                float3 dampN=normalize(lerp(n,normal,.36));
                float fresnel=.018+.18*pow(1-saturate(dot(eye,dampN)),5);
                lit+=SkyGradient(reflect(-eye,dampN))*wet*wet*fresnel*i.extra.y*(.42+.55*patches)
                    *smoothstep(-.06,.02,delta);
            }
            lit+=glowing*saturate(1-length(i.rws)*.0016);
            lit=AerialClouds(lit,i.rws,i.pos.xy);
            [branch] if (_WorldSpaceCameraPos.y>780)
                lit=Orbital(normalize(i.rws),_WorldSpaceCameraPos,lit);
            lit=LayerColour(lit,p,heat.x*1834.53);
            return float4(DomainLine(lit,p.xz),1);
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
