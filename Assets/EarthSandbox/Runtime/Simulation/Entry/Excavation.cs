using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static UnityEngine.Mathf;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    /// <summary>Resolved part of a fast contact. The front opens a cavity in successive
    /// strata. Large clasts use rigid bodies, the remaining volume returns as mobile fill.</summary>
    internal sealed class Excavation : System.IDisposable
    {
        struct Sample
        {
            public int X,Z;
            public float Amount,Start,Duration,Heat;
        }
        struct Load
        {
            public Piece Piece;
            public Vector3 Drive,Spin;
            public float Time;
        }
        readonly List<Load> lifted=new List<Load>();
        struct Exposure
        {
            public int Cell;
            public float Intensity;
        }

        NativeList<Sample> floor,lip;
        NativeList<Exposure> exposed;
        NativeReference<Change> delta;
        readonly Vector3 at,forward;
        readonly float radius,duration,settling,hot;
        readonly bool submerged;
        readonly int count;
        int emitted;
        Random random;
        double time,weight,scale=-1,rounding;
        float settled,opened;
        const float Excavated=.805f;
        public double Displaced { get; private set; }
        public double Ejected { get; private set; }
        public double Returned { get; private set; }
        public double Loose => Displaced-Ejected-Returned;

        public static float Size(in Flight body,float coupling=1)
        {
            // Roll off the near field instead of making every large fragment
            // excavate the same disk. Loose chips spread much of the work in
            // the atmosphere and surface plume instead of cutting a deep bed.
            float work=(float)body.Energy*(.27f+.73f*coupling);
            float width=.0305f*Pow(work,.225f);
            if (width>10) width=10+9.1f*Log(1+(width-10)/9.1f);
            if (!body.Primary)
                width=Min(width*.84f,Max(2.15f,.22f*width+1.33f*(float)body.Radius));
            // At low specific work, a surviving stone dents the ground
            // on its own scale. High-speed excavation approaches the energy law.
            float dent=(float)body.Radius*1.52f*coupling;
            float blend=Clamp01((float)body.Speed/1250);
            // Keep a large remnant's actual silhouette legible in the scar.
            // The dispersed fragments keep the smaller, bounded footprint.
            if (body.Primary)
            {
                float excess=Max(0,(float)body.Radius-23);
                width+=1.05f*excess*excess/(excess+14);
            }
            return Min(body.Primary ? 108 : 53,Lerp(Min(width,dent),width,blend*blend*(3-2*blend)));
        }

        public Excavation(Experiment w,in Crossing hit,float width)
            : this(w,hit.At,hit.Body.Motion.normalized,width,hit.Body.Submerged,
                hit.Body.Glow*Clamp01((float)hit.Body.Speed/4200),hit.Body.Number,hit.Body.Primary) { }

        internal Excavation(Experiment w,Vector3 centre,Vector3 motion,float width,bool wet,
            float heat,int id,bool primary)
        {
            at=centre;
            submerged=wet;
            forward=new Vector3(motion.x,0,motion.z);
            radius=width;
            duration=.117f+.015f*width;
            settling=.197f+.208f*Sqrt(width);
            hot=heat;
            random=new Random((uint)unchecked(1234567*id+w.Basin.Shape.Options.Seed)|1u);
            // In overlapping cuts, keep the large ballistic clasts. The
            // unused share stays in the mobile fill and returns to the bed.
            int cap=w.Dynamics.Load>=600 ? 9 : w.Dynamics.Load>=320 ? 17 : 30;
            count=Clamp((int)((primary ? 1.72f : .86f)*width),0,cap);
            try
            {
                Survey(w);
                if (radius>1.1f) Collect(w);
            }
            catch { Dispose(); throw; }
        }

        // A piece still on the moving bed receives the front's upward and tangential
        // momentum. Pressure and distant shaking are handled by the wave fields.
        void Collect(Experiment w)
        {
            float span=radius*1.19f;
            foreach (var p in w.Pieces.All)
            {
                if (p.Removed) continue;
                bool root=p.Support==Fixing.Rooted;
                var pos=p.Attached ? p.Origin : p.Position;
                if (Abs(pos.x-at.x)>span || Abs(pos.z-at.z)>span) continue;
                if (root) pos-=p.Basis*Vector3.up*(p.Size.y*.5f);
                var delta=pos-at;
                float d=delta.magnitude/span;
                if (d>=1 || delta.y<-radius*.64f) continue;
                var direction=new Vector3(delta.x,0,delta.z).normalized;
                float scale=Clamp01((1-d)*2.7f)*Sqrt(radius*9.81f);
                float resistance=Clamp01(.51f+930/p.Density);
                float drive=scale*resistance*(submerged ? .46f : 1);
                if (drive<1.3f) continue;
                var side=Vector3.Cross(Vector3.up,direction);
                var motion=(.78f*direction+.33f*forward+Vector3.up*(1.12f-.77f*d))*drive;
                var spin=side*Min(root ? 3.25f : 7,drive*1.34f/Max(1,p.Size.y));
                lifted.Add(new Load { Piece=p,Drive=motion,Spin=spin,Time=.31f*d*d });
            }
        }

        void Lift(Experiment w,float t)
        {
            for (int i=lifted.Count-1;i>=0;i--)
            {
                var l=lifted[i];
                if (t<l.Time) continue;
                lifted.RemoveAt(i);
                var p=l.Piece;
                if (p.Removed) continue;
                if (!p.Mobile) w.Dynamics.Release(p,l.Drive,l.Spin);
                else
                {
                    p.Body.AddForce(l.Drive,ForceMode.VelocityChange);
                    p.Body.AddTorque(l.Spin,ForceMode.VelocityChange);
                }
            }
        }

        // Measure the pre-impact strata in parallel, then compact in row order.
        // Overlapping footprints still see the changes from the previous strike.
        void Survey(Experiment w)
        {
            var b=w.Basin;
            float reach=radius*2.38f;
            int l=Max(1,FloorToInt((at.x-reach+Basin.Radius)*2));
            int r=Min(Basin.GroundSide-2,CeilToInt((at.x+reach+Basin.Radius)*2));
            int n=Max(1,FloorToInt((at.z-reach+Basin.Radius)*2));
            int f=Min(Basin.GroundSide-2,CeilToInt((at.z+reach+Basin.Radius)*2));
            int cols=Max(0,r-l+1), size=cols*Max(0,f-n+1);
            floor=new NativeList<Sample>(Min(size,(int)(16*radius*radius)+32),Allocator.Persistent);
            lip=new NativeList<Sample>(Min(size,(int)(50*radius*radius)+32),Allocator.Persistent);
            exposed=new NativeList<Exposure>(256,Allocator.Persistent);
            delta=new NativeReference<Change>(Allocator.Persistent);
            if (size==0) return;
            using var field=new NativeArray<Footprint>(size,Allocator.TempJob);
            var job=new SurveyJob {
                Ground=b.Ground,Original=b.Original,Normal=b.Normal(at.x,at.z),
                At=at,Forward=forward,Radius=radius,Left=l,Near=n,Columns=cols,Field=field
            };
            if (size>4096) job.Schedule(size,384).Complete();
            else job.Run(size);
            new Extract { Field=field,Left=l,Near=n,Columns=cols,Floor=floor,Lip=lip,Total=delta }.Run();
            weight=delta.Value.Volume;
        }

        struct Footprint
        {
            public float U,Depth,Weight,Heat;
        }

        [BurstCompile(CompileSynchronously=true)]
        struct SurveyJob : IJobParallelFor
        {
            public Vector3 Normal,At,Forward;
            public float Radius;
            public int Left,Near,Columns;
            [ReadOnly] public NativeArray<float> Ground,Original;
            [WriteOnly] public NativeArray<Footprint> Field;

            public void Execute(int i)
            {
                int x=Left+i%Columns,z=Near+i/Columns;
                float px=x*.5f-Basin.Radius,pz=z*.5f-Basin.Radius;
                var offset=new Vector3(px-At.x,0,pz-At.z);
                float range=offset.magnitude;
                float distance=range/Radius;
                if (distance>2.38f) return;
                float downrange=Vector3.Dot(offset,Forward)/Max(.1f,range);
                var uv=new float2(px,pz);
                float waviness=.5f+.42f*noise.cnoise(new float2(357.34f,72.17f)+uv*.18f);
                float grain=.5f+.42f*noise.cnoise(new float2(11.7f,37.11f)+uv*.63f);
                float u=distance/(.905f+.14f*waviness+.049f*grain+.183f*downrange);
                if (u>=2.11f) return;
                const int n=Basin.GroundSide;
                int k=x+z*n;
                float height=Ground[k];
                Footprint v=new Footprint { U=u };
                if (u<1)
                {
                    float dx=Ground[k-1]-Ground[k+1],dz=Ground[k-n]-Ground[k+n];
                    float lean=Clamp01(1.27f/Sqrt(1+dx*dx+dz*dz)-.26f);
                    var section=new Earthworks.Section(lean<=.38f ? Layer.Fractured : Layer.Loam,
                        Original[k],Earthworks.Thickness(px,pz,lean));
                    float depth=Radius*(.354f+.076f*waviness+.023f*grain)*(1-u*u);
                    float firm=Max(0,section.Weathered-(height-depth));
                    float bed=Max(0,section.Rock-(height-depth));
                    depth-=Min(depth,firm)*.13f+Min(depth,bed)*.17f;
                    v.Depth=Max(0,depth+.47f*(height-At.y+Vector3.Dot(Normal,offset))*(1-u*u));
                    if (((x|z)&1)==0)
                    {
                        // Vary the heated surface with the same broken strata
                        // and obliquity as the excavation. Cold inclusions can
                        // divide the molten part into several lobes.
                        float ripple=noise.cnoise(uv*.109f+new float2(23.45f,-75.21f));
                        float reach=.73f+.097f*downrange+.24f*(waviness-.5f)+.091f*ripple;
                        float falloff=Clamp01(1-u*u/Max(.04f,reach*reach));
                        float sectionHeat=1.04f+.22f*downrange+.46f*(grain-.5f)+.46f*ripple-.29f*(waviness-.5f);
                        v.Heat=Clamp(falloff*(2-falloff)*sectionHeat,0,1.49f);
                    }
                }
                if (u>.84f)
                {
                    float arc=(u-1.13f)*(u<1.13f ? 3.45f : 1.03f);
                    float mound=Max(0,1-arc*arc);
                    float relief=Clamp(1+(At.y-height)/Max(4,Radius),.44f,1.62f);
                    v.Weight=mound*mound*(.73f+.67f*waviness+.29f*grain)*(1+.49f*downrange)*relief;
                }
                Field[i]=v;
            }
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Extract : IJob
        {
            [ReadOnly] public NativeArray<Footprint> Field;
            public int Left,Near,Columns;
            public NativeList<Sample> Floor,Lip;
            [WriteOnly] public NativeReference<Change> Total;
            public void Execute()
            {
                double weight=0;
                for (int i=0;i<Field.Length;i++)
                {
                    var v=Field[i];
                    if (v.Depth<=0 && v.Weight<=.0001f) continue;
                    int x=Left+i%Columns,z=Near+i/Columns;
                    float u=v.U;
                    if (v.Depth>0)
                        Floor.Add(new Sample { X=x,Z=z,Amount=v.Depth,Start=.32f*u*u,Duration=.34f+.14f*u,
                            Heat=v.Heat });
                    if (v.Weight>.0001f)
                    {
                        // Soil nearest the lip returns first. Larger radial
                        // excursions spend longer in flight. The outer apron
                        // settles in thinner layers over a shorter interval.
                        float distance=Clamp01((u-.84f)/1.27f);
                        float start=.76f*distance;
                        float settle=.075f+.18f*Clamp01(v.Weight*.67f);
                        Lip.Add(new Sample { X=x,Z=z,Amount=v.Weight,Start=start,Duration=settle });
                        weight+=v.Weight;
                    }
                }
                Total.Value=new Change { Volume=.25*weight };
            }
        }

        static float Ease(float t)
        {
            t=Clamp01(t);
            return t*t*(3-2*t);
        }

        struct Change
        {
            public double Volume,Carry;
            public int Count;
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Transfer : IJob
        {
            public Earthworks.SurfaceEdit Surface;
            [ReadOnly] public NativeArray<Sample> Samples;
            public float T,From;
            public double Deposit,Carry;
            public NativeList<Exposure> Exposed;
            [WriteOnly] public NativeReference<Change> Result;

            public void Execute()
            {
                Change change=default;
                double carry=Carry;
                for (int i=0;i<Samples.Length;i++)
                {
                    var v=Samples[i];
                    if (T<=v.Start || From>=v.Start+v.Duration) continue;
                    double fraction=Ease((T-v.Start)/v.Duration)-(double)Ease((From-v.Start)/v.Duration);
                    if (Deposit<0)
                    {
                        change.Volume-=.25*Surface.Modify(v.X,v.Z,(float)(-v.Amount*fraction));
                        if (v.Heat>.004f && T>=v.Start+v.Duration)
                            Exposed.Add(new Exposure { Cell=(v.X>>1)+(v.Z>>1)*Basin.Side,Intensity=v.Heat });
                    }
                    else
                    {
                        // Retain the rounding error in the running total, not
                        // a clipped excess at a rock ceiling or map edge.
                        double wanted=Deposit*v.Amount*fraction+carry;
                        if (wanted<.000001) { carry=wanted; continue; }
                        float actual=Surface.Modify(v.X,v.Z,(float)wanted);
                        carry=System.Math.Abs(wanted-actual)<.00002 ? wanted-actual : 0;
                        change.Volume+=.25*actual;
                    }
                    change.Count++;
                }
                change.Carry=carry;
                Result.Value=change;
            }
        }

        public void Dispose()
        {
            if (floor.IsCreated) floor.Dispose();
            if (lip.IsCreated) lip.Dispose();
            if (exposed.IsCreated) exposed.Dispose();
            if (delta.IsCreated) delta.Dispose();
        }

        // Charge and discharge the same reserve. A low rock ceiling or a clipped map edge
        // can leave fine ejecta outside the live bed, without duplicating the removed mass.
        public bool Step(Experiment w,float dt)
        {
            float from=opened;
            float start=duration*Excavated;
            time+=dt;
            float t=Min(1,(float)(time/duration));
            // A wide cut takes over a second. Keep the first and last
            // contact, accumulating exact height fractions between passes.
            if (from<Excavated) Lift(w,t);
            if (radius>60 && from>0 && t<Excavated && w.Tick%2!=0) return false;
            opened=t;
            int changed=0;
            double prior=Loose;
            var terrain=w.Terrain;
            var transfer=new Transfer { Surface=terrain.Surface, Result=delta,Exposed=exposed };
            if (from<Excavated)
            {
                exposed.Clear();
                transfer.From=from;
                transfer.T=t;
                transfer.Deposit=-1;
                transfer.Samples=floor.AsArray();
                transfer.Run();
                if (!submerged && hot>.01f)
                {
                    for (int i=0;i<exposed.Length;i++)
                    {
                        var patch=exposed[i];
                        w.Thermal.Expose(patch.Cell,hot*1720*patch.Intensity);
                    }
                }
                Displaced+=delta.Value.Volume;
                changed+=delta.Value.Count;
                while (emitted<count && t>=.07f+.55f*emitted/count && Loose>.032)
                {
                    Launch(w,t);
                    emitted++;
                }
            }
            float returned=Clamp01((float)((time-start)/settling));
            // The fine soil comes down together. Large, slowly settling aprons
            // accumulate up to six steps of fall before moving the bed.
            if (returned>0 && weight>0 && (radius<9 || w.Tick%(radius>60 ? 6 : 3)==0 || returned>=1))
            {
                if (scale<0) scale=System.Math.Max(0,Loose)/weight;
                transfer.Deposit=scale;
                transfer.Samples=lip.AsArray();
                transfer.From=settled;
                transfer.Carry=rounding;
                transfer.T=returned;
                transfer.Run();
                Returned+=delta.Value.Volume;
                settled=returned;
                rounding=delta.Value.Carry;
                changed+=delta.Value.Count;
            }
            if (changed>0)
            {
                Vector2 q=new Vector2(at.x,at.z),span=Vector2.one*(2.38f*radius);
                terrain.Include(new EditRegion(q-span,q+span,changed,(float)(prior-Loose)));
            }
            if (from<1 && t>=1 && hot>.01f && !submerged)
            {
                var centre=new Vector3(at.x,w.Basin.Height(at.x,at.z),at.z);
                w.Thermal.Neighbours(centre,.81f*radius,hot*1760,null);
            }
            return returned>=1;
        }

        void Launch(Experiment w,float t)
        {
            float yaw=emitted*2.399963f+random.NextFloat(-.57f,.57f);
            var side=new Vector3(Cos(yaw),0,Sin(yaw));
            Vector3 centre=at+side*(radius*(.13f+.98f*t));
            if (!Basin.Contains(centre.x,centre.z)) return;
            float size=Clamp(radius*random.NextFloat(.025f,.089f),.13f,1.52f);
            var kind=random.NextFloat()<.39f ? PieceKind.Clod : PieceKind.Rock;
            int variant=random.NextInt(4,16);
            float fill=w.Shapes.For(kind,variant).Fill;
            float length=Min(size,Pow((float)(Loose*.26)/(fill*.69f*.81f),1f/3));
            if (length<.096f) return;
            centre.y=w.Basin.Height(centre.x,centre.z)+length*.64f+.016f;
            var kick=(side+forward*.51f+Vector3.up*random.NextFloat(.46f,1.84f)).normalized;
            float speed=Sqrt(9.81f*radius)*random.NextFloat(1.13f,2.27f)*(submerged ? .6f : 1);
            var piece=w.Dynamics.Spawn(kind,centre,new Vector3(1,.69f,.81f)*length,
                Quaternion.Euler(random.NextFloat(-87,87),yaw*Rad2Deg,random.NextFloat(0,120)),
                kick*speed,Vector3.Cross(kick,Vector3.up)*random.NextFloat(-18,18),variant);
            Ejected+=piece.Volume;
            if (hot>.19f && random.NextFloat()<.38f)
                w.Thermal.Receive(piece,centre,hot*(1280+315*Sin(yaw*5.13f)),length*1.41f);
        }
    }
}
