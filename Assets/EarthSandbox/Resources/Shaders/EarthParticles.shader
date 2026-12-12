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
                float3 light = float3(.97,.86,.73)*sun;
                float scatter = pow(saturate(dot(-v,_Sunward)),3);
                if (medium<=1) // spray droplets and entrained air
                {
                    clip(1-r);
                    float rim = smoothstep(.18,.82,r);
                    float spot = saturate(1-5*length(st+float2(.34,-.39)));
                    float glint = spot*(1.41+3.4*sun);
                    float3 base = medium==0 ? float3(.056,.15,.189) : float3(.024,.128,.152);
                    result *= (ambient+light*(.61+.28*st.y+.18*phase));
                    result = lerp(base,result,.22+rim*.79)+glint;
                    alpha *= saturate((1-r)*5.4)*(.46+.54*rim+glint);
                }
                else if (medium==13)
                {
                    float edge=abs(st.x)+st.y*.35+.28*st.x*frac(phase*13);
                    clip(.54-edge);
                    result*=.31+.5*sun+pow(abs(sin(phase*21)),8)*4.6;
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
                    if (!cavity)
                    {
                        float2 patch = (p.xz+float2(.53,1.83)*p.y)*.53;
                        float3 micro = CloudNoise(patch+f.xy*.14+phase*.17,.25);
                        float spin = CloudNoise(patch*2.46-phase*.19,.28).x;
                        float lace = dot(micro.xz,float2(.46,.24))+.3*spin;
                        float body = .54*holes+.74*lace;
                        float taper = .534+.286*st.y+.204*phase;
                        alpha *= smoothstep(taper-.31,taper+.07,body);
                        alpha *= (1-smoothstep(.66+.19*n,.99,st.y))*smoothstep(.013,.22,st.y);
                        froth *= smoothstep(.15,.91,lace);
                    }
                    else alpha *= smoothstep(.01,.18,st.y)*(1-smoothstep(.91,1,st.y));
                    float3 normal = normalize(plane+.42*(f-.5)+.52*(n-.5));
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
                        float white = saturate(.084+ridge*.21+froth*.57+outside*.25+phase*.09);
                        result = lerp(lerp(back,surface,.61),result*(ambient+light*(.66+.32*f.z)),white);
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
                        alpha *= .54+smoothstep(.55,.83,micro)*2.65;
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
                else result=lerp(result,float3(.43,.56,.71),1-exp(-length(i.rws)*(.0013+.006*_ESSky.y)));
                return float4(result,saturate(alpha));
            }
            ENDHLSL
        }
    }
}
