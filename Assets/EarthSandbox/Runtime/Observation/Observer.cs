using UnityEngine;
using UnityEngine.InputSystem;

namespace EarthSandbox
{
    public enum Lookout { Overview, Cliff, Pier, Below, Pines, Outlet, Coast, Aerial, Village }
    public enum CameraMode { Free, Walk, Fixed, Follow, Entry }

    public readonly struct LensPose
    {
        public readonly Vector3 Eye, Forward;
        public readonly float Fov;

        public LensPose(Vector3 eye, Vector3 forward, float fov = 55)
        {
            Eye=eye;
            Forward=forward.normalized;
            Fov=fov;
        }
    }

    /// <summary>The lens and controls use wall time, including during a paused simulation.</summary>
    public sealed class Observer
    {
        public readonly Camera Lens;
        public Vector3 Position => Lens.transform.position;
        public CameraMode Mode { get; private set; }
        public Piece Following { get; private set; }
        Quaternion Heading => Quaternion.Euler(pitch,yaw,0);
        public LensPose Pose => new LensPose(Position, Heading*Vector3.forward, Lens.fieldOfView);
        public float ShakeScale { get; set; } = 1;
        Vector3 tilt,lastTilt,velocityTilt;
        float rumble,lastRumble;
        internal float Rumble(float back) => Mathf.Lerp(rumble,lastRumble,back);
        internal Vector3 Offset(float back) => Vector3.Lerp(tilt,lastTilt,back)*ShakeScale;

        // Sample at the physics rate, even when several ticks land in one
        // frame. Only the displayed lens moves. Navigation never integrates it.
        internal void Sense(Experiment world)
        {
            lastTilt=tilt;
            lastRumble=rumble;
            var at=Position;
            var waves=world.Waves;
            float p=0,s=0;
            if (waves.Active && Basin.Contains(at.x,at.z))
            {
                float height=Mathf.Max(0,at.y-world.Basin.Height(at.x,at.z)-2);
                float coupling=1/(1+.024f*height*height);
                p=waves.Ground.Sample(at.x,at.z)*coupling;
                s=waves.Shear.Sample(at.x,at.z)*coupling;
            }
            float energy=Mathf.Max(0,Mathf.Sqrt(p*p+s*s)-.003f);
            rumble=Mathf.Max(rumble*.86f,energy/(.21f+energy));
            var ground=new Vector3(-p*2.9f+s*.44f,s*2.1f,-s*1.7f);
            var kick=AirKick(world,world.Entry.Strikes,at)+AirKick(world,world.Entry.Blooms,at);
            var target=Vector3.ClampMagnitude(ground+kick,2.25f);
            velocityTilt=velocityTilt*.57f+(target-tilt)*.36f;
            tilt=Vector3.ClampMagnitude(tilt+velocityTilt,2.8f);
            if (tilt.sqrMagnitude+velocityTilt.sqrMagnitude<1e-9f) tilt=velocityTilt=default;
            if (rumble<.0001f) rumble=0;
        }

        Vector3 AirKick(Experiment world,System.Collections.Generic.IReadOnlyList<Signal> sources,Vector3 at)
        {
            Vector3 sum=default;
            for (int i=sources.Count-1;i>=0;i--)
            {
                var e=sources[i];
                if (e.Depth>.02f && e.At.y<e.Surface-.02f || e.Kind==Occurrence.Flash && e.Energy<1e8f) continue;
                float elapsed=world.Seconds-e.Time;
                float distance=Vector3.Distance(e.At,at);
                float age=elapsed-Travel.AirTime(e.At,at,world.Weather);
                if (age<0 || age>.42f) continue;
                var delta=Quaternion.Inverse(Heading)*(e.At-at);
                var axis=delta.normalized;
                float size=Mathf.Max(1,e.Radius);
                float level=Mathf.Clamp01((Mathf.Log10(Mathf.Max(1,e.Energy))-6)*.31f);
                float gain=level*3.2f/(1+distance/(size*6+14));
                float pulse=Mathf.Exp(-age*12)*Mathf.Cos(age*35);
                sum+=new Vector3(-.68f-.35f*axis.y,-axis.x*.75f,axis.x*.55f+axis.z*.32f)*(gain*pulse);
            }
            return sum;
        }

