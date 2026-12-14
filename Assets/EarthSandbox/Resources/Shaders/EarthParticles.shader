Shader "EarthSandbox/Suspended material"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent-32" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite Off
            ZTest LEqual
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Fragment
            #include "EarthCommon.hlsl"

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 rws : TEXCOORD0;
                float4 uv : TEXCOORD1;
                float4 tint : COLOR;
            };

            Varyings Vert(float3 position : POSITION, float4 col : COLOR, float4 data : TEXCOORD0)
            {
                Varyings v;
                v.rws = TransformObjectToWorld(position);
                v.pos = TransformWorldToHClip(v.rws);
                v.tint = col;
                v.uv = data;
                return v;
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                float3 p = GetAbsolutePositionWS(i.rws);
                float2 st = i.uv.xy;
                float2 uv = i.pos.xy * _ScreenSize.zw;
                float r = dot(st,st);
                uint medium = (uint)(i.uv.z+.5);
                float phase = i.uv.w;
                float z = -TransformWorldToView(i.rws).z;
                float gap = LinearEyeDepth(SampleCameraDepth(uv),_ZBufferParams)-z;
                float3 v = normalize(-i.rws);
                float3 result = i.tint.rgb;
                float alpha = i.tint.a;
                float sky = 1-CloudShade(p);
                float3 plane = normalize(cross(ddy(i.rws),ddx(i.rws)));
                float sun = SunMask(i.rws,float3(0,1,0),i.pos.xy);
                float3 ambient = float3(.28,.37,.42) * (.75+.25*sky);
                float3 flashDir;
                float3 light=float3(.97,.86,.73)*sun+FlashAt(p,flashDir)*float3(.68,.41,.23);
                float scatter = pow(saturate(dot(-v,_Sunward)),3);
                if (medium<=1) // spray droplets and entrained air
                {
                    clip(1-r);
                    float rim = smoothstep(.18,.82,r);
                    float spot = saturate(1-5*length(st+float2(.34,-.39)));
                    float glint = spot*(1.41+3.4*sun);
                    float3 base = medium==0 ? float3(.12,.235,.297) : float3(.024,.128,.152);
                    result *= (ambient+light*(.61+.28*st.y+.18*phase));
                    result = lerp(base,result,.22+rim*.79)+glint;
                    if (medium==0)
                    {
                        float focus=1-smoothstep(.012,.45,r);
                        result=lerp(result,ambient+.53*light,.43*focus);
                        result+=float3(1,.94,.82)*sun*smoothstep(.68,.97,phase)*focus;
                        alpha*=saturate((1-r)*3.6)*(.67+.27*rim+glint);
                    }
                    else alpha *= saturate((1-r)*5.4)*(.46+.54*rim+glint);
                }
                else if (medium==16) // Spilling lip of a moving crest.
                {
                    // Merge short neighbouring strips in world space. The
                    // thinnest ends separate into channels and then spray.
                    float time=_ESView.x;
                    float2 q=p.xz*.48+float2(.37*p.y,.29*p.y)-time*.061;
                    float3 roll=CloudNoise(q,.43);
                    float3 streak=CloudNoise(q*2.06+roll.xy*.12-float2(0,.14*time),.34);
                    float3 holes=CloudNoise(q*5.2+.28*streak.xy+.27*st.y-.12*time,.48);
                    float fleck=dot(float3(roll.z,streak.x,holes.y),float3(.34,.35,.31));
                    float tongue=sin(3.14159*st.x);
                    float sheet=smoothstep(.19,.68,fleck+.25*tongue-.17*st.y);
                    float crest=smoothstep(.27,.64,st.y+.18*(streak.y-.5));
                    float4 surface=WaterAt(p.xz);
                    float seam=p.y-surface.x;
                    float3 front=float3(surface.z,.0,surface.w);
                    float3 n=normalize(float3(0,1,0)+front*(st.y-.29)*2.1+
                        plane*.18+float3(roll.x-.5,streak.x-.5,roll.z-.5)*1.61);
                    float3 top=reflect(-v,n);
                    float grazing=1-abs(dot(v,n));
                    float3 glass=lerp(float3(.018,.126,.134),SkyGradient(top),.22+.41*grazing);
                    float air=smoothstep(.43,.79,fleck+.22*crest+.16*phase+.12*(holes.x-.5));
                    float3 white=i.tint.rgb*(ambient+light*(.48+.32*scatter+.22*n.y));
                    result=lerp(glass,white*(.56+.57*streak.y+.28*holes.z),air);
                    result+=sun*float3(1.82,1.66,1.32)*pow(saturate(dot(top,_Sunward)),139);
                    float fray=.53*(streak.z-.5)+.41*(holes.y-.5);
                    float thin=st.y+.19*fray;
                    // Seen from the back most of the lip lies behind the crest.
                    // Avoid a flat overlap when the camera skims that boundary.
                    float facing=dot(v,front)/max(.02,length(front));
                    alpha*=lerp(.071,.86,smoothstep(-.37,.32,facing+.17*abs(v.y)));
                    alpha*=smoothstep(0,.49,1-abs(st.x*2-1))*smoothstep(.24,.77,sheet);
                    alpha*=smoothstep(.035,.81,tongue+.32*fray)*smoothstep(.06,.42,thin)*
                        (1-smoothstep(.57,.975,thin))*(.15+.76*sheet)*smoothstep(0,.066,gap)*
                        smoothstep(-.041,.105,seam+.068*fray);
                }
                else if (medium==15) // Thin curtain beneath a rising hull.
                {
                    // Holes form first in the stretched middle of the film.
                    // Keep the drainage channels coherent as the hull moves.
                    float h=st.y;
                    float pinch=4*h*(1-h);
                    float2 tc=float2(st.x*.57+.041*p.z,.139*h+.096*phase);
                    float3 streams=CloudNoise(tc,.29);
                    float2 veins=tc*float2(4.21,1.96)+.064*streams.yz;
                    float3 fine=CloudNoise(veins,.28);
                    float3 mist=CloudNoise(veins*float2(2.76,2.86)+.048*fine.xy,.41);
                    float thread=saturate(2.11*(.51*fine.y+.28*streams.z+.21*mist.y-.279));
                    float fill=.35*streams.x+.25*streams.z+.24*fine.x+.16*mist.x;
                    float limit=.262+.32*phase+.136*pinch-.061*thread;
                    float holes=smoothstep(limit-.058,limit+.069,fill);
                    float3 normal=normalize(plane+float3(streams.z-.5,fine.x-.37,streams.x-.5)*1.32);
                    float edge=1-saturate(abs(dot(normal,v)));
                    float3 ray=reflect(-v,normal);
                    float3 skyColour=SkyGradient(ray)*(.26+.53*sun);
                    float3 deep=float3(.022,.112,.134);
                    float foam=smoothstep(.55,1.02,.47*streams.y+.51*fine.z+.18*(1-h)+.08*mist.x);
                    result=lerp(deep,skyColour,.29+.43*edge+.27*thread);
                    result=lerp(result,i.tint.rgb*(ambient+.79*light),saturate(.17*thread+.48*foam));
                    result+=sun*float3(2.1,1.9,1.7)*pow(saturate(dot(ray,_Sunward)),147);
                    alpha*=(.29+.67*thread)*holes*(1-smoothstep(.918,1,h))*
                        smoothstep(.001,.024,gap)*smoothstep(0,.071,st.y);
                }
                else if (medium==9)
                {
                    clip(1-r);
                    float core=smoothstep(.75,.03,r);
                    result=lerp(float3(1.82,.083,.006),float3(7.6,1.98,.12),phase*core);
                    alpha*=saturate(1.31-r*1.3);
                }
                else if (medium==10)
                {
                    float y=st.y*.5+.5;
                    float t=_ESView.x*(.92+.32*phase);
                    float2 a=st*float2(.14,.116)+float2(phase*17,phase*2-t*.41);
                    float3 plume=CloudNoise(a,.22);
                    float2 bend=(plume.xy-.5)*float2(.186,.221);
                    float2 b=st*float2(.382,.179)+bend+float2(phase+t*.061,-t*.51);
                    float3 flame=CloudNoise(b,.03);
                    float3 curl=CloudNoise(b*2.12+plume.yx*.14-float2(phase*5,t*.31),.13);
                    float turbulence=dot(float3(plume.x,flame.x,curl.x),float3(.43,.39,.18));
                    float x=abs(st.x+(plume.y-.5)*(.24+y*1.03)+(flame.y-.5)*.46);
                    float fold=saturate(.96-x*(1.09+y*.73));
                    float bias=abs(flame.x-.44)*.47;
                    float heat=fold*.54+1.24*turbulence+.16*flame.z-.59*y-bias-.069;
                    float sheet=smoothstep(.637,.847,heat);
                    float filament=smoothstep(.73,1.021,heat+curl.x*.071);
                    float core=smoothstep(.94,1.27,heat+.12*curl.z);
                    float root=smoothstep(.017,.25,y+.061*(curl.y-.53));
                    float feather=root*(1-smoothstep(.78,.986,y))*(1-smoothstep(.58,.98,abs(st.x)));
                    float contact=smoothstep(0,.17,gap);
                    alpha*=feather*(sheet*.59+.068*smoothstep(.32,.65,heat))*contact;
                    result=lerp(float3(1.42,.049,.004),float3(3.57,.439,.013),filament);
                    result+=float3(2.75,1.12,.104)*core;
                }
                else if (medium==19)
                {
                    clip(1-r);
                    float3 q=float3(st*.39,phase*1.64+_ESView.x*.41);
                    float3 big=_ESBillows.SampleLevel(sampler_ESFractus,q,.54).rgb;
                    float3 fleck=_ESBillows.SampleLevel(sampler_ESFractus,q*3.1+big*.41,.7).rgb;
                    float crust=.53*big.r+.34*fleck.b+.13*fleck.g;
                    float h=1-r+.89*(crust-.51);
                    float heat=smoothstep(.25,.91,crust+.29*h-.18*phase);
                    result=lerp(float3(.071,.019,.012),float3(2.61,.157,.004),smoothstep(.04,.42,heat));
                    result+=float3(3.8,1.32,.084)*heat*heat;
                    alpha*=smoothstep(.04,.32,h)*saturate((1-r)*6);
                }
                else if (medium==18)
                {
                    // Periodic cylindrical coordinates keep the rotating seam
                    // closed on both wind-sheared layers of the funnel.
                    float a=st.x*6.2831853-phase+st.y*10;
                    float2 around=float2(cos(a),sin(a));
                    float3 q=float3(around*.39,st.y*1.96-_ESView.x*.14);
                    float3 n=_ESBillows.SampleLevel(sampler_ESFractus,q,.6).rgb;
                    float3 fine=_ESBillows.SampleLevel(sampler_ESFractus,3.9*q+.46*n,.9).rgb;
                    float streak=.54*n.r+.19*n.b+.27*fine.g;
                    float density=smoothstep(.21,.63,streak);
                    // Integrate the edge over the chord of the funnel. A
                    // face normal would show each individual polygon.
                    float2 radial=float2(cos(st.x*6.2831853),sin(st.x*6.2831853));
                    float chord=abs(dot(v.xz,radial))+.39*abs(v.y);
                    float fringe=chord+.31*(fine.r-.48)+.53*(n.b-.51);
                    float view=smoothstep(.24,.92,fringe);
                    float wrap=saturate(.48+.45*dot(float3(cos(st.x*6.2831853),.1,sin(st.x*6.2831853)),_Sunward)
                        +.31*(fine.r-.5));
                    result*=float3(.18,.22,.26)+(.24+.84*wrap)*light+ambient*.32;
                    result*=.25+.43*density+.21*fine.r;
                    alpha*=smoothstep(0,.105,st.y)*(1-smoothstep(.81,1,st.y))*saturate(gap*.26)
                        *view*(.34+.84*density);
                }
                else if (medium==17)
                {
                    // Shaded, rolling dust and soot. Sample a deformed hemisphere
                    // so each lobe has a lit shoulder and a turbulent silhouette.
                    clip(1-r);
                    float h=sqrt(saturate(1-r));
                    float3 q=float3(st,h)*.29+float3(phase,.26*phase,-.73*phase);
                    float3 big=_ESBillows.SampleLevel(sampler_ESFractus,q,.5).rgb;
                    float3 fine=_ESBillows.SampleLevel(sampler_ESFractus,q*3.63+big*.24,.8).rgb;
                    float ridges=.58*big.r+.29*fine.b+.13*fine.r;
                    float edge=1-r+.86*(ridges-.58)+.26*(big.b-.55);
                    alpha*=smoothstep(.04,.67,edge)*saturate(gap*.71)*(1-smoothstep(.71,1,r));
                    float3 normal=normalize(v*h+UNITY_MATRIX_V[0].xyz*st.x+UNITY_MATRIX_V[1].xyz*st.y
                        +1.17*(big-.5)+.56*(fine-.5));
                    float wrap=saturate(.43+.51*dot(normal,_Sunward)+.19*st.y+.37*(ridges-.5));
                    result*=ambient*(.49+.4*wrap)+light*(.12+1.4*wrap*wrap+.25*scatter);
                    result*=.61+.79*ridges;
                }
                else if (medium==8 || medium==11)
                {
                    clip(1-r);
                    float2 tex=st*.133+phase*5;
                    float t=_ESView.x;
                    float3 f=CloudNoise(tex+float2(.021,-.031)*t,.45);
                    float3 fine=CloudNoise(tex*2.73+f.yx*.119-t*.048,.48);
                    float micro=CloudNoise(tex*7.7+f.xz*.128+t*.036,.14).x;
                    float opacity=smoothstep(.18,.81,.46*f.x+.29*fine.x+.25*micro+.056*f.z);
                    float a=1-r;
                    float edge=saturate(.59+st.y*.33+f.y*.47+fine.y*.21-.52*opacity);
                    float cloudlight=.68+edge*.55;
                    alpha*=a*a*opacity*saturate(gap*2.8);
                    if (medium==8)
                    {
                        result*=ambient*.56+light*(.21+.52*edge+.45*scatter);
                        result*=cloudlight*(.63+.74*phase);
                        result+=float3(.028,.023,.019)*edge;
                        if (_ESGlowCount>0) result+=FireLight(p,float3(0,-1,0))*.053;
                    }
                    else
                    {
                        result*=ambient+light*(.68+.32*edge+.24*scatter);
                        // Transparent water isn't in the camera depth copy.
                        // Fade a plume into the surface before ZTest cuts it.
                        float2 lake=WaterAt(p.xz).xy;
                        alpha*=lerp(1,smoothstep(-.06,.63,p.y-lake.x),smoothstep(.02,.18,lake.y));
                    }
                }
                else if (medium==13)
                {
                    float tilt=sin(phase*17);
                    float edge=abs(st.x+tilt*.31*st.y)+st.y*.3+.25*st.x*tilt;
                    float cut=.73-.27*tilt-st.y*.42+st.x*.54;
                    float gapToEdge=min(.47-edge,cut);
                    clip(gapToEdge);
                    float shine=pow(abs(sin(phase*23)),17);
                    float rim=1-smoothstep(0,.17,gapToEdge);
                    result*=.18+.28*sun+.54*rim+shine*2.41;
                    alpha*=.46+.47*rim+.32*shine;
                }
                else if (medium==14)
                {
                    clip(1-r);
                    result*=3.8;
                    alpha*=1-r;
                }
                else if (medium==5) // a grain with a lit facet
                {
                    float b = st.x*.37+st.y*.59;
                    float edge = r+.22*sin(4*st.x+phase*13)-.14*cos(6*st.y-phase*23);
                    clip(.78-edge);
                    result *= ambient*.69+light*(.42+.31*step(.07,b));
                    result *= .55+.45*frac(phase*4);
                }
                else if (medium==6 || medium==7)
                {
                    bool cavity = medium==7;
                    float2 tex = st*float2(3.4,.41);
                    float3 f = CloudNoise(tex+float2(phase*.1,-phase*.26),.3);
                    float n = CloudNoise(tex*3.5+f.xy*.071+phase*.14,.42).x;
                    float froth = smoothstep(.09,.59,f.x*.56+n*.31+f.z*.16);
                    float ridge = smoothstep(.74,.98,st.y);
                    float holes = f.x*.54+n*.46 + .31*(1-st.y) - phase*.79;
                    float3 face=plane;
                    if (!cavity)
                    {
                        // In the thin wall, stretched streams separate before the base loses contact.
                        // Sample the azimuth on a circle so the noise joins at 2 pi.
                        float2 ring;
                        sincos(6.2831853*st.x,ring.x,ring.y);
                        face=float3(ring.y,-.21-.63*smoothstep(.53,.89,st.y)+phase*.46,ring.x);
                        float2 at = ring*(.67+.038*st.y)+float2(.024,-.079)*(phase+st.y);
                        float filaments = CloudNoise(at,.31).x;
                        float2 patch = (p.xz+float2(.53,1.83)*p.y)*.53;
                        float3 micro = CloudNoise(patch+f.xy*.14+phase*.17,.25);
                        float spin = CloudNoise(patch*2.46-phase*.19,.28).x;
                        float lace = dot(micro.xz,float2(.46,.24))+.3*spin;
                        float body = .42*holes+.64*lace+.33*filaments;
                        float taper = .49+.187*st.y+.316*phase;
                        alpha *= smoothstep(taper-.21,taper+.059,body);
                        alpha *= (1-smoothstep(.76+.145*n,1,st.y))*smoothstep(.064,.32,st.y);
                        alpha *= smoothstep(-.028,.113,p.y-WaterAt(p.xz).x+.082*(spin-.5));
                        froth *= smoothstep(.25,.89,lace)+.21*ridge;
                        froth *= .68+.37*st.y;
                        face+=float3(micro.z,spin,micro.x)*.87-.435;
                        float fragments=smoothstep(.24,.82,spin*.47+lace*.72);
                        alpha*=.25+.65*fragments;
                        alpha*=smoothstep(.12,.51,st.y+.18*(micro.y-.5));
                        // Folded sections overlap along a grazing line of sight.
                        alpha*=.52+.48*smoothstep(.037,.39,abs(dot(plane,v)));
                    }
                    else alpha *= smoothstep(.01,.18,st.y)*(1-smoothstep(.91,1,st.y));
                    float3 normal = normalize(face+.42*(f-.5)+.52*(n-.5));
                    if (cavity) normal=normalize(normal+.45*(CloudNoise(p.xz*.92+p.y*.41,.22)-.5));
                    float facing = abs(dot(normal,v));
                    float outside = saturate(1-facing);
                    float3 ray = reflect(-v,normal);
                    float3 glass = SkyGradient(ray)*(.38+.57*sun);
                    float3 back = SampleCameraColor(saturate(uv+(normal.xy+f.xy-.5)*.009));
                    float3 surface = lerp(float3(.043,.167,.19),glass,.24+.62*outside);
                    if (cavity)
                    {
                        result = lerp(float3(.009,.059,.067),float3(.36,.68,.73),saturate(.32*n+outside*.86));
                        result *= 1.16-.75*st.y;
                        result += .28*smoothstep(.54,.76,n)*froth;
                        alpha *= .82;
                    }
                    else
                    {
                        float white = saturate(.038+ridge*.26+froth*.56+outside*.19+phase*.12);
                        result = lerp(lerp(back,surface,.78),result*(ambient+light*(.66+.32*f.z)),white);
                        result += float3(1,.87,.58)*pow(saturate(dot(ray,_Sunward)),55)*sun*3;
                        alpha *= .49+.47*white;
                    }
                }
                else
                {
                    clip(1-r);
                    float2 tex = st*.141+phase;
                    float3 f = CloudNoise(tex,.45);
                    float fine = CloudNoise(tex*3.1+f.xy*.04-phase*.7,.4).x;
                    float micro = CloudNoise(tex*8.7+f.xz*.21-phase*.84,.21).x;
                    float shape = dot(float3(f.x,fine,micro),float3(.41,.36,.23));
                    float opacity = smoothstep(.23,.79,shape+.08*f.z);
                    if (medium==2) opacity = smoothstep(.29,.75,shape+.1*f.z);
                    float a = saturate(1-r);
                    alpha *= a*a*opacity*saturate(gap*2.8);
                    float edge = smoothstep(.1,.72,st.y*.31+f.z*.47+fine*.38);
                    if (medium==2)
                    {
                        result *= ambient+light*(.68+.43*edge+.47*scatter);
                        if (_ESView.y>.5)
                        {
                            // The camera depth texture omits transparent water.
                            // Fade bubble clouds against the surface explicitly
                            // before the depth test cuts a large quad in half.
                            float4 water=WaterAt(p.xz);
                            alpha*=smoothstep(-.033,.23,water.x-p.y)*smoothstep(.012,.16,water.y);
                            float mottled=dot(float3(f.y,fine,micro),float3(.38,.37,.25));
                            float specks=CloudNoise(13.3*tex+f.xy*.08-phase,.37).y;
                            result=lerp(result,float3(.23,.53,.56),.51-.34*specks);
                            alpha *= .69+.82*mottled+1.15*smoothstep(.62,.89,specks);
                        }
                        else alpha *= .54+smoothstep(.55,.83,micro)*2.65;
                    }
                    else if (medium==4)
                    {
                        result *= float3(.91,1.14,.89)*(.47+.61*edge);
                    }
                    else
                    {
                        result *= ambient*.68+light*(.55+.69*edge+.31*scatter);
                    }
                }
                if (_ESView.y>.5)
                {
                    result=InWater(result*float3(.69,.92,1),i.rws,0);
                    alpha*=saturate(z*4);
                }
                else result=lerp(result,float3(.43,.56,.71),1-exp(-length(i.rws)*(medium==18 ? .00048 : .0013+.006*_ESSky.y)));
                return float4(result,saturate(alpha)*(_ESLayers.x>.5 ? .12 : 1));
            }
            ENDHLSL
        }
    }
}
