using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    [Serializable]
    public struct WeatherState
    {
        public Vector2 Background, TargetWind, Advection;
        public float Overcast, TargetCover, Humidity, TargetRain, Rain, AirK;
        public Vector2 Cloud, Gust, GustCentre, Fall;
        public float ShowerRadius, ShowerGround, ShowerTime, Shower, GustRadius, GustTime;
        public Vector2 Eye,Track;
        public float TwisterTime,Life,Core,Spin;
        public float Rotation => Spin*smoothstep(0,1.6f,Life-TwisterTime)*smoothstep(0,2,TwisterTime);
    }

    /// <summary>Resolved wind, rain and soil film on a four-metre grid. No camera input.</summary>
    public sealed class Weather : IDisposable
    {
        public const int Interval = 4, N = Basin.Span/Interval+1, Stride = 4;
        public NativeArray<float4> Air, WaterWind;
        public WeatherState State;
        public readonly RainCover Roofs=new RainCover();
        public double RainVolume { get; private set; }
        public long Revision { get; private set; }
        readonly Basin basin;
        NativeArray<float4> dust;
        NativeArray<float> precipitation;
        long currentTick;
        const float Period = 4096;
        NativeArray<double> tally;

        public Weather(Basin basin)
        {
            this.basin = basin;
            var options = basin.Shape.Options;
            State.Humidity = options.Climate;
            State.TargetCover = State.Overcast = .12f + .34f*options.Climate;
            State.TargetWind = State.Background = new Vector2(2.73f,1.49f);
            State.AirK = 278 + 8*options.Climate - 10*cos(options.Season*PI*2);
            State.Advection = new Vector2(basin.Shape.Phase.x,basin.Shape.Phase.y);
            Air = new NativeArray<float4>(N*N,Allocator.Persistent);
            WaterWind = new NativeArray<float4>(N*N,Allocator.Persistent);
            dust = new NativeArray<float4>(N*N,Allocator.Persistent);
            precipitation = new NativeArray<float>(N*N,Allocator.Persistent);
            tally = new NativeArray<double>(1,Allocator.Persistent);
            Map(0);
        }

        public void Set(Vector2 wind, float cloud, float rain)
        {
            State.TargetWind = Vector2.ClampMagnitude(wind,36);
            State.TargetCover = saturate(cloud);
            State.TargetRain = saturate(rain);
        }

        public void Shower(Vector3 centre, float radius, float strength, float seconds)
        {
            State.Cloud = new Vector2(centre.x,centre.z);
            State.Fall = State.Background*1.13f;
            State.ShowerRadius = max(3,radius);
            State.ShowerGround = max(0,centre.y);
            State.ShowerTime = seconds;
            State.Shower = max(0,strength);
        }

        public void Wind(Vector3 centre, float radius, Vector2 wind, float seconds)
        {
            State.GustCentre = new Vector2(centre.x,centre.z);
            State.Gust = Vector2.ClampMagnitude(wind,115);
            State.GustRadius = max(3,radius);
            State.GustTime = seconds;
        }

        // Each packet remembers the surface and wind at pickup. A moving
        // vortex can carry spray across a beach and soil out over a lake.
        internal struct Lift
        {
            public Vector3 Origin,Drift;
            public float Born,Radius,Spin,Angle,Speed,Seed;
            public bool Wet;
        }
        internal readonly Lift[] Skirt=new Lift[512];
        internal int LiftCount;
        int cursor;
        void LiftSurface(float t)
        {
            float power=State.Rotation;
            if (power<7) return;
            var random=Unity.Mathematics.Random.CreateFromIndex((uint)(currentTick+385));
            for (int j=0;j<8;j++)
            {
                float angle=(j+random.NextFloat())*.7853982f;
                float radius=State.Core*random.NextFloat(.42f,1.17f);
                var p=new Vector3(State.Eye.x+cos(angle)*radius,0,State.Eye.y+sin(angle)*radius);
                if (!Basin.Contains(p.x,p.z)) continue;
                var column=basin.Sample(p);
                p.y=column.Level;
                float spin=power*random.NextFloat(.56f,.94f)/max(radius,State.Core*.71f);
                Skirt[cursor]=new Lift { Origin=p,Angle=angle,Born=t,Radius=radius,
                    Seed=random.NextFloat(),Spin=spin,Speed=power,Wet=column.Depth>.065f,
                    Drift=new Vector3(State.Track.x,0,State.Track.y) };
                cursor=(cursor+1)%Skirt.Length;
                LiftCount=min(LiftCount+1,Skirt.Length);
            }
        }

        public void Tornado(Intervention a)
        {
            State.Eye=new Vector2(a.Point.x,a.Point.z);
            State.Core=clamp(a.Radius,6,140);
            State.TwisterTime=State.Life=clamp(a.Duration,3,90);
            State.Spin=clamp(a.Strength,10,155);
            State.Track=Vector2.ClampMagnitude(new Vector2(a.Direction.x,a.Direction.z)/State.Life,40);
        }

        public void Step(long tick, float dt)
        {
            currentTick=tick;
            State.Background = Vector2.Lerp(State.Background,State.TargetWind,1-exp(-dt*1.4f));
            State.Advection += State.Background * dt * 1.34f;
            State.Overcast = lerp(State.Overcast,State.TargetCover,1-exp(-dt*.67f));
            State.Rain = lerp(State.Rain,State.TargetRain,1-exp(-dt*1.1f));
            if (State.GustTime > 0) State.GustTime = max(0,State.GustTime-dt);
            if (State.TwisterTime>0)
            {
                State.Eye+=State.Track*min(dt,State.TwisterTime);
                State.TwisterTime=max(0,State.TwisterTime-dt);
            }
            if (State.ShowerTime > 0)
            {
                State.ShowerTime = max(0,State.ShowerTime-dt);
                State.Cloud += State.Background*dt*.28f;
                float influence = 1-smoothstep(.24f,1,Vector2.Distance(State.Cloud,State.GustCentre)/max(1,State.GustRadius));
                var offset = State.Background*1.13f + State.Gust*(influence*.46f*min(1,State.GustTime*2));
                State.Fall = Vector2.Lerp(State.Fall,offset,1-exp(-dt*2.25f));
            }
            if (tick%Stride != 0) return;
            Map(tick*dt);
            if (State.TwisterTime>0) LiftSurface(tick*dt);
            if (State.Rain < .01f && State.ShowerTime<=0) return;
            new Collect
            {
                Air = Air, Rates=precipitation, Columns = basin.Water.Cells, Route=Roofs.Route, Sum = tally, Dt = Stride*dt
            }.Run();
            RainVolume += tally[0];
        }

        static float2 VectorXZ(Vector2 v) => new float2(v.x,v.y);

        void Map(float time)
        {
            new WindMap
            {
                Flow = VectorXZ(State.Background), Rain = State.Rain,
                Gust = State.GustTime > 0 ? VectorXZ(State.Gust)*min(1,State.GustTime*2) : default,
                GustPos = VectorXZ(State.GustCentre), GustScale = max(1,State.GustRadius),
                Eye=VectorXZ(State.Eye),Spin=State.Rotation,Core=max(1,State.Core),
                Cloud = VectorXZ(State.Cloud+State.Fall), Shower = State.ShowerTime > 0 ? State.Shower*min(1,State.ShowerTime) : 0,
                CloudSize = max(1,State.ShowerRadius), Terrain = basin.Ground,
                Grid = Air, Rates=precipitation, Waves = WaterWind, T = time, Dt = Stride*SimulationClock.StepSeconds,
                Humidity = State.Humidity
            }.Schedule(Air.Length,256).Complete();
            AdvanceDust(time==0);
            Revision++;
        }

        // Integrate the response of airborne fines at their source. A signal
        // remembers its starting offset. No particles need a per-frame history.
        void AdvanceDust(bool initial) => new Transport
        {
            Air=Air, Dust=dust, Initial=initial
        }.Run();

        [BurstCompile(CompileSynchronously = true)]
        struct Transport : IJob
        {
            [ReadOnly] public NativeArray<float4> Air;
            public NativeArray<float4> Dust;
            public bool Initial;

            public void Execute()
            {
                const float dt=Stride*SimulationClock.StepSeconds;
                float response=1-exp(-2.58f*dt);
                for (int i=0;i<Air.Length;i++)
                {
                    float4 s=Dust[i];
                    float2 velocity=Initial ? Air[i].xy : lerp(s.xy,Air[i].xy,response);
                    float2 x=s.zw+s.xy*dt;
                    Dust[i]=new float4(velocity,x-round(x/Period)*Period);
                }
            }
        }

        public Vector2 DustVelocity(Vector3 p)
        {
            var s=dust[Index(p.x,p.z)];
            return new Vector2(s.x,s.y);
        }

        internal DustField Airborne => new DustField { Cells=dust,Step=currentTick };
        internal Vector2 TravelAt(Vector3 p) => Airborne.TravelAt(p);
        public Vector3 Drift(in Signal e) => Airborne.Drift(e);

        internal struct DustField
        {
            [ReadOnly] public NativeArray<float4> Cells;
            public long Step;

            internal Vector2 TravelAt(Vector3 p)
            {
                var s=Cells[Index(p.x,p.z)];
                var offset=s.zw+s.xy*((Step%Stride)*SimulationClock.StepSeconds);
                return new Vector2(offset.x,offset.y);
            }

            public Vector3 Drift(in Signal e)
            {
                var travel=TravelAt(e.At)-e.Travel;
                // Even at maximum wind, the lifetime of all displayed particles
                // fits within half a period, so the nearest difference is unique.
                return new Vector3(travel.x-Period*round(travel.x/Period),0,travel.y-Period*round(travel.y/Period));
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct WindMap : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> Terrain;
            public NativeArray<float4> Grid, Waves;
            [WriteOnly] public NativeArray<float> Rates;
            public float T, Dt, Humidity, GustScale, CloudSize, Rain, Shower;
            public float2 Flow, Gust, GustPos, Cloud;
            public float2 Eye;
            public float Spin,Core;

            float Height(float2 p)
            {
                int2 k = clamp((int2)round((p+Basin.Radius)*2),0,Basin.GroundSide-1);
                return Terrain[k.x+k.y*Basin.GroundSide];
            }

            public void Execute(int i)
            {
                float2 p = new float2(i%N,i/N)*Interval-Basin.Radius;
                float2 air = Flow + Gust*(1-smoothstep(.24f,1f,length(p-GustPos)/GustScale));
                if (Spin>0)
                {
                    float2 offset=(p-Eye)/Core;
                    float r2=lengthsq(offset);
                    if (r2<16)
                        air+=(float2(-offset.y,offset.x)-offset*.28f)*(Spin*1.94f/(1+r2)*(1-smoothstep(4,16,r2)));
                }
                float2 windward = -normalizesafe(air);
                float h = Height(p);
                float obstruction = max((Height(p+windward*8)-h)/8,(Height(p+windward*24)-h)/24);
                float exposure = lerp(1.14f,.22f,smoothstep(-.26f,.65f,obstruction));
                float gust = 1+.17f*sin(dot(p,new float2(.11f,.073f))-T*1.54f) +
                    .087f*sin(dot(p,new float2(.31f,.21f))+T*2.47f);
                float2 target = air*(exposure*gust);
                float2 local = T==0 ? target : lerp(Grid[i].xy,target,1-exp(-5.5f*Dt));
                float2 lag = T==0 ? target : lerp(Waves[i].xy,local,1-exp(-.74f*Dt));
                float d = length(p-Cloud)/CloudSize;
                // Wetness, sound and shading saturate. Accumulation doesn't.
                float rate = max(Rain,Shower*(1-smoothstep(.47f,1,d)));
                Rates[i]=rate;
                float rain=saturate(rate);
                float wet = T==0 ? .112f*Humidity : Grid[i].z;
                wet = saturate(wet+Dt*(rain*.286f-(1-rain)*(.007f+(1-Humidity)*.008f+.00047f*length(local))));
                Grid[i] = new float4(local,wet,rain);
                Waves[i] = new float4(lag,exposure,h);
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Collect : IJob
        {
            [ReadOnly] public NativeArray<float4> Air;
            [ReadOnly] public NativeArray<float> Rates;
            public NativeArray<Column> Columns;
            [ReadOnly] public NativeArray<int> Route;
            [WriteOnly] public NativeArray<double> Sum;
            public float Dt;
            public void Execute()
            {
                double total = 0;
                for (int z=0; z<Basin.Side; ++z)
                for (int x=0; x<Basin.Side; ++x)
                {
                    int cell=((x+2)/Interval)+((z+2)/Interval)*N;
                    float4 c = Air[cell];
                    if (c.w<.001f) continue;
                    int i = x + z*Basin.Side;
                    int outlet=Route[i]-1;
                    if (outlet>=0) i=outlet;
                    var v = Columns[i];
                    // Accelerated shower. Soil first absorbs the film, then sheds part of the rainfall.
                    float runoff = outlet>=0 || v.Depth>.001f ? 1 : .48f*smoothstep(.74f,1,c.z);
                    if (runoff<=0) continue;
                    float old = v.Depth;
                    v.Depth += Dt*.00047f*runoff*Rates[cell];
                    total += v.Depth-old;
                    Columns[i] = v;
                }
                Sum[0]=total;
            }
        }

        public static int Index(float x, float z) =>
            clamp((int)round((x+Basin.Radius)/Interval),0,N-1) +
            clamp((int)round((z+Basin.Radius)/Interval),0,N-1)*N;

        public float4 At(Vector3 p) => Air[Index(p.x,p.z)];

        public Vector3 WindAt(Vector3 p) => WindAt(p,Air,WaterWind,State.Background);

        internal static Vector3 WindAt(Vector3 p,NativeArray<float4> air,NativeArray<float4> layer,Vector2 wind)
        {
            int k = Index(p.x,p.z);
            var local = air[k];
            float h = max(0,p.y-layer[k].w);
            float shear = smoothstep(7,114,h);
            float u = lerp(local.x,wind.x*1.41f,shear);
            float v = lerp(local.y,wind.y*1.41f,shear);
            if (p.y<=980) return new Vector3(u,0,v);
            float jet = 22*smoothstep(980,9700,p.y)*exp(-abs(p.y-11300)*.000057f);
            return new Vector3(u+jet,0,v-.41f*jet);
        }

        public float Ambient(Vector3 p) => Ambient(State.AirK,p.y);
        internal static float Ambient(float airK,float height) => max(208,airK-.006f*max(0,height));

        public void Dispose()
        {
            Roofs.Dispose();
            if (Air.IsCreated) Air.Dispose();
            if (WaterWind.IsCreated) WaterWind.Dispose();
            if (precipitation.IsCreated) precipitation.Dispose();
            if (dust.IsCreated) dust.Dispose();
            if (tally.IsCreated) tally.Dispose();
        }
    }
}
