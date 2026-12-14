Shader "EarthSandbox/Inland and coastal water"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent-80" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            Cull Off
            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Water
            #include "EarthCommon.hlsl"
            #include "Orbit.hlsl"

            float _ESFineRadius;
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 rws : TEXCOORD0;
                float outer : TEXCOORD1;
                float3 waveN : TEXCOORD2;
                float crestHeight : TEXCOORD3;
                float coverage : TEXCOORD4;
            };

            // Sample a cubic B-spline on a half-metre display mesh. Four bilinear
            // fetches give the separable weights 1:4:1 at survey points and
            // 1:23:23:1 at half steps. Ignore dry extensions at the waterline.
            float Sheet(float2 p,out float3 waveN,out float crestHeight)
            {
                float4 centre=WaterAt(p);
                float2 span=lerp(1.0/3.0,13.0/24.0,step(.25,frac(p+.125)));
                float2 a=WaterAt(p-span).xy,b=WaterAt(p+float2(span.x,-span.y)).xy;
                float2 c=WaterAt(p+float2(-span.x,span.y)).xy,d=WaterAt(p+span).xy;
                float4 levels=float4(a.x,b.x,c.x,d.x);
                float4 wet=step(0,float4(a.y,b.y,c.y,d.y));
                levels=lerp(centre.x,levels,wet);
                float2 tilt=float2(levels.y+levels.w-levels.x-levels.z,
                    levels.z+levels.w-levels.x-levels.y)/(.001+4*span);
                waveN=normalize(float3(-tilt.x,1,-tilt.y));
                float fit=clamp(dot(levels,.25)-centre.x,-.62,.62);
                float influence=smoothstep(.074,1.1,centre.y);
                // A bounded correction also rounds shallow fronts without
                // lifting a sheet over a dry bank or erasing narrow streams.
                float allowance=max(.0,centre.y)*.24;
                float shallow=clamp(fit*.74,-allowance,allowance);
                float h=centre.x+lerp(shallow,fit,influence);
                // Restore part of the broad crest that the spline attenuates.
                // Never project displaced land into neighbouring water.
                crestHeight=0;
                [branch] if (centre.y>.074)
                {
                    float2 e=WaterAt(p+float2(2,0)).xy,w=WaterAt(p-float2(2,0)).xy;
                    float2 n=WaterAt(p+float2(0,2)).xy,s=WaterAt(p-float2(0,2)).xy;
                    float4 valid=step(.052,float4(e.y,w.y,n.y,s.y));
                    float curvature=dot((h-float4(e.x,w.x,n.x,s.x))*valid,.25);
                    h+=influence*clamp(.236*curvature,-.28,.34)*smoothstep(.038,.27,abs(curvature));
                    crestHeight=max(0,curvature);
                }
                return h;
            }

            float4 _ESSeaH,_ESSeaT,_ESSeaX,_ESSeaZ;
            float4 SeaPhase(float2 p)
            {
                return _ESSeaT-_ESSeaX*p.x-_ESSeaZ*(p.y+_ESDomain.x);
            }

        float4 _ESRayA,_ESRayB,_ESShapeA,_ESShapeB;
        float _ESPulsesA,_ESPulsesB;
        // Analytic continuation of Surge.Level. Return height, horizontal
        // normal components and foam at the leading shoulder.
        float4 LongWave(float2 p,float4 ray,float4 shape,float count)
        {
            float2 d=p-ray.xy,side=float2(-ray.w,ray.z);
            float crossRay=dot(d,side);
            float2 curves=crossRay*float2(.039,.103);
            float2 offsets,rates;
            sincos(curves,offsets,rates);
            float warp=.00012*crossRay*crossRay+dot(float2(4,1.46),offsets);
            float t=(shape.z-dot(d,ray.zw)+warp)/shape.w;
            float j=clamp(floor(t+.38),0,count-1);
            t-=j;
            if (abs(crossRay)>=shape.y || t<-.38 || t>.62) return 0;
            float span=t<0 ? .18 : .38;
            float3 x=clamp(float3(t,t+.245,t-.46)/float3(span,.14,.18),-1,1);
            float3 a=abs(x);
            float scale=j==0 ? (count>1 ? .82 : 1) : 1/(1+.23*(j-1));
            float3 weights=float3(1,-.19,-.16)*shape.x*scale*(.93+.07*cos(crossRay*.052))*(1-smoothstep(.48,1,abs(crossRay)/shape.y));
            float h=dot(weights,1-a*a*(3-2*a));
            float slope=dot(weights,-6*x*(1-a)/float3(span,.14,.18))/shape.w;
            float curve=.00024*crossRay+dot(float2(.156,.15038),rates);
            float cap=smoothstep(.22,.82,slope)*(.42+.16*rates.x+.13*offsets.y);
            return float4(h,slope*(ray.zw-curve*side),cap);
        }
        float4 Train(float2 p)
        {
            float4 q=0;
            float2 back=clamp(p,-_ESDomain.x,_ESDomain.x)-p;
            [branch] if (_ESPulsesA>0)
                q+=LongWave(p,_ESRayA,_ESShapeA,_ESPulsesA)*(1-smoothstep(0,36,-dot(back,_ESRayA.zw)));
            [branch] if (_ESPulsesB>0)
                q+=LongWave(p,_ESRayB,_ESShapeB,_ESPulsesB)*(1-smoothstep(0,36,-dot(back,_ESRayB.zw)));
            return q;
        }
        float Offshore(float2 p,out float3 waveN,out float crestHeight)
            {
                float4 a,b;
                sincos(SeaPhase(p),a,b);
                float2 join=clamp(p,-_ESDomain.x,_ESDomain.x);
                float distance=length(p-join);
                float fade=1-smoothstep(245,624,distance);
            float4 surge=Train(p);
            crestHeight=surge.w*smoothstep(0,25,distance);
            float level=dot(_ESSeaH,a)*fade+surge.x;
            float4 slope=_ESSeaH*b*fade;
            waveN=normalize(float3(dot(slope,_ESSeaX)+surge.y,1,dot(slope,_ESSeaZ)+surge.z));
                [branch] if (distance<24 && WaterAt(join).y>=0)
                {
                    float3 normal;
                    float crest;
                    float h=Sheet(join,normal,crest);
                float residual=h-dot(_ESSeaH,sin(SeaPhase(join)))-Train(join).x;
                    float taper=1-smoothstep(0,24,distance);
                    level+=taper*residual;
                    waveN=normalize(lerp(waveN,normal,taper));
                }
                return level;
            }

            Varyings Vert(float3 position : POSITION)
            {
                Varyings o;
                float3 p = GetAbsolutePositionWS(TransformObjectToWorld(position));
                o.outer = position.y < -.5 ? 1 : 0;
                p.y=0;
                o.waveN=float3(0,1,0);
                o.crestHeight=0;
                o.coverage=0;
            [branch] if (o.outer) p.y=Offshore(p.xz,o.waveN,o.crestHeight);
                else
                {
                    float limit=_ESDomain.x-_ESFineRadius;
                    float2 origin=clamp(round(_WorldSpaceCameraPos.xz),-limit,limit);
                    if (position.y>.5) p.xz+=origin;
                    else
                    {
                        float2 d=abs(position.xz-origin);
                        o.coverage=max(d.x,d.y)<_ESFineRadius ? -1 : 0;
                    }
                    p.y=Sheet(p.xz,o.waveN,o.crestHeight);
                }
                o.rws = GetCameraRelativePositionWS(p);
                o.pos = TransformWorldToHClip(o.rws);
                return o;
            }

            float SceneDistance(float2 uv)
            {
                float d = SampleCameraDepth(saturate(uv));
                return LinearEyeDepth(d, _ZBufferParams);
            }

            float3 Reflection(float3 origin, float3 ray, float3 sky)
            {
                float travel = .2;
                float3 viewDir = TransformWorldToViewDir(ray);
                float z = -TransformWorldToView(origin).z;
                float3 colour = sky;
                float2 blocked=0;
                [loop] for (int k = 0; k < 19; ++k)
                {
                    float3 q = origin + ray * travel;
                    float2 uv = ComputeNormalizedDeviceCoordinates(q,UNITY_MATRIX_VP);
                    float2 side=abs(uv-.5);
                    if (side.y>.499 || side.x>.65) break;
                    uv.x-=2*sign(uv.x-.5)*max(0,side.x-.489);
                    float scene = SceneDistance(uv);
                    float expected=z-viewDir.z*travel;
                    float gap=expected-scene;
                    if (gap>0)
                    {
                        // A thin object can hide a whole row of distant forest.
                        // A large depth jump between steps can still be a hit
                        // when it lies *ahead* of the reflecting point.
                        if (gap<.48+travel*.29 || (scene>z-.04 && viewDir.z<-.03))
                        {
                            float2 fade=1-smoothstep(float2(.465,.43),float2(.65,.5),side);
                            return lerp(sky, SampleCameraColor(uv), fade.x*fade.y*.91);
                        }
                        if (ray.y<.39 && viewDir.z<-.13) blocked=uv;
                    }
                    // Once the reflected ray clears the foreground, a
                    // suspended object no longer hides the far shore. Do
                    // not stretch the band above it down to the water.
                    else blocked=0;
                    travel = travel * 1.36 + .12;
                }
                // Complete a missing background using the first band visible
                // above the occluder. Never reflect the foreground behind us.
                [branch] if (blocked.y>0)
                {
                    // Thin foreground blades must not pull a strip of
                    // submerged shore into every step along the reflected ray.
                    const float2 next=float2(.009,0);
                    if (min(SceneDistance(blocked-next),SceneDistance(blocked+next))>=z-.04) return sky;
                    float signY=sign(ComputeNormalizedDeviceCoordinates(origin+float3(0,.25,0),UNITY_MATRIX_VP).y-
                                     ComputeNormalizedDeviceCoordinates(origin,UNITY_MATRIX_VP).y);
                    float skip=.012;
                    [unroll] for (int j=0;j<5;j++)
                    {
                        float2 uv=blocked+float2(0,skip*signY);
                        if (uv.y<.004 || uv.y>.996) break;
                        float scene=SceneDistance(uv);
                        if (scene>z+.46)
                        {
                            colour=lerp(sky,SampleCameraColor(uv),.89-skip);
                            break;
                        }
                        skip*=1.88;
                    }
                }
                return colour;
            }

            float2 Slopes(float2 p, float t, float2 flow, float2 wind,float footprint)
            {
                // Keep all phases in world space. Rotating a distant UV by the local
                // wind would give a visible kink at every flow-grid boundary.
                float2 d = normalize(wind + flow*.19 + .0001);
                float2 q = p - _ESCloud.xy*.082;
                // Warp the short wind waves by a longer, oblique field.
                // A repeated square in the normal map reads as converging
                // stripes in a view that skims the sea.
                float2 local=float2(.889*q.x+.457*q.y,.889*q.y-.457*q.x);
                // Filter individual bands across a foreshortened footprint.
                // A horizontal strip near the horizon spans several wavelets.
                float baseLod=log2(.001+footprint*256);
                float2 gust=CloudNoise(local*float2(.0193,.0149)-t*.004,max(1.02,baseLod-5.69)).zy-.5;
                float2 curl = CloudNoise(local*.086+gust*.24-t*.014,max(1.12,baseLod-3.54)).xy - .5;
                float2 drift = q + curl*.57+gust*2.93;
                float2 broad = CloudNoise(drift*float2(.139,.187) + t*.004,max(.62,baseLod-2.42)).xy-.5;
                float2 cap = CloudNoise(drift*.674 - _ESCloud.xy*.021,max(.17,baseLod-.57)).xy-.5;
                float2 jitter = CloudNoise(p*1.732+t*.116,max(.42,baseLod+.79)).xy-.5;
                float2 a = broad*1.68 + .92*cap + .69*jitter;
                float phaseA = dot(drift,float2(6.3,4.7)) + 3*broad.x - t*.88;
                float phaseB = dot(drift,float2(3.16,-8.1)) + 4*curl.y + t*1.84;
                a += (sin(phaseA)*float2(.31,.17)+cos(phaseB)*float2(.075,-.133))*(1-smoothstep(.083,.55,footprint));
                return a + d*dot(a,d)*.29 + curl*1.05 + gust*.91;
            }

            // Advect two overlapping bands of detail. A band resets only while the
            // other owns the full weight, even with a rapidly reversing current.
            float3 FoamPattern(float2 p,float2 flow,float seconds)
            {
                float phase=frac(seconds*.83), other=frac(phase+.5);
                float2 offset=flow*.81;
                float3 a=CloudNoise((p-(phase-.5)*offset)*.226,.27);
                float3 b=CloudNoise((p-(other-.5)*offset)*.226+.618,.27);
                return lerp(a,b,abs(2*phase-1));
            }

            int _ESWakeCount;
            float4 _ESWakes[6], _ESCuts[6];

            // A short train of ripples from the wetted cross-section, with
            // the longer crests leading. This perturbs the normal and aeration
            // in the near field only. Water volume and elevation stay on the grid.
            float3 EntryRipples(float3 p,float2 noise,float depth)
            {
                float3 response=0;
                [loop] for (int k=0;k<_ESWakeCount;k++)
                {
                    float4 origin=_ESWakes[k], shape=_ESCuts[k];
                    float2 delta=p.xz-origin.xy;
                    float r=shape.z;
                    float age=origin.z;
                    float extent=r*2.71+age*(1.5+.89*r)+length(shape.xy);
                    if (dot(delta,delta)>extent*extent || abs(p.y-shape.w)>.65+r) continue;
                    float axis=clamp(dot(delta,shape.xy)/(.001+dot(shape.xy,shape.xy)),-1,1);
                    delta-=shape.xy*axis;
                    float radial=length(delta);
                    float2 dir=delta/(.004+radial);
                    float front=r*smoothstep(0,.143,age)+age*sqrt(4.2*r);
                    float dist=(radial-front+dot(dir,noise)*(.19+.33*r))/(.15+.47*r+.086*age);
                    if (dist>1.78) continue;
                    float strength=origin.w*smoothstep(.0,.06,age)*smoothstep(.04,.19,depth);
                    float2 midway=lerp(p.xz,origin.xy,.45);
                    float2 between=WaterAt(midway).xy;
                    strength*=smoothstep(0,.12,between.y)*(1-smoothstep(.5,1.54,abs(between.x-shape.w)));
                    float band=exp2(-max(.55*dist*dist,2.9*dist));
                    float slope=sin((dist-1.25)*dist*1.83+age*1.26);
                    response.xy+=dir*strength*band*(.068+.154*slope);
                    float lace=exp2(-2.7*dist*dist);
                    float boil=1-smoothstep(.2,1.45,radial/r);
                    response.z+=strength*(.53*lace+.79*boil+.11*band);
                }
                return clamp(response,float3(-.33,-.33,0),float3(.33,.33,1));
            }

            float4 Water(Varyings i) : SV_Target
            {
                float3 p = GetAbsolutePositionWS(i.rws);
                float edge = max(abs(p.x),abs(p.z)) - _ESDomain.x;
                float transition=smoothstep(0,8,edge);
                float4 coast=WaterAt(p.xz);
                float4 column=i.outer ? lerp(float4(0,max(.04,coast.y),coast.zw),float4(0,16,0,0),transition) : coast;
                clip(min(column.y+.001,i.coverage));
                float t = _ESView.x;
                float2 uv = i.pos.xy * _ScreenSize.zw;
                [branch] if (_ESLayers.x>5.5 && !i.outer)
                {
                    // Leave the underwater contours visible at their true location.
                    float3 bed=SampleCameraColor(uv);
                    return float4(lerp(bed,float3(.035,.275,.45),.095*saturate(column.y*2)),1);
                }
                float3 v = normalize(-i.rws);
                float range = length(i.rws);
                float z = -TransformWorldToView(i.rws).z;
                float path = max(0,SceneDistance(uv)-z);
                float3 waveN = normalize(i.waveN);
                float2 wind=lerp(WindOnWater(p.xz),_ESSky.zw,transition)*.08;
                float rain = AirAt(p.xz).w;
                float4 surface=SurfaceAt(p.xz)*(1-transition);
                float2 waterNoise = CloudNoise(float2(.079*p.x+.036*p.z,.063*p.z-.027*p.x) - t*.008,.78).xz-.5;
                // Limit stretching at sharp velocity changes. Flow detail is
                // transported by the two overlapping bands below.
                float speed=length(column.zw);
                float2 current=column.zw/(1+.15*speed);
                float2 advected = p.xz + .63*waterNoise - current*.17;
                float3 turbulence = CloudNoise(advected*.49 + float2(.036,.014)*t, .32);
                float4 heat = i.outer ? 0 : HeatAt(p.xz+waterNoise*.69+(turbulence.yz-.5)*.27);
                float rolling=smoothstep(.027,.059,heat.x+(turbulence.x-.5)*.012)*(1-step(.01,heat.w));
                [branch] if (rolling>.001)
                {
                    // Convection breaks a uniformly hot surface into patches
                    // of upwelling and clearer water between the bubbles.
                    float2 cells=p.xz*.116+waterNoise*.29+t*float2(.026,-.034);
                    float3 plume=CloudNoise(cells,.62);
                    rolling*=.16+.84*smoothstep(.28,.78,.58*plume.y+.29*plume.x+.13*turbulence.z);
                }
                float3 wake=0;
                [branch] if (_ESWakeCount>0 && !i.outer) wake=EntryRipples(p,waterNoise,column.y);
                float agitation = max(surface.r,wake.z)+rolling*.28;
                float dirt = SuspendedMineral(surface.g,column.y);
                float spilling=smoothstep(.06,.93,i.crestHeight)*smoothstep(.72,3.47,speed+1-waveN.y);
                // Wind ripples ride on the surface, but only the moving,
                // forward-leaning lip entrains air between the one-metre columns.
                float bore=smoothstep(2.4,4.5,column.y)*smoothstep(.08,.35,1-waveN.y)
                    *smoothstep(.18,1.04,dot(column.zw,waveN.xz))*smoothstep(.01,.48,i.crestHeight);
                spilling=max(spilling,i.outer ? i.crestHeight : bore);
                if(i.outer && spilling>0) spilling*=smoothstep(.19,.76,CloudNoise(p.xz*.018+t*.016,.48).x);
                float3 swirls=.5;
                float moving=smoothstep(.27,1.82,speed);
                [branch] if (spilling+agitation+dirt+moving>.004)
                {
                    swirls=FoamPattern(p.xz+.56*waterNoise,current,t);
                    turbulence=lerp(turbulence,swirls,moving*.58);
                    dirt*=lerp(.71,1.29,saturate(swirls.y+.54*swirls.x+.56*turbulence.z-.54));
                    agitation=max(agitation,.72*spilling);
                }
                float dx=length(ddx(p.xz)),dy=length(ddy(p.xz));
                float footprint=max(.18*max(dx,dy),sqrt(dx*dy));
                float2 ripple = Slopes(p.xz, t, column.zw, wind,footprint);
                ripple+=moving*(swirls.xy-.5)*1.1;
                if (rain>.005 && range < 75)
                {
                    float2 raindrop = p.xz*3.9;
                    float2 cell = floor(raindrop);
                    float2 dir = frac(raindrop)-.5;
                    float r2 = length(dir);
                    float age = frac(t*2.48 + Hash21(cell));
                    float delta = r2-age*.52;
                    ripple += rain*(1-age)*sin(delta*59)*exp(-abs(delta)*16)*dir/(r2+.06)*3;
                }
                float rough = (.024 + .104 * min(1.8,length(wind)) + min(.11,speed*.04)) / (1 + .014 * range);
                ripple += waterNoise*.58 + 5.2*agitation*(turbulence.xz-.5);
                if (rolling>.001)
                {
                    float3 bubbles=CloudNoise(advected*1.19+t*.36+.28*turbulence.xy,.53);
                    ripple+=rolling*5.2*(bubbles.xy-.5);
                    agitation+=rolling*.57*smoothstep(.52,.84,bubbles.z);
                }
                float3 n = normalize(waveN + rough * float3(ripple.x,0,ripple.y)+float3(wake.x,0,wake.y));
                float shadow = SunMask(i.rws, float3(0,1,0), i.pos.xy);
                float2 refractUV = clamp(uv + float2(n.x, n.z) * .055 * saturate(path*.5),.001,.999);
                if (SceneDistance(refractUV) < z) refractUV = uv;
                float3 through = SampleCameraColor(refractUV);

                float cosine = saturate(dot(v,n));
                if (_ESView.y > .5)
                {
                    float window = smoothstep(.60,.69,dot(-n,v));
                    float3 slant = float3(.012,.092,.118);
                    float3 underside = slant*(.93+.42*turbulence.x+.24*ripple.y);
                    float3 sky = through*float3(.64,.845,.92)+float3(.022,.073,.087);
                    float3 water = lerp(underside, sky, window);
                    water = lerp(water,float3(.288,.452,.453),saturate(agitation*(.29+turbulence.x)));
                    // Dilute the silt towards the aerated underside, retaining
                    // the motion of a breaking lip even above a dense plume.
                    float suspended=WaterPath(i.rws,dirt*(.72-.32*saturate(agitation)));
                    float3 submerged=LayerColour(InWater(water,i.rws,suspended),p,heat.x*1834.53);
                    return float4(DomainLine(submerged,p.xz),1);
                }

                float3 r = reflect(-v, n);
                float3 sky = SkyGradient(r);
                // A downward reflected ray strikes the back of the next wave.
                // The opaque depth buffer only contains the distant seabed
                // there. Use the horizon and attenuate the second bounce.
                float3 reflected=sky;
                float farReflection=smoothstep(14,33,range)*smoothstep(.43,2.3,column.y);
                float useRay=lerp(1,smoothstep(-.016,.019,r.y),farReflection);
                [branch] if (useRay>.001)
                {
                    float3 hit=Reflection(i.rws+float3(0,.055,0),r,sky);
                    reflected=lerp(sky,hit,useRay);
                }
                float fresnel = .029 + .89 * pow(1 - cosine, 5);
                float pool = smoothstep(.021,.135, column.y);
                fresnel *= lerp(.34,1,pool) * smoothstep(.31,.75,n.y)*
                    lerp(1-.74*farReflection,1,smoothstep(-.132,.003,r.y));
                float3 deep = lerp(float3(.011,.109,.119),float3(.004,.061,.085),saturate(column.y / 13));
                deep *= lerp(.53,1.27,shadow);
                float dense=saturate(.16*swirls.z+.98*dirt);
                float3 sediment=lerp(float3(.128,.151,.119),float3(.227,.139,.067),dense);
                deep = lerp(deep,sediment*(.45+.8*shadow),1-exp(-2.61*dirt));
                float3 transmittance = exp(-(float3(.72,.37,.31)+4.2*dirt)*path);
                float3 result = lerp(deep,through,transmittance);
                result=lerp(result,reflected,fresnel);
                if (_ESGlowCount>0)
                {
                    result+=FireLight(p,n)*float3(.011,.016,.017);
                    [loop] for (int j=0;j<_ESGlowCount;j++)
                    {
                        float3 delta=_ESGlow[j].xyz-p;
                        float strength=_ESGlow[j].w/(.43+dot(delta,delta));
                        result+=float3(1,.28,.038)*pow(saturate(dot(r,normalize(delta))),53)*strength*1.58;
                    }
                }
                float power = lerp(1010,265,smoothstep(22,150,range));
                float shine = pow(saturate(dot(r,_Sunward)),power);
                result += shadow * float3(6.8,6.2,4.9) * shine*(power/1010);
                [branch] if (_ESDirect.w>0)
                {
                    float3 lightDir;
                    float flash=FlashAt(p,lightDir);
                    float spec=pow(saturate(dot(r,lightDir)),.29*power);
                    result+=flash*(float3(.029,.061,.076)+float3(8.9,6.6,4.9)*spec);
                }
                float flow=speed;
                float foam=pool*saturate(flow*.65-1.15)*smoothstep(.49,.84,turbulence.x);
                float crest=saturate((1-waveN.y)*5)*smoothstep(1.32,6.58,flow);
                float2 broken=p.xz*.16+(turbulence.xz-.5)*.087-t*.023+moving*(swirls.xy-.5)*.18;
                float rippleMask=CloudNoise(broken,.29).x;
                float lace=CloudNoise(broken*3.7+.023*t,.53).z;
                foam=max(foam,crest*smoothstep(.37,.75,.49*lace+.42*rippleMask+.28*turbulence.x));
                if (agitation>.002)
                {
                    float fine = CloudNoise(advected*1.14+t*.062,.38).x;
                    float holes = .27*turbulence.x+.17*turbulence.z+.29*fine+.27*swirls.x;
                    float cell=CloudNoise((advected+.052*turbulence.xz)*3.24+.115*t,.34).x;
                    float eddy=CloudNoise(advected*.058+waterNoise*.39+t*.007,1.07).r;
                    float white = smoothstep(.51,.94,.81*holes+.43*agitation+.16*(cell-.5)+.35*(eddy-.56));
                    foam=max(foam,saturate(agitation*2.36)*pool*white*smoothstep(.12,.56,rippleMask+.29*(lace-.5)));
                    float streaks=saturate(.65*swirls.x+.44*swirls.z+.77*(fine-.5));
                    float breaking=spilling*smoothstep(.46,.97,streaks+.46*(lace-.65)+.16*spilling);
                    float bubbles=smoothstep(.47,.99,holes+.42*wake.z+.46*(cell-.5)+.31*(rippleMask-.5));
                    float froth=bore*smoothstep(.23,.83,holes+.48*(swirls.z-.43)+.36*(rippleMask-.53));
                    foam=max(foam,max(froth,max(breaking,wake.z*bubbles)));
                    result = lerp(result,float3(.134,.324,.345)*(.41+.56*shadow),agitation*(.2+.28*swirls.y+.25*eddy));
                }
                // Broken foam still transmits light through the water below it.
                float lightness=.56+.44*turbulence.x+.22*(rippleMask-.5)+.18*swirls.z;
                float flecks=saturate(.63+.53*turbulence.x+.47*(swirls.y-.58));
                result = lerp(result, float3(.63,.77,.79)*(.39+.63*shadow)*lightness,foam*flecks*.86);
                result = lerp(result, lerp(float3(.68,.793,.902),float3(.33,.42,.51),_ESSky.y), 1 - exp(-range*(.00108+.0065*_ESSky.y)*(1-.52*smoothstep(120,590,_WorldSpaceCameraPos.y))));
                result=AerialClouds(result,i.rws,i.pos.xy);
                [branch] if (_WorldSpaceCameraPos.y>780)
                    result=Orbital(normalize(i.rws),_WorldSpaceCameraPos,result);
                // Feather the last few centimetres into the actual bank.
                [branch] if (!i.outer && (path<.26 || column.y<.16))
                {
                    float margin=.066*(turbulence.y-.5)+.024*(lace-.5);
                    float contact=smoothstep(0,.176,path+margin)*smoothstep(.0,.095,column.y+margin*.47);
                    result=lerp(SampleCameraColor(uv),result,contact);
                }
                result=LayerColour(result,p,heat.x*1834.53);
                return float4(DomainLine(result,p.xz),1);
            }
            ENDHLSL
        }
    }
}
