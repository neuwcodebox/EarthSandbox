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
        float burial,previous,cover;
        const float Front=165; // bilateral rupture, slower than the shear field
        float End => (burial+Radius)/Front+Duration;

        public Rupture(Intervention a)
        {
            Centre=new Vector2(a.Point.x,a.Point.z);
            Across=new Vector2(a.Direction.x,a.Direction.z).normalized;
            if (Across==Vector2.zero) Across=Vector2.right;
            Radius=a.Radius;
            Throw=a.NormalFault ? -a.Strength : a.Strength;
            burial=a.Burial;
            cover=Radius/(Radius+burial);
            previous=Elapsed=0;
            Duration=Max(.16f,a.Duration);
        }

        // Each section has its own onset. Integrate cumulative displacement
        // so batching terrain updates never drops the last bit of slip.
        float Shift(float x,float z)
        {
            float dx=x-Centre.x,dz=z-Centre.y;
            float along=Abs(dz*Across.x-dx*Across.y);
            float start=(burial+along)/Front;
            if (Elapsed<=start || previous>=start+Duration) return 0;
            float a=(dx*Across.x+dz*Across.y)*(1.15f+.35f*cover)/Radius;
            float b=along/Radius;
            float u=1-a*a-b*b;
            if (u<=0) return 0;
            float spread=.11f+.68f*(1-cover);
            float shape=u*u*(a/Sqrt(spread*spread+a*a)*1.14f+.13f);
            return Throw*cover*shape*(SmoothStep(0,1,(Elapsed-start)/Duration)-
                SmoothStep(0,1,(previous-start)/Duration));
        }

        // Stagger a small set of sources along strike. A short compression
        // onset precedes a finite, alternating transverse wave train.
        void Radiate(Waves waves,float from)
        {
            int pairs=Min(6,FloorToInt(Radius/13));
            float spacing=Radius/(pairs+1);
            float width=Max(12,spacing*1.4f+burial*.18f);
            float rate=Throw*Sqrt(Radius/(14*Max(.31f,Duration)))*cover;
            // Disturb writes velocity over an area. Hold the per-site energy
            // in check as that area grows, including the grid's minimum width.
            float amplitude=Clamp(rate,-4.6f,4.6f)*Min(1,spacing/12+.35f);
            amplitude*=Min(1,15/width);
            for (int i=-pairs;i<=pairs;i++)
            {
                float along=i*spacing;
                float start=Abs(along)/Front;
                float onset=start+burial/580;
                float t=Elapsed-start-burial/330;
                float gain=amplitude*(1-along*along/(Radius*Radius));
                float p=from<=onset && onset<Elapsed ? gain*.74f : 0;
                float s=0;
                if (t>0 && t<Duration)
                {
                    float cycle=t*(4.2f+2*cover)*2*PI;
                    float envelope=Min(1,t*30)*Min(1,(Duration-t)*10)/(1+2*t/Duration);
                    s=gain*envelope*(Sin(cycle)*.84f+Sin(.48f*cycle+i*.75f)*.41f);
                }
                if (p!=0 || s!=0)
                    waves.Radiate(new Vector3(Centre.x-along*Across.y,0,Centre.y+along*Across.x),width,p,s);
            }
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

            public void Execute()
            {
                double volume=0;
                int count=0;
                for (int j=Near;j<=Far;j++)
                for (int i=Left;i<=Right;i++)
                {
                    float shift=Fault.Shift(i*.5f-Basin.Radius,j*.5f-Basin.Radius);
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
            float from=Elapsed;
            Elapsed=Min(Elapsed+dt,End);
            Radiate(w.Waves,from);
            if (Elapsed<=burial/Front) return false;
            if (Radius>80 && Elapsed<End && Elapsed-previous<dt*2.5f &&
                Abs(Throw)*cover*(Elapsed-previous)/Duration<.62f) return false;
            dt=Elapsed-previous;
            var low=Centre-Vector2.one*Radius;
            var high=Centre+Vector2.one*Radius;
            int x0=Max(1,FloorToInt((low.x+Basin.Radius)*2)),x1=Min(Basin.GroundSide-2,CeilToInt((high.x+Basin.Radius)*2));
            int z0=Max(1,FloorToInt((low.y+Basin.Radius)*2)),z1=Min(Basin.GroundSide-2,CeilToInt((high.y+Basin.Radius)*2));
            using var result=new NativeReference<double2>(Allocator.TempJob);
            new ShiftBed {
                Fault=this,Surface=w.Terrain.Surface,Original=w.Basin.Original,
                Volume=result,Left=x0,Right=x1,Near=z0,Far=z1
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
                    float shift=Shift(basePoint.x,basePoint.z);
                    if (p.Support==Fixing.Resting)
                    {
                        if (shift<=0 || w.Basin.Height(basePoint.x,basePoint.z)<basePoint.y+.018f) continue;
                        var velocity=new Vector3(Across.x*.13f,1,Across.y*.13f)*Min(shift/dt,3.5f);
                        w.Dynamics.Release(p,velocity);
                    }
                    else if (shift!=0) p.Node.position+=Vector3.up*shift;
                }
            }
            previous=Elapsed;
            return Elapsed>=End;
        }
    }
}
