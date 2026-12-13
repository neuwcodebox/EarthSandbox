using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EarthSandbox
{
    /// <summary>Owns all mobile pieces, including sleeping ones. Rendering cannot retire a load-bearing body.</summary>
    public sealed class Dynamics : IDisposable
    {
        struct Strike
        {
            public Piece Source, Target;
            public Vector3 Point, Velocity, Normal;
            public float Speed;
        }

        readonly Experiment world;
        readonly List<Piece> moving = new List<Piece>();
        readonly List<Strike> impacts = new List<Strike>();
        readonly PhysicsMaterial rock, wood, ice;
        public readonly FluidContact Water;
        public readonly Supports Supports;
        public readonly TreeLoads Trees;
        public IReadOnlyList<Piece> Bodies => moving;
        public int Awake { get; private set; }
        int previous;
        // Count live physical work, independent of the renderer and time scale.
        // During the pass over bodies Awake is a partial count.
        internal int Load => Mathf.Max(previous,Awake);

        public Dynamics(Experiment world)
        {
            this.world=world;
            Water=new FluidContact(world.Basin,world.Events);
            Supports=new Supports(world,this);
            Trees=new TreeLoads(world);
            rock=Surface("Granite",.59f,.48f,.115f);
            wood=Surface("Wood",.56f,.38f,.157f);
            ice=Surface("Ice",.11f,.073f,.045f);
        }

        static PhysicsMaterial Surface(string name,float hold,float slide,float rebound)
        {
            return new PhysicsMaterial(name) { staticFriction=hold,dynamicFriction=slide,bounciness=rebound,
                frictionCombine=PhysicsMaterialCombine.Average,bounceCombine=PhysicsMaterialCombine.Maximum };
        }

        public void Dispose()
        {
            Water.Dispose();
            Object.Destroy(rock);
            Object.Destroy(wood);
            Object.Destroy(ice);
        }

        public Piece Spawn(PieceKind kind,Vector3 centre,Vector3 size,Quaternion rotation,
            Vector3 velocity=default,Vector3 spin=default,int variant=0)
        {
            Piece piece=world.Pieces.Add(kind,centre,size,rotation,Fixing.Free,variant);
            Release(piece,velocity,spin);
            return piece;
        }

        internal const float Damping=.012f;

        public void Release(Piece piece,Vector3 velocity=default,Vector3 spin=default)
        {
            if (piece==null || piece.Removed || piece.Mobile) return;
            bool fallen=piece.Support!=Fixing.Free;
            if (piece.Support==Fixing.Rooted) Trees.Detach(piece);
            piece.Support=Fixing.Free;
            piece.SupportedFraction=0;
            if (!piece.Body)
            {
                var body=piece.Node.gameObject.AddComponent<Rigidbody>();
                piece.Body=body;
                piece.Collider.sharedMaterial = piece.Kind==PieceKind.Ice ? ice : piece.Wood ? wood : rock;
                body.mass=Mathf.Max(.005f,piece.Mass);
                body.centerOfMass=Vector3.Scale(piece.Shape.Centroid,piece.Size);
                body.linearDamping=Damping;
                body.angularDamping=.126f;
                body.maxAngularVelocity=45;
                body.maxDepenetrationVelocity=4.1f;
                body.solverIterations=10;
                body.solverVelocityIterations=3;
                body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
                var reporter=piece.Node.gameObject.AddComponent<CollisionReporter>();
                reporter.Owner=this;
                reporter.Part=piece;
                moving.Add(piece);
            }
            piece.Body.isKinematic=false;
            piece.Body.linearVelocity=velocity;
            piece.Body.angularVelocity=spin;
            piece.Body.WakeUp();
            if (fallen)
            {
                Water.CheckInitialContact(piece);
                world.Pieces.Redraw(piece);
                world.Events.Add(Occurrence.Release,piece.Position,velocity,Mathf.Pow(piece.Volume,1f/3f)*.5f,
                    piece.Mass*9.81f,piece.Id,Vector3.up,0);
                Supports.Invalidate();
            }
        }

        public void Remove(Piece p)
        {
            if (p.Removed) return;
            if (p.Crease) Object.Destroy(p.Crease);
            p.Removed=true;
            p.Node.gameObject.SetActive(false);
            Supports.Invalidate();
        }

        public void Before(float dt)
        {
            Trees.Step();
            world.Costs?.Mark(Stage.Roots);
            var edits=world.Terrain;
            edits.Publish();
            world.Costs?.Mark(Stage.Tiles);
            if (world.Land.Changes.Active.Length>0)
            {
                Supports.BedChanged(world.Land.Changes);
                world.Thermal.BedChanged(world.Land.Changes);
            }
            edits.Finish();
            world.Costs?.Mark(Stage.Bed);
            Supports.Step(dt);
            world.Costs?.Mark(Stage.Support);
            previous=Awake;
            Awake=0;
            for (int j=0;j<moving.Count;++j)
            {
                var p=moving[j];
                if (p.Removed || !p.Mobile) continue;
                if (p.Body.IsSleeping())
                {
                    var water=world.Basin.Sample(p.Position);
                    if (water.Current.sqrMagnitude>.74f || water.Level>p.Position.y && p.Density<1000 && water.Depth>.15f)
                        p.Body.WakeUp();
                    else continue;
                }
                Awake++;
                Water.Apply(p,dt);
                if (p.Kind==PieceKind.Tree) Trees.Drag(p);
            }
        }

        internal void Contact(Piece p,Collider other,Vector3 point,Vector3 normal,Vector3 velocity)
        {
            Piece target=world.Pieces.Find(other);
            if (target!=null && target.Mobile && p.Id>target.Id) return;
            float speed=Mathf.Abs(Vector3.Dot(velocity,normal));
            if (speed<.31f) return;
            if (Vector3.Dot(velocity,normal)>0) velocity=-velocity;
            impacts.Add(new Strike { Source=p, Target=target, Point=point, Normal=normal, Velocity=velocity, Speed=speed });
        }

        void Resolve(Strike hit)
        {
            var p=hit.Source;
            int other=hit.Target?.Id ?? -1;
            if (p.Removed || p.LastTarget==other && p.ContactTime+.077f>world.Seconds &&
                (p.LastContact-hit.Point).sqrMagnitude<.21f && hit.Speed<p.LastImpact*1.3f) return;
            p.LastContact=hit.Point;
            p.LastTarget=other;
            p.LastImpact=hit.Speed;
            p.ContactTime=world.Seconds;
            var target=hit.Target;
            float mass=target!=null && target.Mobile ? 1/(1/p.Mass+1/target.Mass) : p.Mass;
            float energy=.5f*mass*hit.Speed*hit.Speed;
            float radius=Mathf.Clamp(Mathf.Pow(p.Volume,1f/3f)*.52f,.034f,8);
            var surface=world.Basin.Sample(hit.Point);
            bool atBed=target==null && hit.Point.y<surface.Level-.05f && surface.Depth>.05f;
            if (atBed && !p.InWater && hit.Velocity.y<-.56f && p.LastEntry+8<world.Tick)
            {
                // A sloping bank can meet a face before any of its vertices enter the
                // same wet cell. The confirmed submerged point bounds the crossing time.
                Vector3 entry=new Vector3(hit.Point.x,surface.Level,hit.Point.z);
                float phase=1-(surface.Level-hit.Point.y)/(-hit.Velocity.y*SimulationClock.StepSeconds);
                world.Events.Add(Occurrence.Entry,entry,hit.Velocity,radius,energy,p.Id,Vector3.up,phase);
                p.LastEntry=world.Tick;
                p.InWater=true;
                p.WetAt(surface.Level,0,world.Tick);
                world.Pieces.Redraw(p);
            }
            world.Events.Add(atBed ? Occurrence.BedHit : Occurrence.Contact,hit.Point,hit.Velocity,radius,
                energy,p.Id,hit.Normal,target:other);
            if (atBed) world.Sediment.Stir(hit.Point,radius,energy);
            world.Fracture.Impact(p,hit.Point,-hit.Velocity,hit.Normal,energy);
            if (target!=null && !target.Removed)
                world.Fracture.Impact(target,hit.Point,hit.Velocity,-hit.Normal,energy);
            if (target!=null && target.Attached)
            {
                float shock=energy/Mathf.Max(1,target.Mass);
                if (target.Kind==PieceKind.Shingle && shock>1.46f)
                {
                    float kick=Mathf.Min(5,hit.Speed*.44f);
                    Release(target,hit.Velocity.normalized*kick);
                }
                else if (target.Damage>=1)
                    Release(target,hit.Velocity.normalized*Mathf.Min(6,hit.Speed*.3f));
            }
        }

        public void After()
        {
            int n=moving.Count;
            for (int i=0;i<n;i++)
            {
                var p=moving[i];
                if (p.Removed || !p.Mobile) continue;
                // A fast thin body or a newly raised bed can cross the back of a triangle
                // in one step. Recover only a centre already behind the surface.
                Vector3 centre=p.Body.worldCenterOfMass;
                if (Basin.Contains(centre.x,centre.z) && centre.y<world.Basin.Height(centre.x,centre.z)-.026f)
                {
                    float lift=Supports.Clearance(p,p.Position,p.Rotation);
                    if (lift>0)
                    {
                        p.Body.position+=Vector3.up*(lift+.001f);
                        var v=p.Body.linearVelocity;
                        if (v.y<0) p.Body.linearVelocity=new Vector3(v.x,0,v.z);
                    }
                }
                float old=p.Moisture;
                float stamp=p.Damp.State.x;
                Water.Measure(p);
                if (stamp!=p.Damp.State.x || !Mathf.Approximately(old,p.Moisture)) world.Pieces.Redraw(p);
            }
            Water.Publish();
            world.Costs?.Mark(Stage.Displacement);
            for (int i=0;i<impacts.Count;i++) Resolve(impacts[i]);
            impacts.Clear();
        }
    }
}
