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

            struct Varyings
            {
                float4 pos : SV_POSITION;
                float3 rws : TEXCOORD0;
                float outer : TEXCOORD1;
                float3 waveN : TEXCOORD2;
            };

            float Neighbour(float2 p,float level)
            {
                float4 sample = WaterAt(p);
                return sample.y < 0 ? level : clamp(sample.x,level-1.45,level+1.45);
            }

            Varyings Vert(float3 position : POSITION)
            {
                Varyings o;
                float3 p = GetAbsolutePositionWS(TransformObjectToWorld(position));
                o.outer = position.y < -.5 ? 1 : 0;
                p.y = o.outer ? 0 : WaterAt(p.xz).x;
                float l = Neighbour(p.xz-float2(1,0),p.y);
                float r = Neighbour(p.xz+float2(1,0),p.y);
                float b = Neighbour(p.xz-float2(0,1),p.y);
                float f = Neighbour(p.xz+float2(0,1),p.y);
                o.waveN = o.outer ? float3(0,1,0) : normalize(float3(l-r,2,b-f));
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
                [loop] for (int k = 0; k < 19; ++k)
                {
                    float3 q = origin + ray * travel;
                    float2 uv = ComputeNormalizedDeviceCoordinates(q,UNITY_MATRIX_VP);
                    if (any(uv < .001) || any(uv > .999)) break;
                    float scene = SceneDistance(uv);
                    float gap = z - viewDir.z * travel - scene;
                    if (gap > 0 && gap < .48 + travel * .29)
                    {
                        float2 m = saturate(16 * min(uv,1 - uv));
                        colour = lerp(sky, SampleCameraColor(uv), m.x*m.y*.91);
                        break;
                    }
                    travel = travel * 1.36 + .12;
                }
                return colour;
            }

            float2 Slopes(float2 p, float t, float2 flow, float2 wind)
            {
                float2 d = normalize(wind + flow*.35 + .0001);
                float2 a = float2(dot(p,d),dot(p,float2(-d.y,d.x)));
                a -= t * float2(.38,.07);
                float r = Noise(a * 1.26) - .5;
                float w1 = sin(a.x * 8.1 + a.y * 3.09 + 4*r + t);
                float w2 = cos(a.x * 13.3 - a.y * 6.3 + 4*r + t*1.95);
                float w3 = sin(a.x * 26.4 + a.y * 9.6 + 9*r + t*5.5);
                float2 s = float2(w1*.59 + w2*.37 + w3*.33, w1*.29 - w2*.42 + w3*.19);
                float2 capillary = float2(Noise(a * 16), Noise(a * 22 - 33)) - .5;
                return d * s.x + float2(-d.y,d.x) * s.y + capillary * .85;
            }

            float4 Water(Varyings i) : SV_Target
            {
                float3 p = GetAbsolutePositionWS(i.rws);
                float edge = max(abs(p.x),abs(p.z)) - 192;
                if (i.outer) clip(edge);
                float4 column = i.outer ? float4(0,16,0,0) : WaterAt(p.xz);
                clip(column.y + .001);
                float t = _ESView.x;
                float2 uv = i.pos.xy * _ScreenSize.zw;
                float3 v = normalize(-i.rws);
                float range = length(i.rws);
                float z = -TransformWorldToView(i.rws).z;
                float path = max(0,SceneDistance(uv)-z);
                float3 waveN = normalize(i.waveN);
                float2 wind = (i.outer ? _ESSky.zw : WindOnWater(p.xz))*.08;
                float rain = AirAt(p.xz).w;
                float2 ripple = Slopes(p.xz, t, column.zw, wind);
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
                float rough = (.024 + .104 * min(1.8,length(wind)) + min(.11,length(column.zw)*.04)) / (1 + .014 * range);
                float3 n = normalize(waveN + rough * float3(ripple.x,0,ripple.y));
                float shadow = SunMask(i.rws, float3(0,1,0), i.pos.xy);
                float2 refractUV = clamp(uv + float2(n.x, n.z) * .055 * saturate(path*.5),.001,.999);
                if (SceneDistance(refractUV) < z) refractUV = uv;
                float3 through = SampleCameraColor(refractUV);

                float cosine = saturate(dot(v,n));
                if (_ESView.y > .5)
                {
                    float window = smoothstep(.605,.69,dot(-n,v));
                    return float4(lerp(float3(.018,.105,.117) * (.92 + ripple.y*.17),
                         through * float3(.53,.86,.92) + float3(.018,.06,.073), window * exp(-range*.045)),1);
                }

                float3 r = reflect(-v, n);
                float3 sky = SkyGradient(r);
                float3 reflected = Reflection(i.rws + float3(0,.055,0), r, sky);
                float fresnel = .029 + .89 * pow(1 - cosine, 5);
                float pool = smoothstep(.021,.135, column.y);
                fresnel *= lerp(.34,1,pool) * smoothstep(.31,.75,n.y);
                float3 deep = lerp(float3(.011,.109,.119),float3(.004,.061,.085),saturate(column.y / 13));
                deep *= lerp(.53,1.27,shadow);
                float3 transmittance = exp(-float3(.72,.37,.31)*path);
                float3 result = lerp(deep,through,transmittance);
                result = lerp(result,reflected,fresnel);
                float power = lerp(1010,265,smoothstep(22,150,range));
                float shine = pow(saturate(dot(r,_Sunward)),power);
                result += shadow * float3(6.8,6.2,4.9) * shine*(power/1010);
                float foam = pool * saturate(length(column.zw)*.65-1.15) * smoothstep(.49,.84,Noise(p.xz*4 - column.zw*t));
                result = lerp(result, float3(.66,.74,.74)*(.4+.6*shadow),foam);
                result = lerp(result, lerp(float3(.68,.793,.902),float3(.33,.42,.51),_ESSky.y), 1 - exp(-range*(.0015+.0065*_ESSky.y)));
                return float4(result,1);
            }
            ENDHLSL
        }
    }
}
