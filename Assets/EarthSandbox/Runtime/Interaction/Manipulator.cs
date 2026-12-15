using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EarthSandbox
{
    public sealed class ToolSettings
    {
        public readonly string Name, Unit;
        public readonly float Min, Max, PowerMin, PowerMax;
        public float Radius, Power, Seconds, Tilt, Yaw, Speed, Burial;
        public bool NormalFault;
        public int FixedVariant=-1, Count=1;

        public ToolSettings(string name,float size=1,float min=.5f,float max=24,float power=1,
            float low=.25f,float high=12,string unit="m",float time=1)
        {
            Name=name;
            Radius=size;
            Min=min;
            Max=max;
            Power=power;
            PowerMin=low;
            PowerMax=high;
            Unit=unit;
            Seconds=time;
        }

        public static ToolSettings[] Palette() => new[]
        {
            new ToolSettings("관찰"),
            new ToolSettings("손",1,.3f,5,1,.12f,16,"배"),
            new ToolSettings("바위",.91f,.06f,12,5,.05f,160),
            new ToolSettings("통나무",1.8f,.48f,16,5,.05f,160) { Tilt=74 },
            new ToolSettings("깎기",3.1f,.48f,112,3.8f,.12f,70),
            new ToolSettings("쌓기",2.8f,.48f,112,2.6f,.12f,85),
            new ToolSettings("자르기",.66f,.13f,15),
            new ToolSettings("물 붓기",3.2f,.8f,132,18,.1f,18000,"m³/s",4),
            new ToolSettings("돌풍",23,3,480,18,1,115,"m/s",7),
            new ToolSettings("비",31,4,550,.9f,.05f,24,"배",16),
            new ToolSettings("가열",2.5f,.4f,90,1,.065f,12,"배",4),
            new ToolSettings("냉각",2.5f,.4f,90,1,.065f,12,"배",5),
            new ToolSettings("지진",16,3,175,1.34f,.05f,18,"m",.61f),
            new ToolSettings("천체",2,.13f,100,13,3,65,"km/s",1) { Tilt=53 },
            new ToolSettings("폭발",42,1,Bursts.MaxSize,0,-30,180),
            new ToolSettings("해일",280,42,900,13,.5f,45,"m",13) { Count=3,Yaw=-1 },
            new ToolSettings("산사태",29,4,84,8,.5f,26,"m",4),
            new ToolSettings("회오리",33,6,140,79,10,155,"m/s",23),
            new ToolSettings("화산",7,2,24,48,1,320,"m³/s",35) { Tilt=85 }
        };
    }

    public readonly struct AimPoint
    {
        public readonly bool Valid, Water;
        public readonly Vector3 Point, Normal;
        public readonly Piece Part;
        public AimPoint(Vector3 p, Vector3 n, Piece piece, bool wet)
        {
            Point=p;
            Normal=n;
            Part=piece;
            Water=wet;
            Valid=Basin.Contains(p.x,p.z);
        }
    }

    public sealed class Manipulator : IDisposable
    {
        readonly SandboxGame game;
        readonly RaycastHit[] hits = new RaycastHit[64];
        readonly List<Vector3> path = new List<Vector3>();
        readonly Preview preview;
        readonly ToolSettings[] options=ToolSettings.Palette();
        public Tool Current { get; private set; }
        public ToolSettings Settings => options[(int)Current];
        public ToolSettings For(Tool tool) => options[(int)tool];
        public AimPoint Hover { get; private set; }
        public AimPoint Selection { get; private set; }
        public bool Dragging { get; private set; }
        public bool Hidden { get; set; }
        public Intervention Proposed { get; private set; }
        internal Surge Route { get; private set; }
        public Vector3 Focus => Selection.Part is { Removed:false } part ? part.Position : Selection.Point;
        AimPoint anchor;
        Vector3 localGrip;
        float depth;

        public Manipulator(SandboxGame game)
        {
            this.game=game;
            preview = new Preview(game.Eye.Lens);
        }

        public void Reset()
        {
            Cancel();
            Hover=Selection=default;
        }

        public void Select(Tool tool)
        {
            Cancel();
            Current=tool;
        }

        public void Cancel()
        {
            if (Dragging && Current==Tool.Hand) game.World.Actions.LetGo();
            Dragging=false;
            path.Clear();
            anchor=default;
            preview.Clear();
        }

        public int PlacementVariant => Settings.FixedVariant>=0 ? Settings.FixedVariant : game.World.Actions.NextVariant;

        public void ToggleShape()
        {
            if (Current!=Tool.Stone) return;
            Settings.FixedVariant=Settings.FixedVariant>=0 ? -1 : game.World.Actions.NextVariant;
        }

        public void Deselect() => Selection=default;
        public void Dispose() => preview.Dispose();

        public AimPoint Trace(Ray ray,bool belowSurface=false)
        {
            var w=game.World;
            bool terrainView=game.View.Layer>=6;
            if (terrainView && Current is Tool.Inspect or Tool.Dig or Tool.Raise or Tool.Quake or Tool.Slide)
            {
                if (!w.Physics.Raycast(ray.origin,ray.direction,out var bed,game.Eye.Lens.farClipPlane,
                    1<<Landscape.BedLayer,QueryTriggerInteraction.Ignore)) return default;
                return new AimPoint(bed.point,bed.normal,null,false);
            }
            int n=w.Physics.Raycast(ray.origin,ray.direction,hits,game.Eye.Lens.farClipPlane,
                Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            float first=game.Eye.Lens.farClipPlane;
            AimPoint result=default;
            for (int i=0;i<n;++i)
            {
                var hit=hits[i];
                if (hit.distance>=first || !Basin.Contains(hit.point.x,hit.point.z)) continue;
                Piece piece=w.Pieces.Find(hit.collider);
                if (terrainView && piece?.Support==Fixing.Rooted) continue;
                if (w.Motion.Back>0 && piece!=null && piece.Shifted) continue;
                first=hit.distance;
                result=new AimPoint(hit.point,hit.normal,piece,false);
            }
            if (w.Motion.Pick(ray,first,out var picked))
            {
                first=picked.distance;
                result=new AimPoint(picked.point,picked.normal,w.Pieces.Find(picked.collider),false);
            }
            if (Current==Tool.Dig || Current==Tool.Raise || Current==Tool.Quake || Current==Tool.Slide)
            {
                if (!result.Valid) return default;
                Vector3 p=result.Point;
                p.y=w.Basin.Height(p.x,p.z);
                return new AimPoint(p,w.Basin.Normal(p.x,p.z),null,false);
            }
            if (Current==Tool.Hand || Current==Tool.Cut || belowSurface || game.View.Submerged) return result;

            var box=new Bounds(new Vector3(0,45,0),new Vector3(Basin.Span,265,Basin.Span));
            if (!box.IntersectRay(ray,out float entry)) return result;
            float stop=Mathf.Min(first,entry+Basin.Span*1.5f);
            for (float d=entry;d<stop;d+=.6f)
            {
                Vector3 p=ray.GetPoint(d);
                if (!Basin.Contains(p.x,p.z)) continue;
                var c=w.Surface.Sample(w.Basin,p);
                if (!c.HasSurface || p.y>c.Level) continue;
                float a=Mathf.Max(0,d-.65f),b=d;
                for (int j=0;j<9;++j)
                {
                    float m=(a+b)*.5f;
                    var q=ray.GetPoint(m);
                    var s=w.Surface.Sample(w.Basin,q);
                    if (s.HasSurface && q.y<=s.Level) b=m;
                    else a=m;
                }
                return new AimPoint(ray.GetPoint(b),Vector3.up,null,true);
            }
            return result;
        }

        public void Read(bool blocked)
        {
            var mouse=Mouse.current;
            var key=Keyboard.current;
            if (mouse==null || key==null)
            {
                if (Dragging) Cancel();
                return;
            }
            if (key.escapeKey.wasPressedThisFrame)
            {
                if (Dragging) Cancel();
                else if (game.World.Actions.Pending!=0) game.World.Actions.CancelPending();
                else { Select(Tool.Inspect); Deselect(); }
                return;
            }
            if (!blocked)
            {
                for (int i=0;i<9;++i)
                    if (key[(Key)((int)Key.Digit1+i)].wasPressedThisFrame) Select((Tool)i);
                if (key.digit0Key.wasPressedThisFrame) Select(Tool.Rain);
                float wheel=mouse.scroll.ReadValue().y;
                if (wheel!=0)
                {
                    float factor=wheel>0 ? 1.12f : 1/1.12f;
                    var s=Settings;
                    if (key.altKey.isPressed) game.Eye.Lens.fieldOfView=Mathf.Clamp(game.Eye.Lens.fieldOfView/factor,16,95);
                    else if (Current==Tool.Hand && Dragging) depth=Mathf.Clamp(depth*factor,.6f,540);
                    else if (Current==Tool.Blast)
                    {
                        float step=wheel>0 ? 1 : -1;
                        if (key.shiftKey.isPressed) s.Power=Mathf.Clamp(s.Power+step,s.PowerMin,s.PowerMax);
                        else s.Radius=Mathf.Clamp(s.Radius+step,s.Min,s.Max);
                    }
                    else if (key.shiftKey.isPressed) s.Power=Mathf.Clamp(s.Power*factor,s.PowerMin,s.PowerMax);
                    else s.Radius=Mathf.Clamp(s.Radius*factor,s.Min,s.Max);
                }
            }
            var ray=game.Eye.Lens.ScreenPointToRay(mouse.position.ReadValue());
            Handle(ray,blocked || mouse.rightButton.isPressed,mouse.leftButton.wasPressedThisFrame,
                mouse.leftButton.wasReleasedThisFrame,key.altKey.isPressed);
        }

        /// <summary>The hand follows a held pointer. Other tools commit a draft on release.</summary>
        public void Handle(Ray ray,bool blocked,bool down,bool up,bool belowSurface=false)
        {
            preview.Clear();
            if (blocked)
            {
                Hover=default;
                if (up || Dragging) Cancel();
                return;
            }
            if (Current!=Tool.Hand || !Dragging || down) Hover=Trace(ray,belowSurface);
            if (down && Hover.Valid)
            {
                if (Current==Tool.Hand && Hover.Part==null) return;
                anchor=Hover;
                if (Current==Tool.Hand && anchor.Part!=null)
                    localGrip=anchor.Part.Node.InverseTransformPoint(anchor.Point);
                Dragging=true;
                Vector3 contact=anchor.Part?.DrawPoint(anchor.Point,game.World.Motion.Back) ?? anchor.Point;
                depth=Vector3.Distance(ray.origin,contact);
                path.Clear();
            }
            if (Dragging && Current==Tool.Cut && anchor.Part!=null)
            {
                // Bridge gaps along the contact face. An edge-on face has an ill-conditioned
                // intersection, so only then use a plane facing the eye.
                Vector3 normal=Mathf.Abs(Vector3.Dot(anchor.Normal,ray.direction))>.23f ?
                    anchor.Normal : game.Eye.Lens.transform.forward;
                var cut=new Plane(normal,anchor.Point);
                if (cut.Raycast(ray,out float t))
                    Hover=new AimPoint(ray.GetPoint(t),anchor.Normal,anchor.Part,false);
            }
            if (Dragging && Current==Tool.Hand && anchor.Part!=null)
            {
                // The pointer stays at the chosen depth while the grip follows the body.
                var part=anchor.Part;
                if (part.Removed || !part.Node) { Cancel(); return; }
                anchor=new AimPoint(part.Node.TransformPoint(localGrip),anchor.Normal,part,false);
                if (!anchor.Valid) { Cancel(); return; }
                Hover=new AimPoint(ray.GetPoint(depth),Vector3.up,part,false);
            }
            if (!Hover.Valid)
            {
                if (up || Dragging && Current==Tool.Hand) Cancel();
                return;
            }
            if (Dragging && (Current==Tool.Dig || Current==Tool.Raise || Current==Tool.Cut))
            {
                Vector3 previous=path.Count>0 ? path[path.Count-1] : anchor.Point;
                float spacing=Mathf.Max(.16f,Settings.Radius*.14f);
                if ((previous-Hover.Point).sqrMagnitude>=spacing*spacing || up && previous!=Hover.Point)
                    path.Add(Hover.Point);
            }
            Proposed=Propose();
            if (Current==Tool.Tsunami) Route=Surge.Plan(game.World.Basin,Proposed);
            if (!Hidden && Current!=Tool.Inspect && !(Dragging && Current==Tool.Hand))
            {
                var guide=Dragging && Settings.Speed>0 && (Current==Tool.Stone || Current==Tool.Log) ? anchor : Hover;
                preview.Show(game.World,Proposed,guide,Dragging,path,Route);
            }
            if (!Dragging) return;
            if (Current==Tool.Hand)
            {
                if (up || !Proposed.Valid) { Cancel(); return; }
                // Don't detach a support on a click, even if a step happens
                // before release. A free body can be caught in mid-flight.
                if (anchor.Part.Mobile || (Hover.Point-anchor.Point).sqrMagnitude>=.0005f*.0005f)
                {
                    game.World.Actions.Hold(Proposed,localGrip);
                    Selection=anchor;
                }
                else game.World.Actions.LetGo();
                return;
            }
            if (!up) return;
            if (Current==Tool.Inspect) Selection=Hover;
            else if (Proposed.Valid && (Current!=Tool.Cut || Proposed.Target>=0 || Proposed.Path!=null))
            {
                game.World.Actions.Submit(Proposed);
                if (anchor.Part!=null) Selection=anchor;
            }
            Cancel();
        }

        // Draw once the physics steps and slow-motion interpolation have
        // finished, so the tether starts on this frame's visible surface.
        internal void DrawGrip()
        {
            if (Current!=Tool.Hand || !Dragging) return;
            var part=anchor.Part;
            if (part.Removed || !part.Node) { Cancel(); return; }
            var hand=Proposed;
            hand.Point=part.Node.TransformPoint(localGrip);
            Proposed=hand;
            if (!Hidden) preview.Show(game.World,hand,Hover,true,path);
        }

        Intervention Propose()
        {
            var s=Settings;
            AimPoint origin=Dragging ? anchor : Hover;
            var a=new Intervention(Current,origin.Point,s.Radius,s.Power)
            {
                Target=origin.Part?.Id ?? -1, Duration=s.Seconds, Rotation=Quaternion.Euler(0,s.Yaw,s.Tilt)
            };
            Vector3 dir=Hover.Point-origin.Point;
            dir.y=0;
            if (dir.magnitude < .11f) dir=Quaternion.Euler(0,s.Yaw,0)*Vector3.right;
            switch (Current)
            {
                case Tool.Tsunami:
                    a.Count=s.Count;
                    if (Dragging && dir.sqrMagnitude>1)
                        a.Direction=dir.normalized;
                    else if (s.Yaw>=0)
                        a.Direction=Quaternion.Euler(0,-s.Yaw,0)*Vector3.right;
                    break;
                case Tool.Eruption:
                    a.Direction=Vector3.up*s.Tilt;
                    break;
                case Tool.Tornado:
                    if (Dragging && dir.sqrMagnitude>1) a.Direction=Vector3.ClampMagnitude(dir,40*a.Duration);
                    break;
                case Tool.Hand:
                    a.Direction=Hover.Point;
                    break;
                case Tool.Dig:
                case Tool.Raise:
                case Tool.Cut:
                    if (path.Count>0)
                    {
                        a.Path=path.ToArray();
                        if (Current==Tool.Cut && (path[^1]-a.Point).sqrMagnitude>.01f)
                            a.Direction=Vector3.Cross(path[^1]-a.Point,game.Eye.Lens.transform.forward).normalized;
                    }
                    break;
                case Tool.Log:
                case Tool.Stone:
                    a.Variant=PlacementVariant;
                    var shape=game.View.Shapes.For(Current==Tool.Log ? PieceKind.Log : PieceKind.Rock,a.Variant);
                    float bottom=0;
                    foreach (var v in shape.Hull) bottom=Mathf.Min(bottom,(a.Rotation*Vector3.Scale(a.Size,v)).y);
                    // At rest the pointer can still be used to refine the placement.
                    // With a starting velocity, a drag changes only its heading.
                    if (s.Speed>0) a.Direction=dir.normalized*s.Speed;
                    a.Point=(s.Speed>0 ? origin.Point : Hover.Point)+Vector3.up*(s.Power-bottom);
                    break;
                case Tool.Pour:
                    a.Radius=a.PourRadius;
                    a.Direction=Dragging ? Vector3.ClampMagnitude(Vector3.ProjectOnPlane(Hover.Point-origin.Point,Vector3.up),24) : Vector3.zero;
                    break;
                case Tool.Quake:
                    a.Burial=s.Burial;
                    a.NormalFault=s.NormalFault;
                    goto case Tool.Wind;
                case Tool.Wind:
                    a.Direction=dir.normalized;
                    break;
                case Tool.Blast:
                    a.Count=s.Count;
                    a.Point=s.Count>1 ? origin.Point : Hover.Point;
                    a.Target=-1;
                    a.Direction=Hover.Point-a.Point;
                    a.Direction.y=0;
                    break;
                case Tool.Entry:
                    a.Direction=Flight.Direction(dir,s.Tilt);
                    break;
                case Tool.Rain:
                case Tool.Heat:
                case Tool.Cool:
                    a.Point=Hover.Point;
                    a.Target=Hover.Part?.Id ?? -1;
                    break;
            }
            return a;
        }
    }
}
