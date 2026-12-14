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
                o.pos=layer.x>6.5 ? float4(uv.xy,UNITY_NEAR_CLIP_VALUE,1) : TransformWorldToHClip(o.relative);
                o.uv=uv;
                o.layer=layer;
                return o;
            }

            // One turbulent volume changes continuously from an incandescent
            // sphere to an overturning cloud. The sample positions are world
            // anchored so orbiting the camera reveals the far side.
            float4 RisingVolume(Varyings i)
            {
                float2 uv=i.pos.xy*_ScreenSize.zw;
                float3 ray=normalize(ComputeWorldSpacePosition(uv,UNITY_NEAR_CLIP_VALUE,UNITY_MATRIX_I_VP));
                float radius=max(.1,i.uv.w);
                float age=i.uv.z;
                float fold=smoothstep(.15,1.48,age);
                float hot=1-smoothstep(.03,1.26,age);
                float3 origin=-i.relative/radius;
                float along=-dot(origin,ray);
                float3 mid=origin+along*ray;
                float disc=1.97-dot(mid,mid);
                if (disc<=0 || along< -1.41) return 0;
                float halfChord=sqrt(disc);
                float a=max(0,along-halfChord);
                float depth=LinearEyeDepth(SampleCameraDepth(uv),_ZBufferParams);
                float b=min(along+halfChord,depth/(radius*max(.001,-TransformWorldToViewDir(ray).z)));
                if (b<=a) return 0;
                // Wide nearby volumes cover more pixels. Sample fewer
                // points over their smooth interior and preserve opacity.
                int samples=dot(origin,origin)<6 ? 12 : 17;
                float tick=(b-a)/samples;
                float3 sun=_ESDirect.xyz;
                float3 sum=0;
                float trans=1;
                float turn=age/(1+.34*age);
                float jitter=frac(52.982*frac(dot(floor(i.pos.xy),float2(.06711056,.00583715))));
                [loop] for(int j=0;j<samples;j++)
                {
                    float3 p=origin+ray*(a+(j+.28+.44*jitter)*tick);
                    float radial=length(p.xz);
                    float2 section=float2(radial-.61,p.y+.07);
                    float ring=length(section*float2(.84,1))-.40;
                    float crown=length(float3(p.xz*.67,p.y-.136))-.4;
                    float shape=lerp(length(p)-.88,min(ring,crown),fold);
                    if (shape>.34) continue;
                    // Draw hot material up the middle and roll it over the lip.
                    float3 q=p;
                    q.y-=turn*(.36-.52*radial);
                    q.xz*=1-.47*turn*p.y;
                    q=q*.34+float3(.27,.51,.13);
                    float3 w=_ESBillows.SampleLevel(sampler_ESFractus,q,.2).rgb;
                    float3 v=_ESBillows.SampleLevel(sampler_ESFractus,q*3.24+w*.37,.41).rgb;
                    float3 f=_ESBillows.SampleLevel(sampler_ESFractus,q*9.14+v*.38,.7).rgb;
                    float noise=.54*w.x+.27*v.g+.19*f.z;
                    float border=shape+(.53-noise)*(.41+.69*fold);
                    float density=smoothstep(-.12,.14,-border);
                    float alpha=1-exp2(-density*tick*11);
                    if (alpha<.002) continue;
                    float3 normal=normalize(p+1.47*(w-.5)+.92*(v-.5)+.5*(f-.5));
                    float shine=saturate(.46+.54*dot(sun,normal)+.41*p.y);
                    float cloud=.35+.74*noise+.24*f.r;
                    float3 smoke=lerp(float3(.066,.049,.045),float3(.84,.78,.68),shine*shine)*cloud;
                    float t=saturate(hot+1.14*(noise-.5)+.45*(f.g-.5)-.39*border-.14*radial);
                    float3 ember=lerp(float3(1.29,.079,.002),float3(4.8,1.36,.12),smoothstep(.27,.76,t));
                    ember=lerp(ember,float3(9,7.62,4.92),smoothstep(.86,1.21,t+.48*exp2(-age*19)));
                    float3 emission=ember*hot*smoothstep(.13,.84,t)*(.23+.85*v.z);
                    emission*=lerp(float3(1,1,1),float3(1,.43,.17),smoothstep(.08,.53,age));
                    sum+=trans*alpha*(emission+smoke*(1-.76*hot));
                    trans*=1-alpha;
                    if(trans<.025) break;
                }
                float opacity=i.layer.y*(_ESLayers.x>.5 ? .012 : 1)*lerp(1,.12,_ESView.y);
                return float4(sum*opacity,(1-trans)*opacity);
            }

            float4 Light(Varyings i) : SV_Target
            {
                [branch] if(i.layer.x>6.5) return RisingVolume(i);
                float3 p=GetAbsolutePositionWS(i.relative);
                float2 uv=i.uv.xy;
                float age=i.uv.z;
                float flux=i.uv.w*(_ESLayers.x>.5 ? .14 : 1);
                float seed=i.layer.y;
                int layer=(int)(i.layer.x+.5);
                float r2=dot(uv,uv);
                float distanceM=length(i.relative);
                float high=smoothstep(0,20000,_WorldSpaceCameraPos.y);
                float shadow=ThroughCloud(_WorldSpaceCameraPos,i.relative);
                shadow*=lerp(1,.23,_ESView.y);
                if (layer==0)
                {
                    // Release time is shared by neighbouring strips. Keep the
                    // knots attached to that gas as wind advects the column.
                    float u=uv.x;
                    float parcel=uv.y;
                    float cool=1-exp2(-max(age,0)*19);
                    float heat=1-cool;
                    float broken=smoothstep(.13,2.6,age);
                    float low=smoothstep(13,163,p.y);
                    float gate=lerp(smoothstep(3,42,p.y)*exp2(-age*2.68),1,low);
                    float lod=max(.1,log2(.32+distanceM*.00064));
                    float2 shape=float2(parcel*1.94+seed,parcel*.81-seed);
                    float3 wave=CloudNoise(shape+float2(.03,u*.029),.49);
                    float2 axis=float2(u*(.054+.17*cool),parcel*13.71+seed);
                    float3 air=CloudNoise(axis+wave.xz*.083+float2(seed,age*.021),lod);
                    float2 drag=float2(air.y-.5,air.x-.5)*(.022+.13*broken);
                    float3 fine=CloudNoise(axis*float2(2.03,4.34)+drag+float2(age*.025,seed),lod+.66);
                    float3 curls=CloudNoise(axis*float2(4.03,9.87)+.12*fine.xy+seed,lod+1.2);
                    float wiggle=.68*(wave.y-.5)+.37*(air.x-.5)+.19*(fine.y-.5);
                    float centre=u+wiggle*(.13+.52*cool+.39*broken);
                    float strip=exp2(-age*9)*saturate(1.3-distanceM/2800);
                    float curl=1-exp2(-max(0,age)*167);
                    float2 hotAxis=float2(.38*u+seed,parcel*45)+float2(.039,.021)*air.rg;
                    float3 bubble=CloudNoise(hotAxis,1+lod);
                    float3 turbulence=CloudNoise(hotAxis*float2(1.91,3.65)+.14*bubble.zx,1.2+lod);
                    float rollup=(.63*(bubble.g-.5)+.27*(turbulence.r-.5)+.33*(fine.y-.5));
                    centre+=strip*curl*(.24*(air.r-.5)+.4*rollup);
                    float x=abs(centre);
                    float skirt=1-smoothstep(.59,1,abs(u));
                    float density=saturate(.28*wave.x+.37*air.b+.26*fine.x+.15*curls.y);
                    float width=.23+.38*density+.22*cool*density;
                    float chord=x/width;
                    float roll=exp2(-chord*chord*2.97);
                    float side=abs(x-.23-.16*(air.y-.5));
                    float wall=exp2(-93*side*side);
                    float dust=smoothstep(.25,.79,density+.081*wall);
                    float billow=lerp(roll,wall,.37*broken);
                    float smokeOpacity=saturate(.079*roll+billow*(.27+.95*dust)+dust*.52*roll);
                    float ragged=1-.89*broken*smoothstep(.34,.72,.57*fine.z+.32*air.x+.2*wave.x);
                    float fade=(1-smoothstep(12,40,age))*exp2(-.023*age);
                    float lamina=lerp(1,ragged,broken);
                    shadow*=gate*skirt;
                    float alpha=smokeOpacity*flux*shadow*fade*lamina*(.63+.27*density);
                    float shade=saturate(.14+.44*air.y+.37*fine.b+.29*dust-.093*centre);
                    float3 smoke=lerp(float3(.19,.155,.126),float3(1.53,1.67,1.79),shade)*lerp(1,.69,high);
                    float attenuation=lerp(1,.42+.82*smoothstep(.29,.79,bubble.r*.73+.39*turbulence.x),.87*strip*curl);
                    float inner=exp2(-x*x*(69+74*cool))*attenuation;
                    float tuft=exp2(-pow(abs(x+.096*(fine.z-.5)),2)*9.2);
                    float stream=smoothstep(.23,.8,.27*air.r+.35*fine.y+.51*curls.z);
                    float cell=saturate(.56*bubble.x+.28*turbulence.x+.24*fine.y);
                    float shell=saturate(tuft*(.16+.31*density+.43*stream)+.17*roll);
                    float skin=exp2(-x*x*4.2)*smoothstep(.46,.83,cell-.25*x);
                    shell=lerp(shell,.37*shell+1.73*skin,strip*(.34+.65*curl));
                    float3 hot=lerp(float3(1.55,.29,.038),float3(1.7,1.83,2.2),saturate(.15+heat*inner));
                    float3 plasma=hot*heat*flux*flux*(inner*(.33+1.39*stream)+.088*roll);
                    plasma+=float3(1.78,.47,.127)*shell*flux*exp2(-age*11)*(.17+.93*stream);
                    float thickening=smoothstep(.002,.078,age);
                    float knot=smoothstep(.32,.84,.6*air.g+.27*fine.g+.29*curls.y);
                    float spark=smoothstep(.58,.89,.51*turbulence.y+.36*bubble.b+.23*fine.x);
                    float curtain=exp2(-x*x*6.7)*saturate(1.53-2.25*cell+.3*roll);
                    plasma+=float3(1.8,.55,.12)*(curtain*.31+spark*skirt*1.04)*strip*curl*flux;
                    float shred=lerp(1,.3+1.04*knot,thickening*(1-broken));
                    alpha*=shred;
                    float nearGround=1-smoothstep(30,220,p.y);
                    alpha*=1-nearGround*(.18+.39*cool);
                    plasma*=1-nearGround*.51;
                    return float4(smoke*alpha+plasma*shadow,alpha);
                }

                clip(1-r2);
                float r=sqrt(r2);
                float3 v=CloudNoise(uv*.27+seed+_ESView.x*.183,1);
                if(layer==5)
                {
                    float3 pos=float3(uv*.34+seed,.031*age+seed*.21);
                    float4 density=_ESBillows.SampleLevel(sampler_ESFractus,pos,.1);
                    float4 curl=_ESBillows.SampleLevel(sampler_ESFractus,pos*2.9+density.bgr*.18,.72);
                    float fray=dot(density.xyz,float3(.53,.27,.2))+.48*(curl.y-.46);
                    float edge=r-.59*(fray-.46);
                    float alpha=(1-smoothstep(.24,.93,edge))*(1-smoothstep(.79,1,r))*smoothstep(.16,.69,fray)*flux*shadow;
                    float3 ash=lerp(float3(.23,.197,.17),float3(1.68,1.68,1.62),
                        saturate(.16+density.g+.48*(curl.z-.5)+uv.y*.31));
                    float3 incandescent=float3(3.81,1.29,.28)*exp2(-age*6.7-r2*3);
                    return float4((ash+incandescent)*alpha,alpha);
                }
                if(layer==6)
                {
                    float3 eddy=CloudNoise(uv*.74+v.xy*.27+seed*.13-age*.33,.63);
                    float3 speck=CloudNoise(uv*2.9+eddy.yz*.62+age*.14,1.28);
                    float foam=saturate(.64*v.x+.56*eddy.g+.39*speck.b-.23);
                    float bubble=1-smoothstep(.12,.86,r+.36*(foam-.5));
                    float volume=exp2(-r2*6.1)*(.29+.92*foam);
                    float3 glow=lerp(float3(.068,.87,1.14),float3(1.2,2.23,2.53),foam);
                    return float4(glow*flux*shadow*bubble*(.43+3.4*volume),0);
                }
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
                if (layer==4)
                {
                    // An amber falling orb and a short trail, distinct from an
                    // incoming bolide even when both are active together.
                    float2 trail=float2(uv.x*6.1,uv.y*1.82);
                    float fall=saturate(-uv.y);
                    float streak=exp2(-dot(trail,trail)*1.71)*fading*age;
                    float shell=1-smoothstep(.086,.132,r+.023*(v.y-.5));
                    float3 body=lerp(float3(4.9,1.35,.14),float3(8,6,3.5),bulb);
                    c=body*shell+float3(2.81,.78,.061)*(haze+streak*1.96*fall+star*.28);
                }
                if (layer==1 && age>.001)
                {
                    // The axis follows projected velocity. The turbulent glow
                    // fans out *behind* the nose and leaves the front compact.
                    float tail=saturate(-uv.y);
                    float2 path=float2(uv.x*.38,uv.y*.18+_ESView.x*1.3+seed);
                    float3 noise=CloudNoise(path+v.yz*.043,.42);
                    float3 streak=CloudNoise(path*float2(3.1,2.24)+noise.xy*.17,1.19);
                    float x=abs(uv.x+tail*.14*(noise.y-.5));
                    float w=.081+.11*tail+.066*(noise.x-.4)*tail;
                    float sheath=exp2(-x*x/(w*w))*exp2(-tail*4.2)*(1-smoothstep(-.01,.052,uv.y));
                    float contour=abs(x-w*(1.22-.31*noise.x));
                    float stream=exp2(-contour*contour*949)*exp2(-tail*4.2)*smoothstep(.007,.112,tail);
                    float breakup=smoothstep(.29,.87,.68*noise.y+.51*streak.z);
                    c+=age*fading*(sheath*float3(1.3,.76,.51)*(.76+1.42*breakup)+
                        stream*float3(1.45,.44,.16)*breakup);
                }
                if (layer==3)
                {
                    float2 local=uv*float2(.85,1.09)+float2(0,-.22*age);
                    float3 roll=CloudNoise(local*.62+v.xy*.134+seed*.13,.67);
                    float3 fine=CloudNoise(local*1.17+roll.yz*.28+seed*3.17,.2);
                    float3 lobe=CloudNoise(local*2.82+fine.yz*.29+float2(.19,-.23)*age,.54);
                    float pockets=.46*roll.r+.35*fine.g+.19*lobe.b;
                    float rim=r+.47*(.55-pockets)+.19*(.49-roll.b);
                    float folds=smoothstep(.27,.74,pockets+.41*(lobe.g-.5));
                    float plume=(1-smoothstep(.34,.55,rim+age*.16))*(1-smoothstep(.58,.95,r));
                    float edge=smoothstep(-.58,-.05,uv.y+roll.g*.17);
                    float tongues=smoothstep(.26,.75,pockets+.37*(fine.b-.5));
                    float core=saturate(1.4-age*9-rim*2.31);
                    float3 hot=lerp(float3(1.32,.067,.004),float3(3.7,1.19,.136),tongues);
                    hot*=lerp(float3(1,1,1),float3(1.27,.61,.39),smoothstep(.07,.62,age));
                    hot=lerp(hot,float3(4.3,3.66,2.4),core);
                    float cooling=smoothstep(.031,.38,age);
                    float gaps=lerp(1,smoothstep(.19,.74,folds+.23*core),cooling);
                    c=hot*plume*(.24+1.54*tongues)*edge*gaps;
                    c+=float3(2.2,.31,.022)*smoothstep(.68,.88,lobe.x)*plume*folds;
                    c+=float3(1.81,.53,.13)*exp2(-r2*8)*fading*(1-age)*.48;
                    c+=float3(4.7,4.2,3.7)*exp2(-r2*56-age*14)*fading;
                }
                return float4(c*flux*flux*shadow,0);
            }
            ENDHLSL
        }
    }
}
