using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    /// <summary>Resolved part of a fast contact. The front opens a cavity in successive
    /// strata. Large clasts use rigid bodies, the remaining volume returns as mobile fill.</summary>
    internal sealed class Excavation
    {
        struct Sample
        {
            public int X,Z;
            public float Amount,Start,Duration;
        }
        struct Load
        {
            public Piece Piece;
            public Vector3 Drive,Spin;
            public float Time;
        }
        readonly List<Load> lifted=new List<Load>();
        readonly List<Sample> floor=new List<Sample>();
        readonly List<Sample> lip=new List<Sample>();
        readonly Vector3 at,forward;
        readonly float radius,duration,hot;
        readonly bool submerged;
        readonly int count;
        int emitted;
        Random random;
        double time,reserve;
        public double Displaced { get; private set; }
        public double Ejected { get; private set; }
        public double Returned { get; private set; }
        public double Loose => Displaced-Ejected-Returned;

        public static float Size(double joules) =>
            Min(32,.0305f*Pow((float)joules,.225f));

        public Excavation(Experiment w,in Crossing hit,float width)
        {
            at=hit.At;
            submerged=hit.Body.Submerged;
            Vector3 motion=hit.Body.Motion.normalized;
            forward=new Vector3(motion.x,0,motion.z);
            radius=width;
            duration=.117f+.015f*width;
            hot=Clamp01((float)(hit.Body.Speed-490)/4200);
            random=new Random((uint)unchecked(1234567*hit.Body.Number+w.Basin.Shape.Options.Seed)|1u);
            count=Clamp((int)(1.72f*width),0,30);
            Survey(w);
            if (radius>1.1f) Collect(w);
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

        void Survey(Experiment w)
        {
            var b=w.Basin;
            float reach=radius*2.27f;
            int l=Max(1,FloorToInt((at.x-reach+Basin.Radius)*2));
            int r=Min(Basin.GroundSide-2,CeilToInt((at.x+reach+Basin.Radius)*2));
            int n=Max(1,FloorToInt((at.z-reach+Basin.Radius)*2));
            int f=Min(Basin.GroundSide-2,CeilToInt((at.z+reach+Basin.Radius)*2));
            var normal=b.Normal(at.x,at.z);
            for (int z=n;z<=f;z++)
            for (int x=l;x<=r;x++)
            {
                float px=x*.5f-Basin.Radius,pz=z*.5f-Basin.Radius;
                var offset=new Vector3(px-at.x,0,pz-at.z);
                float range=offset.magnitude;
                if (range>reach) continue;
                float downrange=Vector3.Dot(offset,forward)/Max(.1f,range);
                float distance=range/radius;
                if (distance>2.23f) continue;
                float waviness=PerlinNoise(357.34f+px*.18f,72.17f+pz*.18f);
                float grain=PerlinNoise(11.7f+px*.63f,37.11f+pz*.63f);
                float u=distance/(.905f+.14f*waviness+.049f*grain+.183f*downrange);
                if (u>=1.8f) continue;
                float height=b.Ground[x+z*Basin.GroundSide];
                if (u<1)
                {
                    var section=w.Terrain.Profile(px,pz);
                    float depth=radius*(.38f+.094f*waviness+.03f*grain)*(1-u*u);
                    // Intersect the work profile with local rock and the pre-existing slope.
                    float firm=Max(0,section.Weathered-(height-depth));
                    float bed=Max(0,section.Rock-(height-depth));
                    depth-=Min(depth,firm)*.13f+Min(depth,bed)*.17f;
                    depth=Max(0,depth+.47f*(height-at.y+Vector3.Dot(normal,offset))*(1-u*u));
                    floor.Add(new Sample { X=x,Z=z,Amount=depth,Start=.32f*u*u,Duration=.34f+.14f*u });
                }
                else
                {
                    float arc=(u-1.16f)*(u<1.16f ? 5.6f : 1.66f);
                    float mound=Max(0,1-arc*arc);
                    float weight=mound*mound*(.58f+waviness+.5f*grain)*(1+.6f*downrange);
                    if (weight>.0001f) lip.Add(new Sample { X=x,Z=z,Amount=weight,Start=.26f+.43f*(u-1),Duration=.37f });
                }
            }
        }

        static float Ease(float t)
        {
            t=Clamp01(t);
            return t*t*(3-2*t);
        }

        // Charge and discharge the same reserve. A low rock ceiling or a clipped map edge
        // can leave fine ejecta outside the live bed, without duplicating the removed mass.
        public bool Step(Experiment w,float dt)
        {
            float from=(float)(time/duration);
            time+=dt;
            float t=Min(1,(float)(time/duration));
            int changed=0;
            double prior=Loose;
            var terrain=w.Terrain;
            Lift(w,t);
            foreach (var v in floor)
            {
                if (t<=v.Start || from>=v.Start+v.Duration) continue;
                float amount=v.Amount*(Ease((t-v.Start)/v.Duration)-Ease((from-v.Start)/v.Duration));
                Displaced-=.25*terrain.Modify(v.X,v.Z,-amount);
                changed++;
            }
            while (emitted<count && t>=.07f+.55f*emitted/count && Loose>.032)
            {
                Launch(w,t);
                emitted++;
            }
            double available=Loose;
            if (available>.0001 && t>.26f)
            {
                float weight=0;
                foreach (var v in lip) weight+=v.Amount*Ease((t-v.Start)/v.Duration);
                // Newly excavated material travels over the lip for a finite time.
                double use=t>=1 ? available : System.Math.Max(0,available-reserve*.32)*Ease((t-.26f)/.7f);
                reserve=available;
                if (weight>.1f && use>.0001)
                {
                    float scale=(float)(4*use/weight);
                    foreach (var v in lip)
                    {
                        float load=v.Amount*Ease((t-v.Start)/v.Duration)*scale;
                        if (load<.000001f) continue;
                        Returned+=.25*terrain.Modify(v.X,v.Z,load);
                        changed++;
                    }
                }
            }
            if (changed>0)
            {
                Vector2 q=new Vector2(at.x,at.z),span=Vector2.one*(2.27f*radius);
                terrain.Include(new EditRegion(q-span,q+span,changed,(float)(prior-Loose)));
            }
            if (t>=1 && hot>.01f && !submerged)
            {
                var centre=new Vector3(at.x,w.Basin.Height(at.x,at.z),at.z);
                w.Thermal.Apply(centre,.81f*radius,hot*1760);
            }
            return t>=1;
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
            if (hot>.19f && random.NextFloat()<.38f) w.Thermal.Receive(piece,centre,1120*hot);
        }

        // Restore a moving excavation front without surveying a partially
        // excavated bed or applying its initial impact a second time.
        internal Excavation(RecordBuffer r,PieceStore parts)
        {
            at=r.Value(at);
            forward=r.Value(forward);
            radius=r.Value(radius);
            duration=r.Value(duration);
            hot=r.Value(hot);
            submerged=r.Value(submerged);
            count=r.Value(count);
            Progress(r,parts);
        }

        internal void Save(RecordBuffer r)
        {
            r.Value(at);
            r.Value(forward);
            r.Value(radius);
            r.Value(duration);
            r.Value(hot);
            r.Value(submerged);
            r.Value(count);
            Progress(r,null);
        }

        void Progress(RecordBuffer r,PieceStore parts)
        {
            emitted=r.Value(emitted);
            random=r.Value(random);
            time=r.Value(time);
            reserve=r.Value(reserve);
            Displaced=r.Value(Displaced);
            Ejected=r.Value(Ejected);
            Returned=r.Value(Returned);
            r.Items(floor);
            r.Items(lip);
            int n=r.Value(lifted.Count);
            for (int i=0;i<n;i++)
            {
                var a=r.Write ? lifted[i] : default;
                int id=r.Value(a.Piece?.Id??-1);
                a.Drive=r.Value(a.Drive);
                a.Spin=r.Value(a.Spin);
                a.Time=r.Value(a.Time);
                if (!r.Write) { a.Piece=parts[id]; lifted.Add(a); }
            }
        }
    }
}
