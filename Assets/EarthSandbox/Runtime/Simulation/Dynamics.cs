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
        public double DepartedMass { get; private set; }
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
            Trees.Dispose();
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
            long start=world.Costs?.Sample()??0;
            bool fallen=piece.Support!=Fixing.Free;
            if (piece.Support==Fixing.Rooted) Trees.Detach(piece);
            piece.Support=Fixing.Free;
            world.Pieces.Anchors.Detach(piece);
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
                if (piece.Kind==PieceKind.Tree)
                {
                    // The collider is a narrow stem. Include the rotational
                    // inertia of wood and foliage away from the centre line.
                    float height=piece.Size.y;
                    body.inertiaTensor+=Vector3.one*(body.mass*.00145f*height*height);
                    body.maxAngularVelocity=Mathf.Clamp(54/height,4,12);
                }
                body.maxDepenetrationVelocity=4.1f;
                bool many=Load>136;
                piece.Reduced=many;
                body.solverIterations=many ? 4 : 10;
                body.solverVelocityIterations=many ? 1 : 3;
                if (many) body.sleepThreshold=.018f;
                body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
                var reporter=piece.Node.gameObject.AddComponent<CollisionReporter>();
                reporter.Owner=this;
                reporter.Part=piece;
                moving.Add(piece);
            }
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
            world.Costs?.Add(Stage.Release,start);
        }

        public void Remove(Piece p)
        {
            if (p.Removed) return;
            if (p.Crease) Object.Destroy(p.Crease);
            p.Removed=true;
            world.Pieces.Anchors.Detach(p);
            p.Node.gameObject.SetActive(false);
            Supports.Invalidate();
        }

        internal const int BatchAt=520;
        bool pendingStep;
        internal bool WaitingForContact => pendingStep;
        internal float Before(float dt)
        {
            var edits=world.Terrain;
            bool defer=!pendingStep && Load>=BatchAt;
            edits.Prepare(defer);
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
            // A fixed stand can move with the ground without needing a
            // rigid solve. Keep raycasts and heat queries on the updated pose.
            if (moving.Count==0)
            {
                world.Land.Commit();
                Physics.SyncTransforms();
                return 0;
            }
            // Keep the bed, wave and support clocks at 60 Hz. During mass
            // motion only, integrate the accumulated impulses over two ticks.
            // Displaced water stays published until the next rigid pose.
            if (defer)
            {
                pendingStep=true;
                return 0;
            }
            if (pendingStep) dt*=2;
            pendingStep=false;
            previous=Awake;
            Awake=0;
            Water.Crowded=Load>=128;
            for (int j=0;j<moving.Count;++j)
            {
                var p=moving[j];
                if (p.Removed) continue;
                p.Dormant=p.Body.IsSleeping();
                if (p.Dormant)
                {
                    // A sleeper already displaces water. Wake on a new wet
                    // crossing, a level change, a current, or a real bed edit.
                    if ((world.Tick+p.Id)%5!=0) continue;
                    // A long board can have a wet end while its centre is still
                    // over dry land. Check its bounds before ruling out a wake.
                    if (!p.InWater && p.Submerged<=0)
                    {
                        if (!Water.CanReach(p)) continue;
                    }
                    else
                    {
                        var water=world.Basin.Sample(p.Position);
                        bool deep=p.RestVolume>.92f*p.Volume && p.Density>1100;
                        // A level oscillation above an immersed rock does not
                        // increase buoyancy. Watch its displacement and current.
                        if ((water.Depth<=.03f || water.Current.sqrMagnitude<(deep ? .64f : .25f)) &&
                            Mathf.Abs(p.Submerged-p.RestVolume)<p.Volume*.039f &&
                            (deep || Mathf.Abs(water.Level-p.WetReference)<.038f)) continue;
                    }
                    p.Dormant=false;
                    p.Body.WakeUp();
                    p.RestTicks=0;
                }
                if (Load>160 && !p.Reduced)
                {
                    p.Body.solverIterations=4;
                    p.Body.solverVelocityIterations=1;
                    p.Body.sleepThreshold=.018f;
                    p.Reduced=true;
                }
                else if (Load<70 && p.Reduced)
                {
                    p.Body.solverIterations=10;
                    p.Body.solverVelocityIterations=3;
                    p.Body.sleepThreshold=Physics.sleepThreshold;
                    p.Reduced=false;
                }
                Awake++;
                Water.Enqueue(p,false);
            }
            world.Costs?.Mark(Stage.PreWater);
            Water.Apply(dt);
            world.Costs?.Mark(Stage.Buoyancy);
            Trees.DragAll(moving);
            world.Costs?.Mark(Stage.Crowns);
            world.Land.Commit();
            return dt;
        }

        internal void Contact(Piece p,Collider other,Vector3 point,Vector3 normal,Vector3 velocity)
        {
            float speed=Mathf.Abs(Vector3.Dot(velocity,normal));
            if (speed<.31f) return;
            Piece target=world.Pieces.Find(other);
            if (target!=null && target.Mobile && p.Id>target.Id) return;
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

        // A long piece may rotate even when its centre appears still. Include
        // the tip speed, and leave free fall, water entry and tight contacts to PhysX.
        void Settle(Piece p,int ticks)
        {
            var body=p.Body;
            if (body.IsSleeping())
            {
                if (!p.Dormant)
                {
                    p.WetReference=world.Basin.Sample(p.Position).Level;
                    p.RestVolume=p.Submerged;
                }
                return;
            }
            var spin=body.angularVelocity;
            float drift=body.linearVelocity.sqrMagnitude;
            float speed=drift+spin.sqrMagnitude*p.Size.sqrMagnitude*.25f;
            if (drift<.09f && speed>.0064f && p.Size.sqrMagnitude>2)
            {
                // Turning about the long axis of a beam barely moves its tips.
                // Bound the three local velocity components at the box corners.
                Vector3 v=Quaternion.Inverse(p.Rotation)*spin,d=p.Size;
                float x=Mathf.Abs(v.y)*d.z+Mathf.Abs(v.z)*d.y;
                float y=Mathf.Abs(v.z)*d.x+Mathf.Abs(v.x)*d.z;
                float z=Mathf.Abs(v.x)*d.y+Mathf.Abs(v.y)*d.x;
                speed=Mathf.Min(speed,drift+.25f*(x*x+y*y+z*z));
            }
            // A slow fragment moves less than a fraction of its thickness in
            // one step. Reserve swept bounds for rapid travel and rotation.
            float width=Mathf.Min(p.Size.x,Mathf.Min(p.Size.y,p.Size.z));
            // In a dense debris field allow discrete contacts below one
            // fifth of a thickness per step, including angular travel.
            float safe=Mathf.Min(Load>300 ? 16 : 1.44f,width*width*144/(ticks*ticks));
            if (p.Reduced && !p.CoarseContact && speed<safe && !p.Crease)
            {
                p.CoarseContact=true;
                body.collisionDetectionMode=CollisionDetectionMode.Discrete;
            }
            if (speed>=.021f)
            {
                p.RestTicks=(byte)(speed<.059f && p.RestTicks>4 ? p.RestTicks-4 : 0);
                if (p.CoarseContact && speed>Mathf.Max(.15f,safe*2.5f))
                {
                    p.CoarseContact=false;
                    body.collisionDetectionMode=CollisionDetectionMode.ContinuousSpeculative;
                }
                return;
            }
            if (p.RestTicks<90) p.RestTicks+=(byte)ticks;
            if (p.RestTicks>=15 && !p.CoarseContact && !p.Crease)
            {
                p.CoarseContact=true;
                body.collisionDetectionMode=CollisionDetectionMode.Discrete;
            }
            if (p.RestTicks<(p.Density>1100 && p.Submerged>.8f*p.Volume ? 19 : 34) ||
                speed>.0064f || p.Submerged>p.Volume*.11f && p.Density<1000) return;
            p.WetReference=world.Basin.Sample(p.Position).Level;
            p.RestVolume=p.Submerged;
            body.Sleep();
        }

        void Recover(Piece p,Vector3 centre)
        {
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
        }

        internal void After(float dt)
        {
            Water.Crowded=Load>=128;
            Water.NextStride=Load>=BatchAt ? 2 : 1;
            int n=moving.Count;
            for (int i=0;i<n;i++)
            {
                var p=moving[i];
                if (p.Removed) continue;
                // Waking contacts still get full recovery. A sleeping wet
                // object continues to occupy the same pool on every step.
                if (p.Dormant && p.Body.IsSleeping())
                {
                    if (p.InWater || p.Submerged>0) Water.Enqueue(p,true);
                    continue;
                }
                // A fast thin body or a newly raised bed can cross the back of a triangle
                // in one step. Recover only a centre already behind the surface.
                Vector3 centre=p.Body.worldCenterOfMass;
                if (!Basin.Contains(centre.x,centre.z) && centre.y< -115)
                {
                    DepartedMass+=p.Mass;
                    Remove(p);
                    continue;
                }
                if (p.Kind==PieceKind.Tree) TreeLoads.ResistSpin(p,dt);
                Recover(p,centre);
                Water.Enqueue(p,true,advance:true);
            }
            world.Costs?.Mark(Stage.HullPose);
            Water.MeasureAll(world.Pieces,world.Costs,dt);
            world.Costs?.Mark(Stage.WetFace);
            for (int i=0;i<n;i++)
            {
                var p=moving[i];
                if (!p.Removed && (Load>=160 || p.CoarseContact || p.Reduced)) Settle(p,dt>SimulationClock.StepSeconds ? 2 : 1);
            }
            world.Costs?.Mark(Stage.Rest);
            Water.Publish();
            world.Costs?.Mark(Stage.Displacement);
            for (int i=0;i<impacts.Count;i++) Resolve(impacts[i]);
            impacts.Clear();
            // Resolving a hit can free a previously embedded stump or create a
            // new piece after the regular recovery pass has already ended.
            for (int i=n;i<moving.Count;i++)
            {
                var p=moving[i];
                if (p.Mobile) Recover(p,p.Body.worldCenterOfMass);
            }
        }
    }
}