        internal void Present(float back) => Lens.transform.rotation=Heading*Quaternion.Euler(Offset(back));
        public float Sensitivity { get; set; } = 1;
        public float MoveScale { get; set; } = 1;
        float yaw, pitch;
        Vector3 velocity, previousTarget;
        LensPose departure;
        float orbit,flightScale;
        Vector3 approach;
        bool aligned;

        public Observer(Camera lens)
        {
            Lens = lens;
            Lens.nearClipPlane = .055f;
            Lens.farClipPlane = 18000;
            SetView(new Vector3(-14, 11, -18), Vector3.zero);
        }

        public void SetMode(CameraMode mode, Piece piece = null)
        {
            velocity = Vector3.zero;
            Following = mode == CameraMode.Follow && piece != null && !piece.Removed ? piece : null;
            Mode = mode == CameraMode.Follow && Following == null ? CameraMode.Free : mode;
            if (Mode==CameraMode.Entry)
            {
                departure=Pose;
                orbit=0;
                aligned=false;
                Lens.fieldOfView=54;
            }
            if (Following != null)
            {
                previousTarget = piece.Position;
                Aim(piece.Position - Position);
            }
        }

        public void ToggleEntry()
        {
            if (Mode==CameraMode.Entry) Restore(departure);
            else SetMode(CameraMode.Entry);
        }

        void Chase(Experiment world,in Flight body,bool display)
        {
            var velocity=body.Motion;
            Vector3 p=display ? world.Motion.Head(body) : body.Position;
            if (!aligned)
            {
                approach=new Vector3(velocity.x,0,velocity.z).normalized;
                flightScale=Mathf.Clamp(.19f+(float)body.Radius*.51f,.25f,1.85f);
                if (approach.sqrMagnitude<.1f) approach=Vector3.right;
                aligned=true;
            }
            var side=Quaternion.AngleAxis(orbit,Vector3.up)*Vector3.Cross(Vector3.up,approach);
            float floor=world.Basin.Sample(p).Level;
            float h=Mathf.Max(0,p.y-floor);
            float high=Mathf.SmoothStep(0,1,Mathf.InverseLerp(55,1940,h));
            float span=(97+high*(64+.0022f*h))*Mathf.Lerp(1,flightScale,high);
            float lookahead=Mathf.Min(.087f,Mathf.Min(41,h)/Mathf.Max(1,-velocity.y))*(1-high);
            var aim=p+velocity*lookahead;
            var offset=side*span-approach*(.26f*span)+Vector3.up*span*Mathf.Lerp(.53f,.139f,high);
            Lens.transform.position=aim+offset;
            Aim(Vector3.Lerp(aim,p,.48f)-Lens.transform.position+approach*(.105f*span)
                -Vector3.up*(.071f*span*high));
        }

        void Aim(Vector3 direction)
        {
            Vector3 dir = direction.normalized;
            yaw = Mathf.Atan2(dir.x,dir.z)*Mathf.Rad2Deg;
            pitch = -Mathf.Asin(Mathf.Clamp(dir.y,-1,1))*Mathf.Rad2Deg;
            Lens.transform.rotation = Quaternion.Euler(pitch,yaw,0);
        }

        // A one-metre target offset loses several pixels of precision on
        // the upper trajectory. Preserve the direction independently of range.
        public void Restore(LensPose pose)
        {
            SetMode(CameraMode.Free);
            tilt=lastTilt=velocityTilt=default;
            rumble=lastRumble=0;
            Lens.fieldOfView = pose.Fov;
            Lens.transform.position = pose.Eye;
            Aim(pose.Forward);
        }

        public void SetView(Vector3 eye, Vector3 target, float fov = 55)
            => Restore(new LensPose(eye,target-eye,fov));

