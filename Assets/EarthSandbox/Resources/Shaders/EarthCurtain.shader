Shader "EarthSandbox/Rain shaft"
{
    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent-12" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite Off
            ZTest Always
            Cull Front
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Curtain
            #include "EarthCommon.hlsl"

            SamplerState sampler_ES_Trilinear_Repeat;

            struct Varyings
            {
                float4 pos : SV_Position;
                float3 rws : TEXCOORD0;
            };

            Varyings Vert(float3 p : POSITION)
            {
                Varyings o;
                o.rws=TransformObjectToWorld(p);
                o.pos=TransformWorldToHClip(o.rws);
                return o;
            }

            // The local shower is small compared with the high cloud layer.
            // Integrate only the part of the ray in its wind-sheared column.
            float4 Curtain(Varyings i) : SV_Target
            {
                float3 eye=_WorldSpaceCameraPos;
                float3 ray=normalize(i.rws);
                float distanceToScene=LinearEyeDepth(SampleCameraDepth(i.pos.xy*_ScreenSize.zw),_ZBufferParams);
                float depth=distanceToScene*length(i.rws)/max(.001,-TransformWorldToView(i.rws).z);
                float r=max(3,_ESShower.z);
                float height=_ESFall.w;
                float broad=r*1.97+length(_ESFall.xy)+4;
                float3 halfBox=float3(broad,height*.5+105,broad);
                float3 origin=eye-float3(_ESShower.x,height*.5+86,_ESShower.y);
                float3 inv=rcp(lerp(-1,1,step(0,ray))*max(1e-6,abs(ray)));
                float3 a=(-halfBox-origin)*inv;
                float3 b=(halfBox-origin)*inv;
                float3 lo=min(a,b),hi=max(a,b);
                float start=max(0,max(max(lo.x,lo.z),lo.y));
                float stop=min(depth,min(min(hi.x,hi.z),hi.y));
                if (start>=stop || start>3640 || _ESView.y>.5) return 0;
                float jitter=frac(52.982*frac(dot(i.pos.xy,float2(.06711056,.00583715))));
                float steps=min(44,ceil(6+(stop-start)*.134));
                float ds=(stop-start)/steps;
                float3 p=eye+ray*(start+(.36+.28*jitter)*ds);
                float3 advance=ray*ds;
                float trans=1;
                float3 light=0;
                float3 mist=float3(.337,.419,.538)+.089*pow(saturate(dot(ray,_Sunward)),9);
                float2 drift=_ESCloud.xy*.39;
                float thickness=min(134,22+.868*r);
                float lod=clamp(log2(.122*ds),.03,1.45);
                float fallDepth=rcp(max(1,height-_ESFall.z));
                [loop] for (int k=0;k<44;k++)
                {
                    if (k>=steps || trans<.023) break;
                    float h=(p.y-height)/thickness;
                    float2 q=p.xz-_ESShower.xy-_ESFall.xy*saturate((height-p.y)*fallDepth);
                    float radius=length(q)/r;
                    float2 edgeUV=(p.xz-drift+p.y*float2(.34,-.094))*.00149;
                    float front=CloudNoise(edgeUV,lod+1).x-.5;
                    float3 lit=mist;
                    float density=0;
                    if (radius<1.77 && h>-.53)
                    {
                        float3 coord=(p-float3(drift.x,0,drift.y))*(.49/(44+r));
                        float3x3 tilt=float3x3(.8,.6,0, -.48,.64,.6, .36,-.48,.8);
                        coord=mul(tilt,coord)+front*float3(.13,.024,.098);
                        float4 lobe=_ESBillows.SampleLevel(sampler_ES_Trilinear_Repeat,coord,lod);
                        float4 rim=_ESBillows.SampleLevel(sampler_ES_Trilinear_Repeat,coord*3.4+_ESView.x*.002,lod);
                        float edge=dot(lobe.rgb-.5,float3(1.28,.31,.19))+.273*(rim.g-.5)+.496*front;
                        float2 margins=q/r+.53*(lobe.ga-.5);
                        float body=length(margins*float2(.86,1.14));
                        float mass=.57-.49*body*body-.53*(h-.15)*(h-.15)+edge;
                        mass-=.51*smoothstep(1.37,1.77,radius);
                        mass-=2.1*(1-smoothstep(-.39,.018,h+edge*.21));
                        mass-=1.7*smoothstep(.44,1.03,h-.29*front+.067*body);
                        density=smoothstep(-.096,.49,mass)*min(.142,6/thickness);
                        float occlude=_ESBillows.SampleLevel(sampler_ESFractus,coord+.075*mul(tilt,_Sunward),lod).r;
                        float sun=saturate(.25+.71*h+.39*dot(margins,_Sunward.xz)-.35*mass+
                            .28*(rim.y-.5)+.23*front-.71*(occlude-.5));
                        sun=lerp(sun,sun*sun,.39);
                        lit=lerp(float3(.102,.137,.191),float3(1.59,1.548,1.55),sun);
                    }
                    if (h<.1 && radius<1.26)
                    {
                        // Stretched streaks converge on the same footprint as
                        // the water budget. Smaller eddies descend through it.
                        float3 uv=float3(q.x+.19*q.y,p.y+_ESView.x*9,q.y)*float3(.0082,.00064,.0051);
                        uv.xz-=drift*.0013;
                        float4 n=_ESBillows.SampleLevel(sampler_ES_Trilinear_Repeat,uv,lod);
                        float band=.27+1.35*smoothstep(.34,.71,n.x+.1*(n.y-.5)+.56*front);
                        float curtain=(1-smoothstep(.19,1.066,radius+.48*(n.x-.5)))*band;
                        float rain=curtain*(.008+.008*smoothstep(-2.18,-.1,h));
                        rain*=1-smoothstep(-.23,.1,h);
                        lit=lerp(lit,mist*(.65+.33*n.z+.37*front+.14*n.y-.24*smoothstep(-1.14,.09,h)),rain/max(.0001,rain+density));
                        density+=rain;
                    }
                    float opacity=1-exp(-density*ds*_ESShower.w);
                    light+=lit*(trans*opacity);
                    trans*=1-opacity;
                    p+=advance;
                }
                float fade=1-smoothstep(1500,3620,start);
                float3 colour=light/max(.00001,1-trans);
                colour=lerp(colour,mist,1-exp(-start*.00097));
                return float4(colour,(1-trans)*fade);
            }
            ENDHLSL
        }
    }
}
