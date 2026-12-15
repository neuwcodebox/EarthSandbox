using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    /// <summary>Physical cuts operate on the closed solid, never on a view-dependent triangle or effect.</summary>
    public sealed class Fracture
    {
        readonly Experiment world;
        readonly Collider[] contacts=new Collider[256];
        readonly HashSet<int> visited=new HashSet<int>();
        readonly Queue<Intervention> cuts=new Queue<Intervention>();
        // Uncut trunks share a single unit taper. A storm can snap hundreds of
        // them at similar heights. Each pair belongs to this generation.
        readonly Dictionary<Vector3Int,(ShapeLibrary.Shape lower,Bounds lo,ShapeLibrary.Shape upper,Bounds hi)> stems=new();
        long budgetTick=-1;
        int breaks;

        public int Pending => cuts.Count;
        public Fracture(Experiment world) => this.world=world;

        static Vector3 Grain(Piece p)
        {
            if (p.Kind==PieceKind.Tree || p.Kind==PieceKind.Log || p.Kind==PieceKind.Post || p.Kind==PieceKind.Stump)
                return Vector3.up;
            Vector3 s=p.Size;
            return s.x>=s.y && s.x>=s.z ? Vector3.right : s.z>s.y ? Vector3.forward : Vector3.up;
        }

        // X = position + R S x. A normal in x has to be S R^T n, not just R^T n.
        public static Plane Section(Piece p,Vector3 at,Vector3 direction)
        {
            Vector3 grain=Grain(p);
            Vector3 local=Quaternion.Inverse(p.Rotation)*direction;
            if (local.sqrMagnitude<.0001f) local=grain;
            else if (p.Wood || p.Support==Fixing.Fixed)
            {
                if (Vector3.Dot(local,grain)<0) local=-local;
                local=Vector3.RotateTowards(grain,local.normalized,.58f,1);
            }
            var n=Vector3.Scale(p.Size,local).normalized;
            float min=float.PositiveInfinity,max=float.NegativeInfinity;
            foreach (var v in p.Shape.Hull)
            {
                float s=Vector3.Dot(n,v);
                min=Mathf.Min(min,s);
                max=Mathf.Max(max,s);
            }
            float d=Vector3.Dot(n,p.Node.InverseTransformPoint(at));
            // A click on a cap still leaves a handleable piece.
            float inset=(max-min)*(p.Kind==PieceKind.Tree ? .045f : p.Kind==PieceKind.Glass ? .022f : .089f);
            return new Plane(n,-Mathf.Clamp(d,min+inset,max-inset));
        }

        public void Stroke(Intervention a)
        {
            visited.Clear();
            if (a.Target>=0)
            {
                visited.Add(a.Target);
                cuts.Enqueue(a);
            }
            if (a.Path==null) return;
            Vector3 start=a.Point;
            foreach (var end in a.Path)
            {
                Vector3 segment=end-start;
                float d2=segment.sqrMagnitude;
                if (d2<.0001f) continue;
                int n=world.Physics.OverlapCapsule(start,end,a.Radius,contacts,Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore);
                for (int j=0;j<n;j++)
                {
                    Piece p=world.Pieces.Find(contacts[j]);
                    if (p==null || !visited.Add(p.Id)) continue;
                    var b=a;
                    b.Target=p.Id;
                    b.Path=null;
                    b.Point=Vector3.Lerp(start,end,Vector3.Dot(p.Position-start,segment)/d2);
                    b.Point=p.Collider.ClosestPoint(b.Point);
                    cuts.Enqueue(b);
                }
                start=end;
            }
        }

        public void Cancel() => cuts.Clear();

        bool Divide(Piece part,bool torn,ref Plane plane,out ShapeLibrary.Shape lower,out Bounds lo,
            out ShapeLibrary.Shape upper,out Bounds hi)
        {
            // Preserve the actual plane of a tool, a second cut or an isolated break.
            // In a large collapse share the geometry, not the motion, of similar stems.
            if (!torn || part.Kind!=PieceKind.Tree || part.Fragment || part.Support!=Fixing.Rooted ||
                world.Dynamics.Load<108 || plane.normal.y<.99f)
                return ShapeLibrary.Split(part.Shape,plane.normal,-plane.distance,torn,out lower,out lo,out upper,out hi);

            var n=plane.normal/plane.normal.y;
            var key=new Vector3Int(Mathf.RoundToInt(n.x*64),Mathf.RoundToInt(-plane.distance/plane.normal.y*128),
                Mathf.RoundToInt(n.z*64));
            n=new Vector3(key.x/64f,1,key.z/64f);
            plane=new Plane(n.normalized,-key.y/(128*n.magnitude));
            if (stems.TryGetValue(key,out var pair))
            {
                (lower,lo,upper,hi)=pair;
                return true;
            }
            if (!ShapeLibrary.Split(part.Shape,plane.normal,-plane.distance,true,out lower,out lo,out upper,out hi))
                return false;
            upper.SnappedStem=true;
            stems.Add(key,(lower,lo,upper,hi));
            return true;
        }

        public void Step()
        {
            // Deliver a long stroke in order without cooking hundreds of colliders in one frame.
            for (int i=0;i<6 && cuts.Count>0;i++)
            {
                var a=cuts.Dequeue();
                Split(world.Pieces[a.Target],a.Point,a.Direction,default,0);
            }
        }

        public bool Split(Piece p,Vector3 at,Vector3 normal,Vector3 drive,float energy)
        {
            if (p==null || p.Removed || p.Mass<.04f) return false;
            bool torn=energy>0;
            if (budgetTick!=world.Tick) { budgetTick=world.Tick; breaks=0; }
            if (torn)
            {
                // Under a debris shower retain the existing bodies and their damage.
                // Spend new collision hulls on first failures, not on splintering splinters.
                int load=world.Dynamics.Load;
                if (p.Bough || p.Mass<.6f || p.Splits>=(p.Kind==PieceKind.Glass ? 3 : 2)) return false;
                if (breaks>=(load<108 ? 7 : load<236 ? 3 : 1)) return false;
                if (load>=108 && p.Splits>0) return false;
                if (load>=236 && !p.Attached && p.Kind!=PieceKind.Ice) return false;
            }
            long start=world.Costs?.Sample()??0;
            Plane plane=Section(p,at,normal);
            if (!Divide(p,torn,ref plane,
                out var lower,out var lo,out var upper,out var hi)) return false;
            breaks++;
            bool rooted=p.Support==Fixing.Rooted;
            Vector3 offset=p.Position;
            Quaternion r=p.Rotation;
            var velocity=p.Mobile ? p.Body.linearVelocity : Vector3.zero;
            var angular=p.Mobile ? p.Body.angularVelocity : Vector3.zero;
            var com=p.Node.TransformPoint(p.Shape.Centroid);
            Vector3 outward=r*new Vector3(plane.normal.x/p.Size.x,plane.normal.y/p.Size.y,plane.normal.z/p.Size.z).normalized;
            float opening=torn ? Mathf.Min(1.5f,Mathf.Sqrt(energy/p.Mass)*.078f) : 0;
            var shove=!p.Mobile && torn ? Vector3.ClampMagnitude(drive,Mathf.Min(7,Mathf.Sqrt(energy/p.Mass)*.27f)) : default;
            float scale=Mathf.Pow(p.Volume,.333333f);
            var surface=at-outward*plane.GetDistanceToPoint(p.Node.InverseTransformPoint(at))
                /new Vector3(plane.normal.x/p.Size.x,plane.normal.y/p.Size.y,plane.normal.z/p.Size.z).magnitude;
            bool pane=torn && p.Kind==PieceKind.Glass;
            if (pane && p.PaneCrack.z==0) MarkGlass(p,surface,1);
            world.Dynamics.Remove(p);
            Piece Part(ShapeLibrary.Shape shape,Bounds box,bool upperSide)
            {
                Vector3 shift=Vector3.Scale(p.Size,box.center);
                Vector3 size=Vector3.Scale(p.Size,box.size);
                Fixing fixing=upperSide ? Fixing.Free : rooted ? Fixing.Rooted :
                    p.Support==Fixing.Fixed && plane.normal.y>.5f ? Fixing.Fixed : Fixing.Free;
                var kind=p.Kind;
                float mid=(p.TextureOffset.y+shift.y)/p.InitialSize.y+.5f;
                float span=size.y*.5f/p.InitialSize.y;
                Vector2 crown=new Vector2(Mathf.Max(p.Crown.x,mid-span),Mathf.Min(p.Crown.y,mid+span));
                if (kind==PieceKind.Tree || kind==PieceKind.Stump)
                {
                    if (fixing==Fixing.Rooted) kind=PieceKind.Stump;
                    else kind=crown.y>.22f ? PieceKind.Tree : PieceKind.Log;
                }
                Piece child=world.Pieces.Add(kind,offset+r*shift,size,r,fixing,p.Variant,geometry:shape);
                child.Splits=p.Splits+1;
                child.Finish=p.Finish;
                child.GrainId=p.GrainId;
                child.Formation=p.Formation;
                child.Damp=p.Damp;
                child.PaneCrack=p.PaneCrack;
                child.BrokenBoughs=p.BrokenBoughs;
                child.Bough=p.Bough && upperSide;
                child.Uprooted=p.Uprooted && !upperSide;
                if (child.Uprooted) RootPlate.Attach(child,world.Shapes);
                child.ParentId=p.Id;
                if (fixing==Fixing.Rooted) child.RootLift=child.RootTarget=p.RootLift;
                child.InitialSize=p.InitialSize;
                child.TextureOffset=p.TextureOffset+shift;
                child.Crown=crown;
                child.Heat=p.Heat;
                if (p.Heated) world.Thermal.Inherit(p,child);
                child.Damage=Mathf.Min(.5f,p.Damage*.34f);
                child.LastEntry=p.LastEntry;
                child.BrokenAt=world.Tick;
                if (child.Bough || crown.y>.22f && crown.y>crown.x) world.Forest.Register(child);
                if (fixing==Fixing.Free)
                {
                    Vector3 atMass=child.Node.TransformPoint(shape.Centroid);
                    float separation=(upperSide ? 1 : -1)*opening*(1-child.Mass/p.Mass);
                    var v=velocity+Vector3.Cross(angular,atMass-com)+shove+outward*separation;
                    world.Dynamics.Release(child,v,angular);
                    world.Dynamics.Water.CheckInitialContact(child);
                }
                world.Pieces.Redraw(child);
                return child;
            }
            Piece first=Part(lower,lo,false);
            Piece second=Part(upper,hi,true);
            world.Costs?.Add(Stage.Split,start);
            if (p.Kind==PieceKind.Ice) world.Thermal.IceSplit();
            if (pane && p.Splits==0)
            {
                // Fan out on both sides. The two secondary cracks turn according
                // to the local strike, while retaining the original contact point.
                var axis=r*Vector3.forward;
                float skew=21*Mathf.Sin(p.PaneCrack.x*9+p.PaneCrack.y*4+p.GrainId*.81f);
                Split(first,surface,Quaternion.AngleAxis(78+skew,axis)*outward,drive,energy*.25f);
                Split(second,surface,Quaternion.AngleAxis(122+skew,axis)*outward,drive,energy*.31f);
            }
            else if (pane && p.Splits==1 && p.BrokenAt==world.Tick && energy>p.Mass*2.6f)
            {
                // A transverse break arrests the long radial split. Prefer a
                // broad sector so the generated solid stays useful in play.
                var sector=first.Mass>second.Mass ? first : second;
                var radial=sector.Node.TransformPoint(sector.Shape.Centroid)-surface;
                var face=r*Vector3.forward;
                radial=Vector3.ProjectOnPlane(radial,face);
                float reach=Mathf.Clamp(.28f+.035f*Mathf.Sqrt(energy/p.Mass),.28f,.78f);
                var cross=radial+.31f*Vector3.Cross(face,radial);
                if (radial.sqrMagnitude>.0144f)
                    Split(sector,surface+radial*reach,cross,drive,energy*.13f);
            }
            if (torn && p.Kind==PieceKind.Metal && p.Splits==0 && first.Mobile && second.Mobile)
                Fold(first,second,surface,drive,r*Grain(p));
            world.Events.Add(Occurrence.Break,surface,torn ? drive : outward*1.7f,
                scale*.45f,Mathf.Max(energy,p.Mass*3.5f),p.Id,outward);
            return true;
        }

        // Steel can remain connected across a crease. A second severe load tears the hinge.
        static void Fold(Piece a,Piece b,Vector3 at,Vector3 drive,Vector3 grain)
        {
            Vector3 axis=Vector3.Cross(grain,drive).normalized;
            if (axis.sqrMagnitude<.5f) axis=a.Node.forward;
            var joint=a.Node.gameObject.AddComponent<HingeJoint>();
            joint.connectedBody=b.Body;
            joint.autoConfigureConnectedAnchor=false;
            joint.anchor=a.Node.InverseTransformPoint(at);
            joint.connectedAnchor=b.Node.InverseTransformPoint(at);
            joint.axis=a.Node.InverseTransformDirection(axis);
            joint.limits=new JointLimits { min=-68,max=68,bounciness=.012f };
            joint.useLimits=true;
            joint.breakForce=(a.Mass+b.Mass)*550;
            joint.breakTorque=(a.Mass+b.Mass)*157;
            joint.enablePreprocessing=false;
            a.Crease=joint;
            b.Crease=joint;
        }

        static void MarkGlass(Piece p,Vector3 hit,float severity)
        {
            Vector3 local=Quaternion.Inverse(p.Rotation)*(hit-p.Position)+p.TextureOffset;
            p.PaneCrack=new Vector3(local.x,local.y,Mathf.Clamp01(severity));
        }

        public bool Impact(Piece p,Vector3 hit,Vector3 velocity,Vector3 normal,float energy)
        {
            if (p==null || p.Removed || world.Tick-p.BrokenAt<7 || p.Kind==PieceKind.Shingle) return false;
            float strength=p.Kind switch
            {
                PieceKind.Glass=>3.8f, PieceKind.Ice=>8, PieceKind.Board=>21,
                PieceKind.Log or PieceKind.Stump or PieceKind.Tree=>73, PieceKind.Post=>57,
                PieceKind.Beam=>42, PieceKind.Concrete=>96, PieceKind.Clod=>14,
                PieceKind.Metal=>194, _=>179
            };
            float shock=energy/Mathf.Max(.2f,p.Mass);
            float stress=shock/strength/Mathf.Max(.08f,1-.88f*p.Char);
            if (stress<.11f) return false;
            p.Damage=Mathf.Min(1.5f,p.Damage+stress);
            if (p.Kind==PieceKind.Glass)
            {
                // Keep an existing chip through a light second tap. A failure
                // of the intact panel starts the primary split at the new hit.
                if (p.PaneCrack.z==0 || !p.Fragment && (stress>p.PaneCrack.z || p.Damage>=1))
                    MarkGlass(p,hit,p.Damage);
            }
            if (p.Attached) world.Dynamics.Supports.Invalidate();
            world.Pieces.Redraw(p);
            if (p.Damage<1) return false;
            Vector3 dir=Vector3.Cross(normal,Quaternion.Euler(11,p.Id*61%180,7)*Vector3.right);
            if (p.Wood || p.Kind==PieceKind.Metal) dir=p.Rotation*Grain(p)+dir*.37f;
            if (p.Kind==PieceKind.Glass) dir=p.Rotation*new Vector3(1,.41f+(p.Id%5)*.2f,0);
            return Split(p,hit,dir.normalized,velocity,energy);
        }
    }
}
