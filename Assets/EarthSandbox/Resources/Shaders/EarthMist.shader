Shader "EarthSandbox/Condensing air"
{
    Properties
    {
        _ESMistOrigin("Centre and radius",Vector)=(0,0,0,0)
        _ESMistPhase("Density, progress, humidity, age",Vector)=(0,0,0,0)
    }

    SubShader
    {
        Tags { "RenderPipeline"="HDRenderPipeline" "Queue"="Transparent-27" "RenderType"="Transparent" }
        Pass
        {
            Name "ForwardOnly"
            Tags { "LightMode"="ForwardOnly" }
            ZWrite Off
            ZTest Always
            Cull Front
            Blend One OneMinusSrcAlpha

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex Vert
            #pragma fragment Fragment
            #include "EarthCommon.hlsl"

            SamplerState sampler_ESBillows;
            CBUFFER_START(UnityPerMaterial)
            float4 _ESMistOrigin, _ESMistPhase;
            CBUFFER_END

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 relative : TEXCOORD0;
            };

            Varyings Vert(float3 pos : POSITION)
            {
                Varyings o;
                o.relative=TransformObjectToWorld(pos);
                o.pos=TransformWorldToHClip(o.relative);
                return o;
            }

            // Optical depth of one intersection, in units of the local
            // thickness. The two halves can be clipped independently.
            void Mist(float a,float b,float3 ray,float3 origin,float radius,float width,inout float4 sum)
            {
                if (b<=a || sum.w>.985) return;
                float stepLength=(b-a)*.333333;
                float progress=_ESMistPhase.y;
                float3 start=_ESMistOrigin.xyz*.027+float3(.13,.052,-.047)*_ESMistPhase.w;
                float3 pos=ray*(a+stepLength*.5)-origin;
                float3 d=ray*stepLength;
                float3 sun=float3(1,.964,.886)*(1-.37*_ESCloud.z);
                float halo=pow(saturate(dot(_Sunward,ray)),9);
                [unroll] for (int j=0;j<3;j++)
                {
                    float3 local=pos/radius;
                    pos+=d;
                    float3 coord=local*(1.43+.51*progress)+start;
                    float4 cloud=_ESBillows.SampleLevel(sampler_ESBillows,coord,.28);
                    float4 eddy=_ESBillows.SampleLevel(sampler_ESBillows,coord*3.83+cloud.gba*.15,.51);
                    float crest=(1-length(local))*(radius/width);
                    float phase=crest+.51*(cloud.x-.5)+.18*(eddy.z-.5);
                    float swell=smoothstep(.026,.24,phase)*(1-smoothstep(.55,1,phase));
                    float vapor=.53*cloud.r+.23*cloud.g+.24*eddy.x+.12*(eddy.y-.5);
                    float tear=.08+.53*progress*progress-.12*_ESMistPhase.z;
                    float breakup=smoothstep(.34,.84,progress);
                    // Uneven saturation leaves transient gaps at different heights.
                    float layer=sin(local.y*13+.89*cloud.b+start.y)*.092;
                    float amount=swell*smoothstep(tear,tear+.34,vapor+layer+.22*(cloud.b-.46)*breakup);
                    float alpha=1-exp2(-amount*stepLength/width*_ESMistPhase.x*(3.82-2.85*breakup));
                    float lighting=saturate(.41+dot(local,_Sunward)*.61+.57*(cloud.b-.46)+.31*(eddy.z-.5));
                    float3 colour=float3(.32,.42,.54)+sun*(.32+lighting*1.32+halo*.85);
                    colour*=.93+.21*(eddy.x-.47)-.18*amount;
                    float weight=(1-sum.w)*alpha;
                    sum+=float4(colour,1)*weight;
                }
            }

            float4 Fragment(Varyings i) : SV_Target
            {
                float radius=_ESMistOrigin.w;
                if (_ESMistPhase.x<.001 || radius<=.01) return 0;
                float3 centre=_ESMistOrigin.xyz-_WorldSpaceCameraPos;
                float3 ray=normalize(i.relative);
                float mid=dot(centre,ray);
                float3 perpendicular=centre-mid*ray;
                float square=dot(perpendicular,perpendicular);
                if (square>=radius*radius) discard;
                float farSide=sqrt(max(0,radius*radius-square));
                float width=radius*(.186+.26*_ESMistPhase.z+.08*(1-_ESMistPhase.y));
                float inner=radius-width;
                float nearSide=sqrt(max(0,inner*inner-square));
                float2 uv=i.pos.xy*_ScreenSize.zw;
                float depth=LinearEyeDepth(SampleCameraDepth(uv),_ZBufferParams);
                float limit=depth*length(i.relative)/max(.0001,-TransformWorldToView(i.relative).z);
                float4 result=0;
                Mist(max(0,mid-farSide),min(limit,mid-nearSide),ray,centre,radius,width,result);
                Mist(max(0,mid+nearSide),min(limit,mid+farSide),ray,centre,radius,width,result);
                return result*(_ESLayers.x>.5 ? .093 : 1);
            }
            ENDHLSL
        }
    }
}
