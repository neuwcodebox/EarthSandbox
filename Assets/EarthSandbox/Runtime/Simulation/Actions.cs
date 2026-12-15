using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    public enum Tool
    {
        Inspect, Hand, Stone, Log, Dig, Raise, Cut, Pour, Wind, Rain, Heat, Cool, Quake, Entry, Blast, Tsunami, Slide, Tornado, Eruption
    }

    /// <summary>World-space input after picking and before a physics step. No screen or camera dependency.</summary>
    [System.Serializable]
    public struct Intervention
    {
        public Tool Tool;
        public int Variant;
        public Vector3 Point, Direction;
        public Vector3[] Path;
        public Quaternion Rotation;
        public float Radius, Strength, Duration, Burial;
        public bool NormalFault;
        public int Target, Count;
        internal float HeatTime;

        public Intervention(Tool tool,Vector3 point,float radius,float strength=1)
        {
            Tool=tool;
            Variant=-1;
            Point=point;
            Direction=Vector3.zero;
            Path=null;
            Rotation=Quaternion.identity;
            Radius=radius;
            Strength=strength;
            Duration=1;
            Burial=0;
            NormalFault=false;
            Target=-1;
            Count=1;
            HeatTime=0;
        }

        // Spread an extreme discharge over enough columns to avoid a
        // one-cell tower. Both the guide and simulation use this footprint.
        public float PourRadius => Mathf.Max(Radius,Mathf.Sqrt(Mathf.Max(0,Strength)*.12f));

        public Vector3 Size => Tool==Tool.Log ? new Vector3(.265f,2,.265f)*Radius :
            new Vector3(2,1.52f,1.75f)*Radius;

        public bool Valid
        {
            get
            {
                if (Tool==Tool.Inspect || Radius<=0 || !float.IsFinite(Strength+Radius+Duration)) return false;
                if (!Basin.Contains(Point.x,Point.z) || !float.IsFinite(Point.y+Direction.sqrMagnitude)) return false;
                if (Tool==Tool.Quake && (!float.IsFinite(Burial) || Burial<0)) return false;
                if (Tool==Tool.Blast && (Count<1 || Count>Bursts.MaxCount || Radius>Bursts.MaxSize || Strength< -30 ||
                    Strength>180 || !Basin.Contains(Point.x+Direction.x,Point.z+Direction.z))) return false;
                if (Path!=null)
                    foreach (var p in Path) if (!Basin.Contains(p.x,p.z) || !float.IsFinite(p.y)) return false;
                return true;
            }
        }
    }

    public sealed class Actions
    {
        readonly Experiment world;
        readonly Queue<Intervention> waiting = new Queue<Intervention>();
        readonly List<Intervention> running = new List<Intervention>();
        int placements,scheduled,launches,drops,trains,slides;
        public bool SeaFull => world.Sea.Slots(world.Seconds)+trains>=2;
        public bool SlideFull => world.Slides.Active+120*slides>120;
        public bool CanDrop(int count) => world.Bursts.Pending+drops+count<=Bursts.Capacity;
        public bool SkyFull => world.Entry.Path.Active.Count+world.Entry.Working+launches>=FlightPath.Capacity;
        public int NextVariant => 4+(int)((unchecked((uint)world.Basin.Shape.Options.Seed)+
            (uint)(placements+scheduled))%12);
        public IReadOnlyCollection<Intervention> Queued => waiting;
        public int Pending => waiting.Count + world.Fracture.Pending;
        public int Active => running.Count+(grip.HasValue ? 1 : 0);
        Intervention? grip;
        public Piece LastPlacement { get; private set; }
        public double WaterAdded { get; private set; }

        public Actions(Experiment world) => this.world=world;

        // One live constraint, independent of the queue of timed interventions.
        // A frame can span several physics steps, or none while paused.
        internal void Hold(Intervention action,Vector3 localPoint)
        {
            action.Point=localPoint;
            grip=action;
        }

        internal void LetGo() => grip=null;

        public bool Submit(Intervention action)
        {
            if (!action.Valid) return false;
            if (action.Tool==Tool.Tsunami)
            {
                if (SeaFull || !Surge.Plan(world.Basin,action).Active) return false;
                trains++;
            }
            if (action.Tool==Tool.Slide)
            {
                if (SlideFull) return false;
                slides++;
            }
            if (action.Tool==Tool.Blast)
            {
                if (!CanDrop(action.Count)) return false;
                drops+=action.Count;
            }
            if (action.Tool==Tool.Entry)
            {
                if (SkyFull) return false;
                launches++;
            }
            if (action.Path!=null) action.Path=(Vector3[])action.Path.Clone();
            if (action.Tool==Tool.Stone || action.Tool==Tool.Log)
            {
                if (action.Variant<0) action.Variant=NextVariant;
                scheduled++;
            }
            waiting.Enqueue(action);
            return true;
        }

        public void CancelPending()
        {
            waiting.Clear();
            scheduled=launches=drops=trains=slides=0;
            world.Fracture.Cancel();
        }
        public void StopSources()
        {
            running.Clear();
            world.Bursts.Stop();
            world.Sea.Stop();
            world.Slides.Stop();
            world.Thermal.Seal();
            world.Weather.State.TwisterTime=0;
            world.Weather.State.GustTime=0;
            world.Weather.State.ShowerTime=0;
        }

        public void Step(float dt)
        {
            while (waiting.Count>0) Apply(waiting.Dequeue());
            world.Fracture.Step();
            if (grip is Intervention hand)
            {
                var target=world.Pieces[hand.Target];
                if (target==null || target.Removed) LetGo();
                else
                {
                    world.Dynamics.Release(target);
                    Pull(hand,dt);
                }
            }
            for (int i=running.Count-1;i>=0;i--)
            {
                var a=running[i];
                float time=Mathf.Min(dt,a.Duration);
                if (a.Tool==Tool.Pour) Pour(a,time);
                else if (a.Tool==Tool.Hand) Pull(a,time);
                else if (a.Tool==Tool.Heat || a.Tool==Tool.Cool)
                {
                    Piece source=world.Pieces[a.Target];
                    Vector3 at=source!=null && !source.Removed ? source.Node.TransformPoint(a.Direction) : a.Point;
                    float rate=a.Tool==Tool.Heat ? HeatTransfer.Hot : HeatTransfer.Cold;
                    // Broad fixed heaters can visit the area once per material
                    // cycle. Preserve partial first/last doses and moving targets.
                    a.HeatTime+=time;
                    if (source!=null || a.Radius<=30 || world.Tick%Thermal.Bands==0 || a.Duration-time<=1e-6f)
                    {
                        world.Thermal.Apply(at,a.Radius,a.Strength*rate*a.HeatTime,source);
                        a.HeatTime=0;
                    }
                }
                a.Duration-=dt;
                if (a.Duration<=1e-6f) running.RemoveAt(i);
                else running[i]=a;
            }
        }

        void Apply(Intervention a)
        {
            Vector3 at=a.Point;
            var target=world.Pieces[a.Target];
            switch (a.Tool)
            {
                case Tool.Tsunami:
                    trains--;
                    world.Sea.Launch(Surge.Plan(world.Basin,a),world.Seconds);
                    break;
                case Tool.Slide:
                    slides--;
                    world.Slides.Start(world,a);
                    break;
                case Tool.Eruption:
                    world.Thermal.Erupt(a);
                    break;
                case Tool.Tornado:
                    world.Weather.Tornado(a);
                    break;
                case Tool.Stone:
                case Tool.Log:
                    placements++;
                    scheduled--;
                    var kind=a.Tool==Tool.Stone ? PieceKind.Rock : PieceKind.Log;
                    LastPlacement=world.Dynamics.Spawn(kind,at,a.Size,a.Rotation,a.Direction,
                        variant:a.Variant);
                    break;

                case Tool.Dig:
                case Tool.Raise:
                    bool dig=a.Tool==Tool.Dig;
                    var result=world.Terrain.Stroke(at,a.Path,a.Radius,dig ? -a.Strength : a.Strength);
                    if (result.Changed>0)
                        world.Events.Add(dig ? Occurrence.Excavate : Occurrence.Raise,at,Vector3.zero,a.Radius,
                            Mathf.Abs(result.Volume)*900,-1,world.Basin.Normal(at.x,at.z),0);
                    break;

                case Tool.Hand:
                    if (target==null || target.Removed) break;
                    world.Dynamics.Release(target);
                    a.Point=target.Node.InverseTransformPoint(a.Point);
                    a.Duration=Mathf.Max(a.Duration,.05f);
                    running.Add(a);
                    break;
                case Tool.Cut:
                    world.Fracture.Stroke(a);
                    break;
                case Tool.Pour:
                    running.Add(a);
                    world.Events.Add(Occurrence.Inflow,at,a.Direction,a.Radius,a.Strength);
                    break;
                case Tool.Wind:
                    world.Weather.Wind(at,a.Radius,new Vector2(a.Direction.x,a.Direction.z)*a.Strength,a.Duration);
                    world.Events.Add(Occurrence.Gust,at,a.Direction,a.Radius,a.Strength);
                    break;
                case Tool.Heat:
                case Tool.Cool:
                    if (target!=null && !target.Removed) a.Direction=target.Node.InverseTransformPoint(at);
                    running.Add(a);
                    break;
                case Tool.Blast:
                    drops-=a.Count;
                    world.Bursts.Start(a,world.Tick);
                    break;
                case Tool.Entry:
                    world.Entry.Launch(a);
                    launches--;
                    break;
                case Tool.Quake:
                    world.Waves.Slip(a);
                    break;
                case Tool.Rain:
                    world.Weather.Shower(at,a.Radius,a.Strength,a.Duration);
                    break;
            }
        }

        void Pull(Intervention action,float dt)
        {
            var p=world.Pieces[action.Target];
            if (p==null || !p.Mobile || p.Removed) return;
            var contact=p.Node.TransformPoint(action.Point);
            var aim=action.Direction-contact;
            Vector3 acceleration=aim*105-p.Body.GetPointVelocity(contact)*12+Vector3.up*9.81f;
            float cap=Mathf.Min(185,action.Strength*34000/Mathf.Sqrt(p.Mass));
            p.Body.AddForceAtPosition(Vector3.ClampMagnitude(acceleration,cap)*dt,contact,ForceMode.VelocityChange);
        }

        void Pour(Intervention a,float dt)
        {
            var water=world.Basin.Water;
            float rate=a.Strength*dt;
            float radius=Mathf.Max(.8f,a.PourRadius);
            int cx=Mathf.RoundToInt(a.Point.x), cz=Mathf.RoundToInt(a.Point.z);
            int span=Mathf.CeilToInt(radius);
            float total=0;
            for (int pass=0;pass<2;pass++)
            for (int dz=-span;dz<=span;++dz)
            for (int dx=-span;dx<=span;++dx)
            {
                int x=cx+dx, z=cz+dz;
                if (!Basin.Contains(x,z)) continue;
                float u=x-a.Point.x,v=z-a.Point.z;
                float w=Mathf.Max(0,1-(u*u+v*v)/(radius*radius));
                if (w==0) continue;
                if (pass==0) { total+=w; continue; }
                int i=Basin.Cell(x,z);
                var c=water.Cells[i];
                float depth=rate*w/total;
                float before=c.Depth;
                c.Depth+=depth;
                c.X+=a.Direction.x*depth;
                c.Z+=a.Direction.z*depth;
                water.Cells[i]=c;
                WaterAdded+=c.Depth-before;
            }
        }
    }
}
