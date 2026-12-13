using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;

namespace EarthSandbox
{
    /// <summary>One pressure and drag evaluation for each immersed volume element.</summary>
    public sealed class FluidContact : System.IDisposable
    {
        const float Density = 1000, Gravity = 9.81f;
        const int N = Basin.Side;
        readonly Basin basin;
        readonly Signals log;
        readonly float[] occupied = new float[N*N], next = new float[N*N];
        readonly List<int> previous = new List<int>(), touched = new List<int>();
        public double Displacement { get; private set; }

        public FluidContact(Basin basin, Signals signals)
        {
            this.basin = basin;
            log = signals;
        }

        struct Immersed
        {
            public Vector3 Point, Current;
            public float Level, Fraction;
        }

        NativeArray<Vector3> nodes;
        NativeArray<Immersed> wet;
        NativeArray<int> count;

        public void Dispose()
        {
            if (nodes.IsCreated) nodes.Dispose();
            if (wet.IsCreated) wet.Dispose();
            if (count.IsCreated) count.Dispose();
        }

        // Evaluation order is preserved. Body impulses still affect the water
        // seen by the next body, while the expensive column lookups run in Burst.
        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict)]
        struct SampleJob : IJob
        {
            [ReadOnly] public NativeArray<Vector3> Nodes;
            [ReadOnly] public NativeArray<float> Ground, Bed;
            [ReadOnly] public NativeArray<Column> Water;
            [WriteOnly] public NativeArray<Immersed> Points;
            [WriteOnly] public NativeArray<int> Count;
            public Matrix4x4 Pose;
            public int Length;
            public float Span;
            public void Execute()
            {
                int n=0;
                for (int i=0;i<Length;i++)
                {
                    Vector3 p=Pose.MultiplyPoint3x4(Nodes[i]);
                    if (!Basin.Contains(p.x,p.z)) continue;
                    var c=Basin.ReadColumn(Ground,Bed,Water,p);
                    if (!c.HasSurface || c.Level<p.y-.5f*Span) continue;
                    Points[n++]=new Immersed
                    {
                        Point=p,Current=c.Current,Level=c.Level,Fraction=Immersion(c.Level,p.y,Span)
                    };
                }
                Count[0]=n;
            }
        }

        int Evaluate(Vector3[] samples,in Matrix4x4 pose,float span)
        {
            if (!nodes.IsCreated || nodes.Length<samples.Length)
            {
                Dispose();
                int capacity=Mathf.NextPowerOfTwo(samples.Length);
                nodes=new NativeArray<Vector3>(capacity,Allocator.Persistent);
                wet=new NativeArray<Immersed>(capacity,Allocator.Persistent);
                count=new NativeArray<int>(1,Allocator.Persistent);
            }
            NativeArray<Vector3>.Copy(samples,nodes,samples.Length);
            new SampleJob
            {
                Pose=pose,Span=span,Length=samples.Length,Nodes=nodes,Points=wet,Count=count,
                Ground=basin.Ground,Bed=basin.Water.Bed,Water=basin.Water.Cells
            }.Run();
            return count[0];
        }

        static float HeightSpan(Piece piece, Matrix4x4 pose)
        {
            Vector3 d = piece.Shape.Slice;
            return Mathf.Max(.008f,Mathf.Abs(pose.m10)*d.x + Mathf.Abs(pose.m11)*d.y + Mathf.Abs(pose.m12)*d.z);
        }

        public static float Immersion(float level,float y,float span) =>
            Mathf.Clamp01(.5f + (level-y)/span);

        public static float Buoyancy(float volume) => volume*Density*Gravity;

        // Projected area divided by volume. Drag may dissipate at most half the relative speed per step.
        static float Drag(Vector3 velocity, Quaternion inverse, Vector3 size, float density, float dt)
        {
            var v = inverse * velocity;
            float rate = .54f*Density*(Mathf.Abs(v.x)/size.x+Mathf.Abs(v.y)/size.y+Mathf.Abs(v.z)/size.z);
            return Mathf.Min(rate + 135,.5f*density/dt);
        }

        // Conservative broad phase. Bound the transformed hull AND the volume
        // nodes, including the two columns used on either side of a shoreline.
        bool MayTouch(Piece p, in Matrix4x4 m)
        {
            Vector3 h=p.Shape.HalfExtent;
            float dx=Mathf.Abs(m.m00)*h.x+Mathf.Abs(m.m01)*h.y+Mathf.Abs(m.m02)*h.z+.0005f;
            float dz=Mathf.Abs(m.m20)*h.x+Mathf.Abs(m.m21)*h.y+Mathf.Abs(m.m22)*h.z+.0005f;
            float x=m.m03+Basin.Radius, z=m.m23+Basin.Radius;
            int x0=Mathf.Max(0,Mathf.FloorToInt(x-dx)), x1=Mathf.Min(N-1,Mathf.CeilToInt(x+dx));
            int z0=Mathf.Max(0,Mathf.FloorToInt(z-dz)), z1=Mathf.Min(N-1,Mathf.CeilToInt(z+dz));
            float lower=m.m13-Mathf.Abs(m.m10)*h.x-Mathf.Abs(m.m11)*h.y-Mathf.Abs(m.m12)*h.z
                -.5f*HeightSpan(p,m)-.001f;
            var water=basin.Water.Cells;
            var bed=basin.Water.Bed;
            for (int j=z0;j<=z1;j++)
            for (int i=x0;i<=x1;i++)
            {
                int k=i+j*N;
                float d=water[k].Depth;
                if (d>Basin.Film && bed[k]+d>=lower) return true;
            }
            return false;
        }

        public void Apply(Piece piece,float dt)
        {
            Rigidbody body = piece.Body;
            if (body.IsSleeping()) return;
            var matrix = piece.Node.localToWorldMatrix;
            if (!MayTouch(piece,matrix)) return;
            var inverse = Quaternion.Inverse(piece.Rotation);
            var centre = body.worldCenterOfMass;
            var linear = body.linearVelocity;
            var angular = body.angularVelocity;
            var samples = piece.Shape.Samples;
            float unit = piece.Volume/samples.Length;
            float span = HeightSpan(piece,matrix);
            Vector3 force = Vector3.zero, torque = Vector3.zero;
            Vector3 reaction = Vector3.zero;
            int n=Evaluate(samples,matrix,span);
            for (int i=0;i<n;i++)
            {
                var column=wet[i];
                Vector3 p=column.Point;
                float f=column.Fraction;
                float volume = unit*f;
                p.y -= (1-f)*.5f*span;
                Vector3 r = p-centre;
                var velocity = linear + Vector3.Cross(angular,r) - column.Current;
                Vector3 drag = -velocity*(volume*Drag(velocity,inverse,piece.Size,piece.Density,dt));
                Vector3 df = drag+Vector3.up*Buoyancy(volume);
                force += df;
                torque += Vector3.Cross(r,df);
                reaction -= drag;
            }
            if (force.sqrMagnitude>0)
            {
                body.AddForce(force);
                body.AddTorque(torque);
                if (reaction.sqrMagnitude>.25f)
                    Push(centre,reaction*(dt/Density),Mathf.Max(1.5f,Mathf.Pow(piece.Volume,.33333f)));
            }
        }

        void Deposit(int index,float share)
        {
            if (share<=0) return;
            if (next[index]==0) touched.Add(index);
            next[index] += share;
        }

        // On a broad hull the shallow-water column cannot carry the pressure
        // sideways below a free overhang. Spread the displaced volume with a
        // cubic kernel whose width follows the body's equivalent diameter.
        const int MaxReach=6;
        readonly float[] horizontal=new float[2*MaxReach],vertical=new float[2*MaxReach];
        readonly float[] kernel=new float[4*MaxReach*MaxReach];

        static void Spline(float[] weights,int reach,float f,float invScale)
        {
            for (int i=0;i<2*reach;i++)
            {
                float t=Mathf.Abs((i+1-reach-f)*invScale);
                float a=Mathf.Max(0,2-t),b=Mathf.Max(0,1-t);
                weights[i]=a*a*a-4*b*b*b;
            }
        }

        void Displace(Vector3 p,float level,float volume,float scale)
        {
            float x=p.x+Basin.Radius,z=p.z+Basin.Radius;
            int ix=Mathf.Min((int)x,N-2),iz=Mathf.Min((int)z,N-2);
            float u=x-ix,v=z-iz;
            if (scale>0)
            {
                int reach=Mathf.CeilToInt(2*scale);
                int x0=ix+1-reach,z0=iz+1-reach;
                int left=Mathf.Max(0,-x0),right=Mathf.Min(2*reach,N-x0);
                int lower=Mathf.Max(0,-z0),upper=Mathf.Min(2*reach,N-z0);
                Spline(horizontal,reach,u,1/scale);
                Spline(vertical,reach,v,1/scale);
                int n=0;
                float sum=0;
                for (int j=lower;j<upper;j++)
                for (int k=left;k<right;k++)
                {
                    int ground=2*((j+z0)*Basin.GroundSide+k+x0);
                    float shore=Mathf.Clamp01((level-basin.Ground[ground])/.37f);
                    float w=horizontal[k]*vertical[j]*shore;
                    kernel[n++]=w;
                    sum+=w;
                }
                if (sum>.0001f)
                {
                    float unit=volume/sum;
                    n=0;
                    for (int j=lower;j<upper;j++)
                    for (int k=left;k<right;k++)
                        Deposit((j+z0)*N+k+x0,unit*kernel[n++]);
                    return;
                }
            }
            int i=ix+iz*N;
            Deposit(i,(1-u)*(1-v)*volume);
            Deposit(i+1,u*(1-v)*volume);
            Deposit(i+N,(1-u)*v*volume);
            Deposit(i+N+1,u*v*volume);
        }

        // Unfastening a wet post must not create a new water crossing.
        public void CheckInitialContact(Piece piece)
        {
            var m=piece.Node.localToWorldMatrix;
            foreach (var v in piece.Shape.Hull)
            {
                var p=m.MultiplyPoint3x4(v);
                if (!Basin.Contains(p.x,p.z)) continue;
                var c=basin.Sample(p);
                if (c.HasSurface && p.y<=c.Level)
                {
                    piece.InWater=true;
                    piece.WetAt(c.Level,0,log.Tick);
                    return;
                }
            }
        }

        internal static Vector3 LongAxis(Piece piece)
        {
            var d=piece.Size;
            if (d.y>2.45f*Mathf.Max(d.x,d.z)) return piece.Rotation*Vector3.up*(.5f*d.y);
            if (d.x>2.45f*Mathf.Max(d.y,d.z)) return piece.Rotation*Vector3.right*(.5f*d.x);
            if (d.z>2.45f*Mathf.Max(d.x,d.y)) return piece.Rotation*Vector3.forward*(.5f*d.z);
            return Vector3.zero;
        }

        public void Measure(Piece piece)
        {
            Matrix4x4 m = piece.Node.localToWorldMatrix;
            if (!piece.InWater && piece.Submerged==0 && !MayTouch(piece,m)) return;
            var samples = piece.Shape.Samples;
            float unit = piece.Volume/samples.Length;
            float span = HeightSpan(piece,m);
            float underwater = 0;
            Vector3 cut=default;
            float surfaceWeight=0;
            Vector3 centre = piece.Position;
            float scale=unit>.054f ? Mathf.Clamp(.58f*Mathf.Pow(piece.Volume,1f/3f),1,MaxReach*.5f) : 0;
            int n=Evaluate(samples,m,span);
            for (int i=0;i<n;i++)
            {
                var column=wet[i];
                Vector3 p=column.Point;
                float coverage=column.Fraction;
                float v=unit*coverage;
                if (coverage<1)
                {
                    float weight=coverage*(1-coverage);
                    cut+=new Vector3(p.x,column.Level,p.z)*weight;
                    surfaceWeight+=weight;
                }
                underwater += v;
                Displace(p,column.Level,v,scale);
            }

            // A sparse volume rule is fine for pressure, but contact timing needs the actual hull.
            bool changed = (piece.Submerged>0) != (underwater>0);
            bool check = changed || !piece.InWater || underwater<.15f*piece.Volume;
            if (check)
            {
                float gap = float.MaxValue;
                Vector3 point = centre;
                foreach (var v in piece.Shape.Hull)
                {
                    var p = m.MultiplyPoint3x4(v);
                    if (!Basin.Contains(p.x,p.z)) continue;
                    var c = basin.Sample(p);
                    if (!c.HasSurface || p.y-c.Level >= gap) continue;
                    gap = p.y-c.Level;
                    point = new Vector3(p.x,c.Level,p.z);
                }
                if (!piece.InWater && gap<=0)
                {
                    var motion = piece.Body.GetPointVelocity(point);
                    float speed = Mathf.Max(0,-motion.y);
                    float radius = Mathf.Clamp(Mathf.Pow(piece.Volume,1f/3f)*.67f,.055f,8);
                    float phase = 1 + gap/Mathf.Max(.005f,speed*SimulationClock.StepSeconds);
                    piece.InWater = true;
                    piece.WetAt(point.y,underwater/piece.Volume,log.Tick);
                    if (speed>.56f && log.Tick-piece.LastEntry>8)
                    {
                        var offset=centre-point;
                        offset.y=0;
                        log.Add(Occurrence.Entry,point,motion,radius,.5f*piece.Mass*speed*speed,
                            piece.Id,Vector3.up,phase,offset,LongAxis(piece));
                        piece.LastEntry = log.Tick;
                        Splash(point,radius,speed,piece.Volume);
                    }
                }
                if (piece.InWater && gap>.028f && underwater<unit*.04f)
                {
                    piece.InWater=false;
                    if (gap<float.MaxValue && piece.Body.linearVelocity.y>.42f)
                        log.Add(Occurrence.Exit,point,piece.Body.linearVelocity,Mathf.Pow(piece.Volume,.333f)*.5f,
                            .5f*piece.Mass*piece.Body.linearVelocity.sqrMagnitude,piece.Id,Vector3.up,1,centre-point,LongAxis(piece));
                }
            }
            // A slowly tipping large rock touches the strand before the broad face
            // enters. Continue to use the actually wetted section as it sweeps forward.
            if (underwater>0 && (piece.InWater || underwater>.05f*piece.Volume))
            {
                float level=surfaceWeight>.003f ? cut.y/surfaceWeight : basin.Sample(centre).Level;
                piece.WetAt(level,underwater/piece.Volume,log.Tick);
            }
            float dv=underwater-piece.Submerged;
            if (piece.InWater && dv>.00045f && surfaceWeight>.003f && log.Tick-piece.LastEntry>6 &&
                (log.Tick+piece.Id)%4==0 && !piece.Body.IsSleeping())
            {
                cut/=surfaceWeight;
                Vector3 relative=piece.Body.GetPointVelocity(cut)-basin.Sample(cut).Current;
                float v=Mathf.Max(0,-relative.y)+.32f*new Vector2(relative.x,relative.z).magnitude;
                if (v>.92f)
                {
                    float radius=Mathf.Clamp(Mathf.Sqrt(dv*60/(v*3.14f)),.12f,4.3f);
                    float energy=500*dv*v*v;
                    Vector3 away=new Vector3(cut.x-centre.x,0,cut.z-centre.z).normalized;
                    log.Add(Occurrence.Wash,cut,relative,radius,energy,piece.Id,away);
                }
            }
            piece.Submerged = underwater;
        }

        void Splash(Vector3 point,float radius,float down,float volume)
        {
            // Radial momentum only. The new immersed volume is accounted for exactly once by Publish().
            float range = Mathf.Max(1.95f,radius*1.92f);
            float intensity = Mathf.Min(3.7f,down*.19f)*Mathf.Clamp01(volume*.67f);
            int ceil = Mathf.CeilToInt(range);
            int cx = Mathf.RoundToInt(point.x), cz = Mathf.RoundToInt(point.z);
            for (int dz=-ceil; dz<=ceil; ++dz)
            for (int dx=-ceil; dx<=ceil; ++dx)
            {
                float x = cx+dx, z = cz+dz;
                if (!Basin.Contains(x,z)) continue;
                int i = Basin.Cell(x,z);
                var c = basin.Water.Cells[i];
                if (c.Depth<=.03f) continue;
                float u = x-point.x, v = z-point.z;
                float a = intensity*Mathf.Min(c.Depth,1.4f)/range;
                c.X += a*(u+.5f)*Mathf.Max(0,1-((u+.5f)*(u+.5f)+v*v)/(range*range));
                c.Z += a*(v+.5f)*Mathf.Max(0,1-(u*u+(v+.5f)*(v+.5f))/(range*range));
                basin.Water.Cells[i] = c;
            }
        }

        void Push(Vector3 p,Vector3 impulse,float range)
        {
            int ceil = Mathf.CeilToInt(range);
            float normalization = 2/(Mathf.PI*range*range);
            for (int z=-ceil;z<=ceil;z++)
            for (int x=-ceil;x<=ceil;x++)
            {
                float r2 = (z*z+x*x)/(range*range);
                if (r2>=1 || !Basin.Contains(p.x+x,p.z+z)) continue;
                int i=Basin.Cell(p.x+x,p.z+z);
                var c = basin.Water.Cells[i];
                if (c.Depth<.02f) continue;
                float weight = (1-r2)*normalization;
                c.X += Mathf.Clamp(impulse.x*weight,-.45f*c.Depth,.45f*c.Depth);
                c.Z += Mathf.Clamp(impulse.z*weight,-.45f*c.Depth,.45f*c.Depth);
                basin.Water.Cells[i]=c;
            }
        }

        public void Publish()
        {
            Displacement=0;
            foreach (int i in previous)
            {
                if (next[i]<=0)
                {
                    basin.Water.Bed[i]=basin.Ground[2*(i%N)+2*(i/N)*Basin.GroundSide];
                    occupied[i]=0;
                }
            }
            previous.Clear();
            foreach (int i in touched)
            {
                float v=next[i];
                float terrain=basin.Ground[2*(i%N)+2*(i/N)*Basin.GroundSide];
                basin.Water.Bed[i]=terrain+v;
                occupied[i]=v;
                Displacement+=v;
                previous.Add(i);
                next[i]=0;
            }
            touched.Clear();
        }

        public float Occupancy(int index) => occupied[index];

        internal void Record(RecordBuffer r)
        {
            Displacement=r.Value(Displacement);
            if (!r.Key) return;
            if (!r.Write) foreach (int i in previous) occupied[i]=0;
            r.Items(previous);
            var samples=r.Scratch<float>(previous.Count);
            if (r.Write)
                for (int i=0;i<previous.Count;i++) samples[i]=occupied[previous[i]];
            r.Data(samples,previous.Count);
            if (!r.Write)
                for (int i=0;i<previous.Count;i++) occupied[previous[i]]=samples[i];
        }
    }
}