        // Look at a selected material point in the current world. Prefer a
        // clear approach on this side of a structure or steep shoreline.
        public void Approach(Experiment world,in AimPoint point)
        {
            var b=world.Basin;
            var item=point.Part is { Removed:false } ? point.Part : null;
            var centre=item?.DrawPosition(world.Motion.Back) ?? point.Point;
            float radius=item==null ? .95f : Mathf.Clamp(item.Size.magnitude*.45f,.7f,20);
            var water=b.Sample(centre);
            bool wet=water.HasSurface && (point.Water || centre.y<=water.Level+.06f);
            if (item==null) centre.y=wet && point.Water ? water.Level : b.Height(centre.x,centre.z);
            float distance=Mathf.Clamp(4.5f+radius*(wet ? 3.25f : 3.8f),5,78);
            var look=Vector3.ProjectOnPlane(Position-centre,Vector3.up);
            look=look.sqrMagnitude<.001f ? Vector3.back : look.normalized;
            bool deep=wet && water.Depth>.6f;
            bool below=deep && b.Sample(Position).Level<=Position.y;
            Vector3 best=centre+look*distance+Vector3.up*(distance*.6f);
            Vector3 target=centre;
            float score=float.PositiveInfinity;
            for (int pass=0;pass<(below?2:1);pass++)
            {
                bool dive=below && pass==0;
                Vector3 aim=centre;
                if (dive) aim.y=Mathf.Clamp(centre.y-.269f*distance,water.Level-water.Depth+Mathf.Min(.18f*distance,.45f*water.Depth),water.Level-.22f);
                else if (wet && water.Depth>.03f) aim.y=water.Level+.045f*distance;
                else aim.y+=radius*.37f;
                for (int i=0;i<16;i++)
                {
                    int rotation=(i+1)/2*(i%2==0 ? -1 : 1);
                    var facing=Quaternion.Euler(0,rotation*22.5f,0)*look;
                    var p=aim+facing*(distance*(dive ? .82f : 1));
                    if (!Basin.Contains(p.x,p.z)) continue;
                    float bed=b.Height(p.x,p.z);
                    var local=b.Sample(p);
                    if (dive)
                    {
                        if (local.Depth<.84f) continue;
                        p.y=Mathf.Clamp(local.Level-.32f*distance,bed+.46f,local.Level-.38f);
                    }
                    else p.y=Mathf.Max(aim.y+distance*(wet ? .23f : .32f),Mathf.Max(bed+1.1f,local.Level+.83f));
                    var dir=aim-p;
                    float cost=Mathf.Abs(rotation)*.15f+Mathf.Abs(dir.normalized.y)*.7f;
                    if (world.Physics.Raycast(p,dir.normalized,out var hit,dir.magnitude*.88f) &&
                        (item==null || world.Pieces.Find(hit.collider)!=item)) cost+=5;
                    if (cost>=score) continue;
                    score=cost;
                    best=p;
                    target=aim;
                }
                if (score<5) break;
            }
            SetView(best,target,wet?58:51);
            Constrain(world);
        }

        public void AtFire(Experiment world,Vector3 root,Piece subject)
        {
            var b=world.Basin;
            var aim=root+Vector3.up*.89f;
            float best=float.NegativeInfinity;
            Vector3 position=aim-Vector3.right*6;
            // Pick an opening between trunks. This changes only the initial
            // viewpoint. The burn location and the wind have already been chosen.
            for (int j=0;j<16;j++)
            {
                float angle=(j+1)*Mathf.PI/8;
                var d=new Vector3(-Mathf.Cos(angle),0,Mathf.Sin(angle));
                var eye=root+d*6.71f;
                eye.y=Mathf.Max(b.Shape.Stage(eye.z),b.Height(eye.x,eye.z))+1.82f;
                var ray=eye-aim;
                float score=1.32f*d.z-.86f*d.x-.52f*Mathf.Abs(eye.y-root.y-1.12f);
                for (int k=2;k<9;k++)
                {
                    Vector3 p=aim+ray*(k*.105f);
                    if (b.Height(p.x,p.z)>.3f+p.y) score-=20;
                }
                var trees=world.Forest.Trees;
                for (int i=0;i<trees.Count;i++)
                {
                    var t=trees[i];
                    if (t.Removed || t==subject || !t.Attached) continue;
                    var delta=t.Origin-root;
                    float depth=Vector3.Dot(delta,d);
                    if (depth<.63f || depth>8.9f) continue;
                    float side=Mathf.Abs(delta.x*d.z-delta.z*d.x)-t.Size.x*.52f;
                    if (side<2) score-=Mathf.Max(0,1.1f-side)*4.76f;
                }
                if (score>best) { best=score; position=eye; }
            }
            SetView(position,aim,54);
        }

