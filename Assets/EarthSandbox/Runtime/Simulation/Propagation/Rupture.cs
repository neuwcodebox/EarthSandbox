using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    // A finite patch of slip with opposite lips. Integrate the change of
    // displacement, never a sampled velocity or an entire oscillation.
    internal struct Rupture
    {
        public Vector2 Centre,Across;
        public float Radius,Throw,Duration,Elapsed;

        public Rupture(Intervention a)
        {
            Centre=new Vector2(a.Point.x,a.Point.z);
            Across=new Vector2(a.Direction.x,a.Direction.z).normalized;
            if (Across==Vector2.zero) Across=Vector2.right;
            Radius=a.Radius;
            Throw=a.Strength;
            Elapsed=0;
            Duration=Max(.16f,a.Duration);
        }

        public float Profile(float x,float z)
        {
            float dx=(x-Centre.x)/Radius,dz=(z-Centre.y)/Radius;
            float a=(dx*Across.x+dz*Across.y)*1.35f;
            float b=dz*Across.x-dx*Across.y;
            float u=1-a*a-b*b;
            if (u<=0) return 0;
            return u*u*(a/Sqrt(.016f+a*a)*1.19f+.085f);
        }

        // A large fault touches hundreds of thousands of points per tick.
        // One writer preserves shared patch masks and the exact volume sum.
        [BurstCompile(CompileSynchronously=true)]
        struct ShiftBed : IJob
        {
            public Rupture Fault;
            public Earthworks.SurfaceEdit Surface;
            public NativeArray<float> Original;
            public NativeReference<double2> Volume;
            public int Left,Right,Near,Far;
            public float Delta;

            public void Execute()
            {
                double volume=0;
                int count=0;
                for (int j=Near;j<=Far;j++)
                for (int i=Left;i<=Right;i++)
                {
                    float shift=Delta*Fault.Profile(i*.5f-Basin.Radius,j*.5f-Basin.Radius);
                    if (shift==0) continue;
                    float changed=Surface.Modify(i,j,shift);
                    if (changed==0) continue;
                    // Keep the buried datum under the same cover.
                    Original[i+j*Basin.GroundSide]+=changed;
                    volume+=changed*.25;
                    count++;
                }
                Volume.Value=new double2(volume,count);
            }
        }

        public bool Step(Experiment w,float dt)
        {
            float before=SmoothStep(0,1,Elapsed/Duration);
            Elapsed=Min(Elapsed+dt,Duration);
            float delta=(SmoothStep(0,1,Elapsed/Duration)-before)*Throw;
            if (delta==0) return Elapsed>=Duration;
            var low=Centre-Vector2.one*Radius;
            var high=Centre+Vector2.one*Radius;
            int x0=Max(1,FloorToInt((low.x+Basin.Radius)*2)),x1=Min(Basin.GroundSide-2,CeilToInt((high.x+Basin.Radius)*2));
            int z0=Max(1,FloorToInt((low.y+Basin.Radius)*2)),z1=Min(Basin.GroundSide-2,CeilToInt((high.y+Basin.Radius)*2));
            using var result=new NativeReference<double2>(Allocator.TempJob);
            new ShiftBed {
                Fault=this,Surface=w.Terrain.Surface,Original=w.Basin.Original,
                Volume=result,Left=x0,Right=x1,Near=z0,Far=z1,Delta=delta
            }.Run();
            double volume=result.Value.x;
            int count=(int)result.Value.y;
            if (count>0)
            {
                var patch=new EditRegion(low,high,count,(float)volume);
                w.Terrain.Include(patch);
                w.Terrain.ReferenceMoved();
                // Move embedded foundations with their local ground. Unfastened
                // rocks and supported spans are instead resolved by contacts.
                foreach (var p in w.Pieces.All)
                {
                    if (!p.Attached || p.Support==Fixing.Supported || !patch.Near(p.Origin,1.5f)) continue;
                    var basePoint=p.Origin-p.Basis*Vector3.up*(.5f*p.Size.y);
                    float shift=delta*Profile(basePoint.x,basePoint.z);
                    if (p.Support==Fixing.Resting)
                    {
                        if (shift<=0 || w.Basin.Height(basePoint.x,basePoint.z)<basePoint.y+.018f) continue;
                        var velocity=new Vector3(Across.x*.13f,1,Across.y*.13f)*Min(shift/dt,3.5f);
                        w.Dynamics.Release(p,velocity);
                    }
                    else if (shift!=0) p.Node.position+=Vector3.up*shift;
                }
            }
            return Elapsed>=Duration;
        }
    }
}
