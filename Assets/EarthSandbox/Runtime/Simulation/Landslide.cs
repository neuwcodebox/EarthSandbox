using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    // Each moving lobe occupies real terrain, displacing water and moving
    // the contact surface. Only a small fraction becomes individual bodies.
    public sealed class Landslide
    {
        internal struct Lobe
        {
            public Vector3 Point,Velocity;
            public float Width,Depth,Start,Age,Run,Volume,Speed;
            public bool Loose,Wet;
            public int Serial,Phase;
        }

        const int Capacity=240,Stride=9;
        internal readonly List<Lobe> Flow=new List<Lobe>(Capacity);
        int serial;
        public double Cut { get; private set; }
        public double Placed { get; private set; }
        public double Rocks { get; private set; }
        public int Active => Flow.Count;
        public float Farthest { get; private set; }
        internal struct Puff
        {
            public Vector3 Point,Drift;
            public float Born,Width,Seed;
            public bool Wet;
        }
        internal readonly Puff[] Dust=new Puff[640];
        internal int Used;
        int nextPuff;

        internal float Audible(Vector3 ear)
        {
            float sound=0;
            foreach (var f in Flow)
                if (f.Loose) sound+=Min(1,f.Speed*.093f)*f.Width/(18+(ear-f.Point).sqrMagnitude*.048f);
            return 1-Exp(-sound);
        }

        public static Vector3 Down(Basin b,Vector3 at,float radius)
        {
            float d=Clamp(radius*.43f,2,28);
            Vector3 slope=new Vector3(b.Height(at.x-d,at.z)-b.Height(at.x+d,at.z),0,
                b.Height(at.x,at.z-d)-b.Height(at.x,at.z+d));
            if (slope.sqrMagnitude<.001f) slope=Vector3.ProjectOnPlane(b.Normal(at.x,at.z),Vector3.up);
            return slope.normalized;
        }

        internal void Start(Experiment w,Intervention a)
        {
            Vector3 down=Down(w.Basin,a.Point,a.Radius);
            Vector3 axis=Vector3.ProjectOnPlane(a.Direction,Vector3.up).normalized;
            if (axis==Vector3.zero) axis=down;
            float r=Clamp(a.Radius,4,84);
            float gap=Max(2,r/5.5f);
            float deep=Min(Clamp(a.Strength,.25f,26),.62f*r);
            var random=Unity.Mathematics.Random.CreateFromIndex((uint)(w.Tick+17*serial+997));
            // Release from the toe back towards the head scarp. Neighbouring
            // lobes share a phase to avoid repeatedly baking the same tiles.
            for(int z=-5;z<=5;z++)
            for(int x=-5;x<=5;x++)
            {
                var offset=new Vector3(x+random.NextFloat(-.18f,.18f),0,z+random.NextFloat(-.18f,.18f))*gap;
                float u=offset.magnitude/r;
                Vector3 p=a.Point+offset;
                if (u>=1 || !Basin.Contains(p.x,p.z) || Flow.Count>=Capacity) continue;
                float water=w.Basin.Water.Cells[Basin.Cell(p.x,p.z)].Depth;
                if (water>Max(.6f,deep*.38f)) continue;
                float along=Vector3.Dot(offset,axis)/r;
                float delay=(.51f-.46f*along+random.NextFloat(0,.11f))*Clamp(a.Duration,1,16);
                var aim=(axis+offset*(.25f/r)).normalized;
                Flow.Add(new Lobe { Serial=++serial,Phase=((z+5)/4)*3,Point=p,Width=gap*1.24f,
                    Start=w.Seconds+delay,Depth=deep*.63f*(1-u*u)*random.NextFloat(.82f,1.18f)/(1+water),
                    Velocity=aim*(Sqrt(9.81f*deep)*random.NextFloat(.74f,1.36f)) });
            }
        }

        internal void Stop() => Flow.RemoveAll(p=>!p.Loose);

        // Use the same compact kernel at departure and arrival. At a clipped
        // edge renormalize over the remaining cells instead of losing mass.
        [BurstCompile(CompileSynchronously=true)]
        struct Scatter : IJob
        {
            public Earthworks.SurfaceEdit Surface;
            public Vector3 at;
            public float radius,value;
            public bool volume;
            public NativeReference<EditRegion> Result;

            public void Execute()
            {
                const int r=Basin.Radius,n=Basin.GroundSide;
                int cx=RoundToInt((at.x+r)*2),cz=RoundToInt((at.z+r)*2);
                int steps=CeilToInt(2*radius);
                float inverse=.25f/(radius*radius);
                int x0=Max(1,cx-steps),x1=Min(n-2,cx+steps),z0=Max(1,cz-steps),z1=Min(n-2,cz+steps);
                float weight=0;
                if (volume)
                {
                    for(int z=z0;z<=z1;z++)
                    for(int x=x0;x<=x1;x++)
                    {
                        float f=Max(0,1-((x-cx)*(x-cx)+(z-cz)*(z-cz))*inverse);
                        weight+=f*f;
                    }
                    value*=4/Max(weight,.001f);
                }
                double amount=0;
                int edits=0;
                for(int z=z0;z<=z1;z++)
                for(int x=x0;x<=x1;x++)
                {
                    float f=1-((x-cx)*(x-cx)+(z-cz)*(z-cz))*inverse;
                    if (f<=0) continue;
                    float delta=Surface.Modify(x,z,value*f*f);
                    if (delta==0) continue;
                    amount+=delta*.25;
                    edits++;
                }
                Result.Value=new EditRegion(new Vector2(x0*.5f-r,z0*.5f-r),
                    new Vector2(x1*.5f-r,z1*.5f-r),edits,(float)amount);
            }
        }

        internal void Step(Experiment w)
        {
            if (Flow.Count==0) return;
            using var result=new NativeReference<EditRegion>(Allocator.TempJob);
            float Stamp(Earthworks terrain,Vector3 at,float radius,float value,bool volume)
            {
                new Scatter { Surface=terrain.Surface,at=at,radius=radius,value=value,volume=volume,Result=result }.Run();
                var area=result.Value;
                if (area.Changed!=0) terrain.Include(area);
                return area.Volume;
            }
            const float dt=Stride*SimulationClock.StepSeconds;
            var b=w.Basin;
            for(int i=Flow.Count-1;i>=0;i--)
            {
                var f=Flow[i];
                if (f.Start>w.Seconds || (w.Tick+f.Phase)%Stride!=0) continue;
                var p=f.Point;
                if (!f.Loose)
                {
                    f.Loose=true;
                    f.Volume=-Stamp(w.Terrain,p,f.Width,-f.Depth,false);
                    Cut+=f.Volume;
                    if (f.Volume<.001f) { Flow.RemoveAt(i); continue; }
                    if (f.Serial%8==0 && f.Volume>1)
                    {
                        float size=Min(3.4f,Pow(f.Volume*.16f,1f/3));
                        p.y=b.Height(p.x,p.z)+size*.72f;
                        var rock=w.Dynamics.Spawn(PieceKind.Rock,p,new Vector3(size,size*.81f,size*.97f),
                            Quaternion.Euler(16,f.Serial*27,8),f.Velocity,Vector3.Cross(Vector3.up,f.Velocity)*.24f,
                            4+f.Serial%11);
                        f.Volume-=rock.Volume;
                        Rocks+=rock.Volume;
                        w.Events.Add(Occurrence.Rattle,p,f.Velocity,size,rock.Mass*10,rock.Id,Vector3.up);
                    }
                }
                else
                {
                    // Leave settled material in the previous footprint.
                    float strand=f.Wet ? .23f : .08f*Clamp01(1-f.Speed*.18f);
                    f.Volume=-Stamp(w.Terrain,p,f.Width,-f.Volume*(1-strand),true);
                    Placed-=f.Volume;
                }

                float d=Max(2,f.Width*1.24f);
                var slope=new Vector3(b.Height(p.x-d,p.z)-b.Height(p.x+d,p.z),0,
                    b.Height(p.x,p.z-d)-b.Height(p.x,p.z+d))/(2*d);
                f.Age+=dt;
                float friction=(f.Wet ? .46f : .24f)+Max(0,f.Age-6)*.058f;
                f.Velocity+=Vector3.ClampMagnitude(slope,1.15f)*(9.81f*dt);
                f.Velocity=Vector3.MoveTowards(f.Velocity,Vector3.zero,friction*9.81f*dt)/(1+dt*(f.Wet ? .69f : .055f));
                f.Speed=f.Velocity.magnitude;
                var next=p+f.Velocity*dt;
                bool edge=!Basin.Contains(next.x,next.z);
                if (edge) next=p;
                f.Run+=f.Speed*dt;
                Farthest=Max(Farthest,f.Run);
                f.Point=next;
                var column=b.Sample(next);
                if (!f.Wet && column.Depth>.14f)
                {
                    f.Wet=true;
                    w.Sediment.Stir(next,f.Width,16000*f.Volume);
                    next.y=column.Level;
                    w.Aeration.Deposit(next,f.Width,1);
                    w.Events.Add(Occurrence.Entry,next,f.Velocity-Vector3.up*3,Min(f.Width*.55f,4),2200*f.Volume);
                }
                float finish=Clamp01((5-f.Speed)*.22f);
                bool stop=edge || f.Speed<.47f && f.Age>.64f || f.Volume<.008f*f.Width*f.Width;
                f.Width=Min(32,f.Width*(1+.003f+.018f*finish+(f.Wet ? .032f : 0)));
                if (stop) f.Width*=1.46f;
                f.Volume=Stamp(w.Terrain,f.Point,f.Width,f.Volume,true);
                Placed+=f.Volume;
                f.Point.y=b.Height(next.x,next.z);
                if (f.Speed>1 && (w.Tick/Stride+f.Serial)%3==0)
                {
                    Dust[nextPuff]=new Puff { Point=f.Point,Born=w.Seconds,Width=Min(12,f.Width*1.12f),
                        Drift=w.Weather.WindAt(f.Point)*.48f+f.Velocity*.21f,
                        Wet=f.Wet,Seed=Repeat(f.Serial*.618f,1) };
                    nextPuff=(nextPuff+1)%Dust.Length;
                    Used=Min(Used+1,Dust.Length);
                }
                if (stop) Flow.RemoveAt(i);
                else Flow[i]=f;
            }
        }
    }
}