        public void Visit(Experiment world, Lookout spot)
        {
            var b = world.Basin;
            var lake = b.Lake;
            Vector3 eye, target;
            float fov = 55;
            switch (spot)
            {
                case Lookout.Cliff:
                    target = world.Pieces.Headstone.Position + new Vector3(10,-6,1);
                    eye = target + new Vector3(27,12,11);
                    fov = 49;
                    break;
                case Lookout.Pier:
                    target = world.Pieces.PierEnd.Position + Vector3.up*.8f;
                    eye = target + new Vector3(-14.79f,.895f,0);
                    fov = 64;
                    break;
                case Lookout.Below:
                    target = world.Pieces.PierEnd.Position + new Vector3(-6,-2.5f,0);
                    eye = world.Pieces.PierEnd.Position + new Vector3(5,0,4);
                    eye.y = Mathf.Lerp(b.Height(eye.x,eye.z),lake.y,.60f);
                    if (eye.y > lake.y-.75f)
                    {
                        eye = Vector3.Lerp(eye,lake,.5f);
                        eye.y = Mathf.Lerp(b.Height(eye.x,eye.z),lake.y,.68f);
                    }
                    fov = 70;
                    break;
                case Lookout.Pines:
                    target = world.Forest.Focal?.Position ?? b.Grove;
                    eye = target + new Vector3(-17,0,-4);
                    eye.y = Mathf.Max(b.Height(eye.x,eye.z)+2.1f,lake.y+3.2f);
                    break;
                case Lookout.Outlet:
                    target = b.Outlet;
                    var upstream = b.Upstream;
                    eye = target + upstream*11 + Vector3.up*18;
                    fov = 56;
                    break;
                case Lookout.Coast:
                    target = b.Mouth;
                    eye = target + new Vector3(13,16,-47);
                    fov = 64;
                    break;
                case Lookout.Village:
                    if (world.Settlement.Plots.Length==0)
                    {
                        target=b.Outlet;
                        eye=target+new Vector3(23,17,-21);
                        break;
                    }
                    Restore(CabinView(world,world.Settlement.Plots[0],world.Settlement.Axes[0]));
                    Constrain(world);
                    return;
                case Lookout.Overview when !b.Shape.ThroughRiver:
                    float angle=b.Shape.Phase.x;
                    target = lake*.64f;
                    eye=target+new Vector3(Mathf.Cos(angle)*161,166,Mathf.Sin(angle)*161);
                    fov=64;
                    break;
                case Lookout.Overview when b.Shape.Form==Landform.Delta:
                    target=Vector3.Lerp(b.Mouth,b.Outlet,.29f);
                    eye=b.Mouth+new Vector3(79,128,-121);
                    fov=62;
                    break;
                case Lookout.Overview when b.Shape.Form==Landform.Islands:
                    target=b.Mouth+new Vector3(39,5,-85);
                    eye=target+new Vector3(-106,83,78);
                    fov=64;
                    break;
                case Lookout.Overview when b.Shape.Form==Landform.Twins:
                    target=lake+new Vector3(.5f*(b.Shape.Radius.x+104),4,6);
                    eye=target+new Vector3(-42,138,-166);
                    fov=61;
                    break;
                case Lookout.Overview when b.Shape.Form==Landform.Caldera:
                    target=lake+new Vector3(17,11,3);
                    eye=lake+new Vector3(b.Shape.Radius.x*.77f,146,-b.Shape.Radius.y*.98f);
                    fov=69;
                    break;
                case Lookout.Overview when b.Shape.Form==Landform.Inlets:
                    target=lake+new Vector3(0,13,38);
                    eye=lake+new Vector3(-7,21,-b.Shape.Radius.y*.83f);
                    fov=60;
                    break;
                case Lookout.Aerial:
                    target = Vector3.Lerp(lake,b.Mouth,.41f);
                    eye = lake + new Vector3(-65,282,158);
                    fov = 61;
                    break;
                default:
                    eye = lake + new Vector3(b.Shape.Radius.x*.38f,12+b.Shape.Radius.y*.18f,-b.Shape.Radius.y*.86f);
                    target = lake + new Vector3(-b.Shape.Radius.x*.48f,8,3);
                    break;
            }
            if (spot != Lookout.Pier && spot != Lookout.Below)
                eye = Unobstructed(world,eye,target);
            SetView(eye,target,fov);
            Constrain(world);
        }

