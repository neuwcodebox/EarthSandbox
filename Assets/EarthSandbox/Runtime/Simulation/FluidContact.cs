using System.Collections.Generic;
using Unity.Jobs;
using UnityEngine;

namespace EarthSandbox
{
    /// <summary>Immersion, momentum and displacement on the live water column grid.</summary>
    public sealed partial class FluidContact : System.IDisposable
    {
        const float Density = 1000, Gravity = 9.81f;
        const int N = Basin.Side;
        readonly Basin basin;
        readonly Signals log;
        readonly float[] occupied = new float[N*N];
        readonly List<int> previous = new List<int>();
        public double Displacement { get; private set; }

        public FluidContact(Basin basin, Signals signals)
        {
            this.basin = basin;
            log = signals;
            Allocate();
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
            var job=Prepare(piece,matrix,false);
            job.Inverse=Quaternion.Inverse(piece.Rotation);
            job.Centre=body.worldCenterOfMass;
            job.Linear=body.linearVelocity;
            job.Angular=body.angularVelocity;
            job.Size=piece.Size;
            job.Material=piece.Density;
            job.Dt=dt;
            job.Run();
            var sum=result[0];
            if (sum.Force.sqrMagnitude>0)
            {
                body.AddForce(sum.Force);
                body.AddTorque(sum.Torque);
                if (sum.Reaction.sqrMagnitude>.25f)
                    Push(job.Centre,sum.Reaction*(dt/Density),Mathf.Max(1.5f,Mathf.Pow(piece.Volume,.33333f)));
            }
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
            var job=Prepare(piece,m,true);
            job.Run();
            var sum=result[0];
            count=sum.Touched;
            float unit=job.Unit;
            float underwater=sum.Volume;
            Vector3 cut=sum.Cut;
            float surfaceWeight=sum.Weight;
            Vector3 centre=piece.Position;
            // A sparse volume rule is fine for pressure, but contact timing needs the actual hull.
            bool changed = (piece.Submerged>0) != (underwater>0);
            bool check = changed || !piece.InWater || underwater<.15f*piece.Volume;
            if (check)
            {
                float gap=sum.Gap;
                Vector3 point=sum.Point;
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
            for (int j=0;j<count;j++)
            {
                int i=touched[j];
                float v=next[i];
                float terrain=basin.Ground[2*(i%N)+2*(i/N)*Basin.GroundSide];
                basin.Water.Bed[i]=terrain+v;
                occupied[i]=v;
                Displacement+=v;
                previous.Add(i);
                next[i]=0;
            }
            count=0;
        }

        public float Occupancy(int index) => occupied[index];
    }
}
