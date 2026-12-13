Shader "EarthSandbox/Window panes"
{
    Properties
    {
        [HideInInspector] _ESBackShift("Previous position", Vector) = (0,0,0,0)
        [HideInInspector] _ESBackTurn("Previous rotation", Vector) = (0,0,0,0)
        _ESAnchored("Supported", Float) = 0
        _ESFinish("Finish",Vector)=(0,0,0,0)
        _ESSize("Scale",Vector)=(1,1,1,288)
        _ESCrack("Impact",Vector)=(0,0,0,0)
        _ESDetail("Treatment",Vector)=(0,0,0,0)
        _ESHotArea("Heated material",Vector)=(0,0,0,0)
        _ESLocal("Offset",Vector)=(0,0,0,0)
    }
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent-55" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            Cull Back
            ZWrite Off
            ZTest LEqual
            Blend SrcAlpha OneMinusSrcAlpha, One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Pane
            #include "EarthCommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _ESAnchored;
                float4 _ESSize, _ESDetail, _ESFinish, _ESLocal, _ESCrack, _ESHotArea;
                float4 _ESBackShift, _ESBackTurn;
            CBUFFER_END
            #include "DisplayMotion.hlsl"

            Texture2D<float> _ESHeight;
            Texture2D _ESLitterMask;

            struct Input
            {
                float3 p:POSITION;
                float3 n:NORMAL;
                float2 edge:TEXCOORD0;
            };

            struct Data
            {
                float4 pos:SV_Position;
                float3 rws:TEXCOORD0;
                float3 n:TEXCOORD1;
                float2 panel:TEXCOORD2;
                float rim:TEXCOORD3;
            };

            Data Vert(Input a)
            {
                Data d;
                d.rws=TransformObjectToWorld(a.p);
                if (_ESAnchored>0) d.rws+=MotionAt(GetAbsolutePositionWS(d.rws).xz).xyz;
                d.n=TransformObjectToWorldNormal(a.n);
                MoveBetweenSamples(d.rws,d.n);
                d.pos=TransformWorldToHClip(d.rws);
                d.panel=a.p.xy*_ESSize.xy+_ESLocal.xy;
                d.rim=saturate(a.edge.x + 1-abs(a.n.z));
                return d;
            }

            // Off-screen scenery from the same shore, underlying stand and
            // light. This is a rough reflection, with no second scene render.
            float3 Scenery(float3 w,float3 r,float distance)
            {
                float2 az=r.xz/max(.01,length(r.xz));
                float horizon=.082*Noise(az*6)+.079*Noise(az*43)-.019;
                float sky=smoothstep(horizon-.033,horizon+.034,r.y);
                float3 above=SkyGradient(r);
                float3 green=float3(.064,.107,.065);
                float3 col=lerp(green,above,sky);
                if (distance>54) return col;
                float through=1;
                float3 image=0;
                float storm=saturate(_ESCloud.z*.7+_ESSky.y*.3);
                [loop] for (int k=0;k<17 && through>.014;k++)
                {
                    float t=1.8+k*(1.27+.082*k);
                    float3 at=w+t*r;
                    if (max(abs(at.x),abs(at.z))>(_ESDomain.x-.2)) break;
                    float land=_ESHeight.SampleLevel(sampler_ESWater,at.xz/(_ESDomain.y+.5)+.5,0);
                    float4 water=WaterAt(at.xz);
                    float surface=max(land,water.x-4*saturate(-water.y));
                    float litter=_ESLitterMask.SampleLevel(sampler_ESWater,at.xz/_ESDomain.y+.5,.46).r;
                    float2 q=at.xz+at.y*float2(.73,1.062);
                    float3 detail=CloudNoise(q*.49,.65);
                    float height=at.y-land;
                    float profile=13.1*litter-height+1.84*(detail.z-.51)+.36*(detail.x-.52);
                    float crowns=smoothstep(-.19,.33,profile)*smoothstep(.16,.36,litter)
                        *smoothstep(1.1,4.8,height)*(.58+.38*detail.x);
                    float light=saturate(.54*detail.z+.63*detail.x+.23*detail.y);
                    float3 shade=green*float3(.85,.95,.71)*(.31+1.48*light*light);
                    float ground=1-smoothstep(-.31,.17,at.y-surface);
                    float3 bed=lerp(float3(.135,.124,.077),float3(.064,.185,.227),smoothstep(.03,.28,water.y));
                    shade=lerp(shade,bed*(.68+.65*detail.x),ground);
                    float amount=saturate(crowns+ground);
                    image+=shade*amount*through;
                    through*=1-amount;
                }
                image=image*(1-.54*storm)+through*col;
                return lerp(image,col,smoothstep(34,54,distance));
            }

            // Measure both lines and antialiasing in metres on the pane. Every
            // fragment carries the same material-space centre through rotation.
            float Crazing(float2 xy,float grain)
            {
                float2 d=xy-_ESCrack.xy;
                float r=max(.0001,length(d));
                float angle=atan2(d.y,d.x)*.15915494+.5;
                float px=clamp(length(fwidth(xy)),.0005,.048);
                float jiggle=Noise(xy*43+grain)-.5;
                float identity=Hash21(_ESCrack.xy*116.1+grain);
                float sector=angle*15+identity;
                float2 seed=float2(fmod(floor(sector),15),identity*587);
                float f=Hash21(seed);
                float theta=frac(sector)-.19-.62*f;
                float along=theta*r*.41888+jiggle*.0043+.011*(Noise(xy*11)-.5);
                float ray=abs(along);
                float fork=r-(.046+f*.22);
                float spur=abs(along+fork*(.17+.21*f)*(f>.43 ? 1 : -1));
                float arc=r*(11.2+3*identity)+.13*jiggle+.66*Noise(6.46*xy)+.97*f;
                float gap=abs(frac(arc)-.5)/12;
                float chipped=1-smoothstep(.003,.042+.019*grain,r+.019*jiggle);
                float lengthScale=_ESCrack.z*(.12+.88*Hash21(seed+83));
                float strength=1-smoothstep(.53*lengthScale,lengthScale+.008,r);
                float star=(1-smoothstep(.00012,.0014+px*.54,ray))*strength;
                star+=.68*(1-smoothstep(.00011,.0011+px*.51,spur))*strength*step(0,fork)
                    *(1-smoothstep(.033,.143,fork));
                float rings=(1-smoothstep(.00016,.0019+px*.51,gap))
                    *(1-smoothstep(.075,.38,length(d)))*smoothstep(.25,.81,f);
                float fade=min(1,.0041/px);
                return saturate(chipped+(star+rings)*fade)*smoothstep(.09,.32,_ESCrack.z)*(.87+.19*f);
            }

            // A pinned drop collects water in pane space until a moving bead
            // wipes its path. Metrics and movement are independent of resolution.
            float4 Drops(float2 site,float pixels,float rain,float film,float grain)
            {
                float fade=1-smoothstep(.0031,.011,pixels);
                float wet=smoothstep(.16,.82,max(film,rain));
                if (fade*wet<.001) return 0;
                float2 xy=site+float2(13.63,19.14)*grain;
                float time=_ESView.x;
                float2 tile=xy*46+float2(.52*sin(27*xy.y+grain),.43*sin(23*xy.x+grain*35));
                float2 id=floor(tile);
                float h=Hash21(id);
                float2 centre=.19+.62*float2(Hash21(id+13.1),Hash21(id+48.81));
                float2 d=(frac(tile)-centre)/46;
                float size=lerp(.00063,.00356,h*h)*(.48+.52*wet);
                float t=frac(time*.201+h+Hash21(id+1.3));
                float growth=smoothstep(0,.59,t)*(1-smoothstep(.94,1,t));
                size*=.49+.56*growth;
                float aa=min(.0031,.53*pixels);
                float bead=(1-smoothstep(size-aa,size+aa,length(d)))*smoothstep(.001,.0024,size+aa*.42);
                bead*=saturate(2.85*(h+wet-.89));
                float2 curve=d/max(.001,size);
                float2 slope=bead*curve;

                // The lane winds a little around earlier beads. Alternate
                // nearly stationary intervals and short runs within each lane.
                float lane=floor(xy.x*18);
                float seed=Hash21(float2(lane,grain));
                float speed=.072+.157*seed;
                float phase=time*(2.5+seed)+seed*34;
                float down=time*speed+.019*sin(phase)+.006*sin(2.1*phase);
                float x=(frac(xy.x*18)-.5)*.055556;
                x-=(seed-.5)*.028+sin(37*xy.y+seed*31)*.00129+sin(101*xy.y)*.00061;
                float spacing=.386+.511*Hash21(float2(lane+41,grain));
                float cell=(xy.y+down)/spacing+seed*7;
                float y=(frac(cell)-.5)*spacing;
                float scale=Hash21(float2(lane,floor(cell)));
                float2 tip=float2(x,y*.61);
                float radius=.00205+.00266*scale;
                float head=1-smoothstep(radius-aa,radius+aa,length(tip));
                float trace=(1-smoothstep(.00013,.0013+aa,abs(x)))*
                    smoothstep(-.002,.007,y)*(1-smoothstep(.02,.172,y));
                float run=smoothstep(.09,.71,rain)*smoothstep(.064,.36,scale);
                float tail=trace*run;
                float drop=run*head;
                slope=slope*(1-tail)+drop*tip/radius+float2(156*x,0)*tail;
                float lens=saturate(bead+drop+.26*tail);
                float glint=lens*pow(saturate(.28+.77*slope.y-.51*slope.x),5);
                return float4(slope,lens,glint)*fade*wet;
            }

            float4 Pane(Data i):SV_Target
            {
                float3 w=GetAbsolutePositionWS(i.rws);
                float3 v=normalize(i.rws);
                float2 u=i.panel;
                float dust=Noise(u*43)*.27+Noise(u*2)*.73;
                float4 air=AirAt(w.xz);
                float film=max(_ESFinish.z,.64*air.z);
                float4 lens=Drops(u,max(.0001,length(fwidth(u))),air.w,film,_ESFinish.y);
                float3 bend=TransformObjectToWorldDir(float3(lens.xy,0),false);
                float3 n=normalize(i.n+float3(.62,.85,.31)*(.01*dust)+bend*.64);
                float3 r=reflect(v,n);
                float grazing=pow(1-saturate(dot(-v,n)),4);
                float3 shade=Scenery(w,r,length(i.rws));
                float3 reflection=shade*float3(.75,.85,.87)*(.51+.49*grazing+.09*dust);
                reflection+=FireLight(w,n)*.046;
                float sun=pow(saturate(dot(r,_Sunward)),860);
                reflection+=float3(6,4.7,3.1)*sun*SunMask(i.rws,n,i.pos.xy);
                reflection+=float3(.38,.46,.52)*lens.w*(.43+.45*air.w);
                reflection+=lens.z*(.034+.21*saturate(r.y));
                float crack=Crazing(u,_ESFinish.y);
                float edge=saturate(i.rim);
                float sparkle=.24+.48*Noise(u*211)+.41*pow(1-saturate(-dot(n,v)),3);
                reflection=lerp(reflection,float3(.48,.73,.84)*sparkle,edge*.74);
                reflection+=float3(.61,.81,.91)*crack*(.33+1.12*sparkle);
                float opacity=saturate(.34+.53*grazing+.092*dust+lens.z*.59+crack*.52+edge*.33);
                if (_ESSize.w>660)
                {
                    float2 delta=u-_ESHotArea.xy;
                    float spread=exp2(-dot(delta,delta)/max(.03,_ESHotArea.w));
                    float heat=321+(_ESSize.w-321)*(.12+.88*spread)+(dust-.48)*73;
                    opacity=lerp(opacity,1,smoothstep(740,1270,heat));
                    reflection+=ThermalGlow(heat)*(.83+.57*edge+.54*crack);
                }
                if (_ESView.y>.5) reflection=InWater(reflection,i.rws,0);
                return float4(reflection,opacity);
            }
            ENDHLSL
        }
    }
}