        // Search along the front of the landing. A clear ray to the door is
        // insufficient when a nearby crown covers the posts on either side.
        static LensPose CabinView(Experiment world,Vector3 origin,Quaternion face)
        {
            Vector3 aim=origin+face*new Vector3(0,.71f,-2.35f);
            var best=new LensPose();
            float lowest=float.MaxValue;
            var trees=world.Forest.Trees;
            for (int i=0;i<18;i++)
            {
                int row=i/6;
                float angle=(i%6) switch {0=>-30,1=>30,2=>-14,3=>14,4=>4,_=>0};
                if (row==2) angle*=.79f;
                float distance=row==0 ? 13.68f : row==1 ? 11 : 8.9f;
                var offset=Quaternion.Euler(0,-angle,0)*Vector3.back*distance;
                Vector3 eye=aim+face*offset;
                eye.y=Mathf.Max(aim.y+.63f+row*.41f,world.Basin.Height(eye.x,eye.z)+1.67f);
                float drop=eye.y-aim.y;
                float cost=row*.53f+(i%6)*.07f+Mathf.Abs(drop-.63f)*.085f;
                var axis=aim-eye;
                for (int j=-1;j<=1;j++)
                {
                    var direction=axis+face*Vector3.right*(3.1f*j);
                    if (world.Physics.Raycast(eye,direction.normalized,out var _,direction.magnitude*.79f))
                        cost+=j==0 ? 15 : 6;
                }
                if (cost>=lowest) continue;
                for (int j=0;j<trees.Count;j++)
                {
                    var tree=trees[j];
                    if (tree.Removed || tree.Support!=Fixing.Rooted) continue;
                    Vector3 d=tree.Origin-eye;
                    if (d.sqrMagnitude>400) continue;
                    float t=Mathf.Clamp01((d.x*axis.x+d.z*axis.z)/(distance*distance));
                    Vector3 local=d-axis*t;
                    float height=tree.Size.y;
                    if (local.y>height*.34f+t*1.7f || local.y< -height*.62f-t*2.7f) continue;
                    float width=Mathf.Max(.44f,height*.17f+.15f*local.y);
                    float gap=Mathf.Sqrt(local.x*local.x+local.z*local.z)-width;
                    cost+=Mathf.Max(0,.48f+t*3.68f-gap)*3;
                    if (cost>=lowest) break;
                }
                if (cost>=lowest) continue;
                best=new LensPose(eye,aim-eye,row==0 ? 48 : row==1 ? 54 : 64);
                lowest=cost;
                if (cost<.001f) break;
            }
            return best;
        }

        static Vector3 Unobstructed(Experiment world, Vector3 eye, Vector3 target)
        {
            Vector3 p = eye;
            for (int i=0;i<10;i++)
            {
                if (i > 0)
                {
                    float turn = ((i+1)/2) * (i%2==0 ? 1 : -1);
                    p = target + Quaternion.Euler(0,turn*8,0)*(eye-target) + Vector3.up*(i*1.35f);
                }
                p.y = Mathf.Max(p.y,world.Basin.Height(p.x,p.z)+1.76f);
                Vector3 view = target-p;
                float span = view.magnitude;
                bool blocked = world.Physics.Raycast(p,view.normalized,out var _,span*.83f);
                if (blocked) continue;
                foreach (var tree in world.Forest.Trees)
                {
                    if (tree.Removed) continue;
                    Vector3 c = tree.Support == Fixing.Rooted ? tree.Origin : tree.Position;
                    if ((c-p).sqrMagnitude > span*span+500) continue;
                    float t = Mathf.Clamp(Vector3.Dot(c-p,view)/(span*span),0,.78f);
                    Vector3 q = p+view*t-c;
                    if (q.y < -tree.Size.y*.30f || q.y > tree.Size.y*.57f) continue;
                    float radius = tree.Size.y * (.17f - .14f*q.y/tree.Size.y);
                    if (q.x*q.x+q.z*q.z < radius*radius)
                    {
                        blocked = true;
                        break;
                    }
                }
                if (!blocked) break;
            }
            return p;
        }

        public void Fly(Vector3 localMove, Vector2 look, float speed, float dt)
        {
            if (Mode == CameraMode.Fixed) return;
            if (Mode == CameraMode.Entry)
            {
                orbit+=look.x;
                return;
            }
            yaw += look.x;
            pitch = Mathf.Clamp(pitch - look.y, -89.9f, 89.9f);
            var rotation = Quaternion.Euler(pitch, yaw, 0);
            var vertical = localMove.y;
            localMove.y = 0;
            Vector3 movement = Mode == CameraMode.Walk ? Quaternion.Euler(0,yaw,0)*localMove :
                rotation * localMove + Vector3.up * vertical;
            velocity = Vector3.Lerp(velocity, movement.normalized * speed, 1 - Mathf.Exp(-14 * dt));
            Lens.transform.SetPositionAndRotation(Position + dt * velocity, rotation);
        }

        public void Constrain(Experiment world,bool display=false)
        {
            if (Mode==CameraMode.Entry)
            {
                if (world.Entry.Lead(out var head)) Chase(world,head,display);
                else if (world.Entry.Last.Kind==Arrival.Dispersed && world.Seconds-world.Entry.Last.Time<.11)
                    Chase(world,world.Entry.Last.Body,display);
            }
            Vector3 p = Position;
            if (Following != null)
            {
                if (Following.Removed || !Following.Node) SetMode(CameraMode.Free);
                else
                {
                    Vector3 target = display ? Following.DrawPosition(world.Motion.Back) : Following.Position;
                    p += target - previousTarget;
                    previousTarget = target;
                }
            }
            float bed = p.y>550 ? 0 : Basin.Contains(p.x,p.z) ? world.Basin.Height(p.x,p.z) :
                world.Basin.Shape.Elevation(new Unity.Mathematics.float2(p.x,p.z));
            if (Mode == CameraMode.Walk)
            {
                float floor = bed;
                if (world.Physics.Raycast(p+Vector3.up*.45f, Vector3.down, out var hit, 4f))
                    floor = Mathf.Max(floor,hit.point.y);
                p.y = floor+1.67f;
            }
            else p.y = Mathf.Max(p.y,bed+.17f);
            Lens.transform.position=p;
            Lens.nearClipPlane = Mathf.Clamp((p.y-300)*.001f,.055f,16);
            var path=world.Entry.Path;
            bool far=path.Active.Count>0 || path.WakeCount>0 && world.Seconds-path.Wake(path.WakeCount-1).B.Time<40;
            Lens.farClipPlane = Mathf.Max(far ? 465000 : 18000, p.y * 4);
        }

        public void ReadInput(float dt)
        {
            var k = Keyboard.current;
            var m = Mouse.current;
            if (k == null || m == null) return;
            var motion = new Vector3(k.dKey.ReadValue() - k.aKey.ReadValue(),
                k.eKey.ReadValue() - k.qKey.ReadValue(), k.wKey.ReadValue() - k.sKey.ReadValue());
            var delta = m.rightButton.isPressed ? m.delta.ReadValue() * (Sensitivity*.125f * Lens.fieldOfView / 55) : Vector2.zero;
            float baseSpeed = Mode == CameraMode.Walk ? 4.8f : Mathf.Max(11,Position.y*.14f);
            Fly(motion,delta,MoveScale*(k.ctrlKey.isPressed ? 1.5f : baseSpeed*(k.shiftKey.isPressed ? 12 : 5)),dt);
        }
    }
}
