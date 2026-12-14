using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    /// <summary>Re-evaluate the parts touched by a bed edit. A free block rests on its contact polygon.
    /// Fastened spans also resist a bending moment while a connection remains.</summary>
    public sealed class Supports
    {
        readonly Experiment world;
        readonly Dynamics movement;
        readonly List<Vector2> foot = new List<Vector2>(196);
        readonly List<Piece> frame = new List<Piece>();
        readonly List<Piece> settling=new List<Piece>();
        bool loaded;

        static readonly Vector2[] rim={
            Vector2.right, new Vector2(.707107f,.707107f), Vector2.up, new Vector2(-.707107f,.707107f),
            Vector2.left, new Vector2(-.707107f,-.707107f), Vector2.down, new Vector2(.707107f,-.707107f)
        };

        public Supports(Experiment world,Dynamics dynamics)
        {
            this.world=world;
            movement=dynamics;
            foreach (Piece p in world.Pieces.All) if (p.Support==Fixing.Supported) frame.Add(p);
        }

        /// <summary>Whether the origin lies in the support hull, allowing for the width of point contacts.</summary>
        public static bool Straddles(IReadOnlyList<Vector2> points,float skin)
        {
            if (points.Count==0) return false;
            float epsilon = skin*skin;
            for (int i=0;i<points.Count;i++)
            {
                var p=points[i];
                if (p.sqrMagnitude<=epsilon) return true;
                // An edge through the centre can only separate the hull at a limiting ray to a contact.
                bool positive=false, negative=false, opposite=false;
                float tolerance = skin*p.magnitude;
                for (int j=0;j<points.Count;j++)
                {
                    Vector2 v = points[j];
                    float cross = p.x*v.y - p.y*v.x;
                    if (cross>tolerance) positive=true;
                    else if (cross < -tolerance) negative=true;
                    else if (Vector2.Dot(p,v)<0) opposite=true;
                    if (positive && negative || opposite) break;
                }
                if (opposite) return true;
                if (!positive || !negative) return false;
            }
            return true;
        }

        // Measure loose fill relative to the substrate, which already follows
        // fault slip. Repeated publications must not ratchet a trunk upwards.
        bool Roots(Piece p)
        {
            var b=world.Basin;
            var root=p.Origin-p.Basis*Vector3.up*(p.Size.y*.5f);
            float radius=Mathf.Clamp(p.InitialSize.x*2.7f,.52f,1.65f);
            float floor=b.Height(root.x,root.z);
            float fill=Mathf.Max(0,floor-Basin.TerrainAt(b.Original,root.x,root.z));
            System.Span<float> heights=stackalloc float[8];
            float shared=0;
            for (int k=0;k<rim.Length;k++)
            {
                float x=root.x+rim[k].x*radius,z=root.z+rim[k].y*radius;
                heights[k]=b.Height(x,z);
                if (fill>.001f)
                    shared+=Mathf.Clamp(heights[k]-Basin.TerrainAt(b.Original,x,z),0,fill);
            }
            // A shallow layer packs around the collar. Broad, deep heave
            // carries the plate more readily than a pile against one side.
            float cover=.16f+radius*.15f;
            float load=.57f*fill+.43f*shared/rim.Length;
            float lift=load*load/(load+cover);
            float low=root.y-p.RootLift+lift-.34f;
            int remain=floor>=low ? 1 : 0;
            for (int k=0;k<rim.Length;k++) if (heights[k]>=low) remain++;
            p.SupportedFraction=remain/9f;
            if (remain<4) return false;

            if (Mathf.Abs(lift-p.RootTarget)>.001f)
            {
                if (p.RootLift==p.RootTarget) settling.Add(p);
                p.RootTarget=lift;
            }
            return true;
        }

        void SettleRoots(float dt)
        {
            if (settling.Count==0) return;
            float approach=1-Mathf.Exp(-dt*12);
            for (int i=settling.Count-1;i>=0;i--)
            {
                var p=settling[i];
                if (p.Attached && p.Support==Fixing.Rooted)
                {
                    float delta=p.RootTarget-p.RootLift;
                    // Limit lag when the ground falls away. A rising bed can
                    // temporarily bury more stem while the root plate catches up.
                    float lag=Mathf.Clamp(delta*(1-approach),-.11f,.34f+p.InitialSize.x*.62f);
                    if (Mathf.Abs(lag)<.002f) lag=0;
                    p.LiftBase(delta-lag);
                    p.RootLift=p.RootTarget-lag;
                    if (lag!=0) continue;
                }
                settling[i]=settling[^1];
                settling.RemoveAt(settling.Count-1);
            }
        }

        bool HasBase(Piece p)
        {
            var b=world.Basin;
            if (p.Support==Fixing.Rooted) return Roots(p);
            var size=p.Size;
            var centre=p.Position;
            if (p.Kind==PieceKind.Shingle || p.Kind==PieceKind.Clod)
            {
                float d=centre.y-b.Height(centre.x,centre.z);
                p.SupportedFraction=Mathf.Clamp01(1.2f-d/size.y);
                return d<.49f*size.y;
            }
            if (p.Kind==PieceKind.Tree || p.Kind==PieceKind.Stump || p.Support==Fixing.Fixed)
            {
                var basePoint=centre-p.Rotation*Vector3.up*(size.y*.5f);
                float radius=Mathf.Max(.13f,size.x*.48f);
                int remain=b.Height(basePoint.x,basePoint.z)>=basePoint.y-.055f ? 1 : 0;
                for (int k=0;k<rim.Length;k++)
                {
                    float h=b.Height(basePoint.x+rim[k].x*radius,basePoint.z+rim[k].y*radius);
                    if (h>=basePoint.y-.055f) remain++;
                }
                p.SupportedFraction=remain/9f;
                return remain>=4;
            }

            var pose=p.Node.localToWorldMatrix;
            Vector3 mass=pose.MultiplyPoint3x4(p.Shape.Centroid);
            foot.Clear();
            foreach (var v in p.Shape.Foot)
            {
                Vector3 at=pose.MultiplyPoint3x4(v);
                if (at.y-b.Height(at.x,at.z)>.045f) continue;
                foot.Add(new Vector2(at.x-mass.x,at.z-mass.z));
            }
            p.SupportedFraction=foot.Count/(float)Mathf.Max(1,p.Shape.Foot.Length);
            return Straddles(foot,.042f);
        }

        internal void BedChanged(GroundChanges changes)
        {
            var loose=movement.Bodies;
            for (int i=0;i<loose.Count;i++)
            {
                var p=loose[i];
                if (!p.Removed && p.Body.IsSleeping() && changes.Near(p.Position,.55f*p.Size.magnitude+.8f))
                    p.Body.WakeUp();
            }
            var nearby=world.Pieces.Anchors.Bed(world.Waves,changes);
            for (int i=0;i<nearby.Length;i++)
            {
                var p=world.Pieces[nearby[i]];
                if (!p.Attached) continue;
                if (p.Support==Fixing.Supported) { loaded=true; continue; }
                if (!HasBase(p)) movement.Release(p);
            }
        }
        public void Invalidate() => loaded=true;

        static float Sink(Piece support,Vector3 point)
        {
            if (support==null || !support.Attached || support.Position==support.Origin && support.Rotation==support.Basis) return 0;
            Vector3 local=Quaternion.Inverse(support.Basis)*(point-support.Origin);
            Vector3 at=support.Position+support.Rotation*local;
            return point.y-at.y;
        }

        // A deformed fastener cannot move an attached floor or rail through the ground.
        // Test the contact envelope before waking PhysX on a one-sided terrain mesh.
        void SetPose(Piece item,Vector3 pos,Quaternion rot,float dt)
        {
            if ((pos-item.Origin).sqrMagnitude>.0009f || Quaternion.Angle(rot,item.Basis)>.33f)
            {
                float lift=Clearance(item,pos,rot);
                if (lift>0)
                {
                    pos.y+=lift;
                    item.Damage+=Mathf.Min(lift*dt*1.2f,dt);
                    if (item.Damage>=1) { item.LeftBroken=true; item.RightBroken=true; }
                }
            }
            // Do not dirty a settled collider during an unrelated bed edit.
            if (!item.Position.Equals(pos) || !item.Rotation.Equals(rot))
                item.Node.SetPositionAndRotation(pos,rot);
        }

        public float Clearance(Piece item,Vector3 pos,Quaternion rot)
        {
            float lift=0;
            var m=Matrix4x4.TRS(pos,rot,item.Size);
            foreach (var corner in item.Shape.Hull)
            {
                Vector3 q=m.MultiplyPoint3x4(corner);
                if (!Basin.Contains(q.x,q.z)) continue;
                lift=Mathf.Max(lift,world.Basin.Height(q.x,q.z)-q.y);
            }
            // The top of a narrow embankment can be above the mass centre
            // even when every vertex at the ends of a log is clear. Intersect
            // a vertical line through the centre with the actual convex faces.
            var centre=m.MultiplyPoint3x4(item.Shape.Centroid);
            if (Basin.Contains(centre.x,centre.z))
            {
                var ray=Quaternion.Inverse(rot)*Vector3.down;
                ray=new Vector3(ray.x/item.Size.x,ray.y/item.Size.y,ray.z/item.Size.z);
                float thickness=float.MaxValue;
                foreach (var face in item.Shape.Planes)
                {
                    float along=Vector3.Dot(face.Normal,ray);
                    if (along<=0) continue;
                    float span=face.Offset-Vector3.Dot(face.Normal,item.Shape.Centroid);
                    thickness=Mathf.Min(thickness,span/along);
                }
                if (thickness<float.MaxValue)
                    lift=Mathf.Max(lift,world.Basin.Height(centre.x,centre.z)-centre.y+thickness);
            }
            return lift;
        }

        static float AbsSlope(float a,float b,float distance) => Mathf.Abs(a-b)/Mathf.Max(.1f,distance);

        public void Step(float dt)
        {
            SettleRoots(dt);
            if (!loaded) return;
            bool again=false;
            foreach (var item in frame)
            {
                if (!item.Attached) continue;
                var left=world.Pieces[item.Left];
                var right=world.Pieces[item.Right];
                bool a = left!=null && left.Attached && !item.LeftBroken;
                bool b = right!=null && right.Attached && !item.RightBroken;
                int links=(a?1:0)+(b?1:0);
                item.SupportedFraction=links/(item.Right<0 ? 1f : 2f);
                if (links==0)
                {
                    movement.Release(item);
                    again=true;
                    continue;
                }

                if (item.Right<0)
                {
                    // A rail or post attached directly to its parent follows the deformed frame.
                    var local = Quaternion.Inverse(left.Basis)*(item.Origin-left.Origin);
                    SetPose(item,left.Position+left.Rotation*local,
                        left.Rotation*Quaternion.Inverse(left.Basis)*item.Basis,dt);
                    continue;
                }

                float span=Vector3.Distance(left.Origin,right.Origin);
                var delta=right.Origin-left.Origin;
                delta.y=0;
                var axis=delta.normalized;
                float p = Mathf.Clamp01(Vector3.Dot(item.Origin-left.Origin,axis)/Mathf.Max(.04f,delta.magnitude));
                float sa=Sink(left,item.Origin), sb=Sink(right,item.Origin);
                float target=0;
                // Differential settlement can tear an intact span as well. No
                // stress is added for a rigid translation of both foundations.
                if (links==2 && AbsSlope(sa,sb,span)>.05f)
                {
                    float excess=AbsSlope(sa,sb,span)-.05f;
                    item.Damage+=dt*excess*excess*67;
                    if (item.Damage>=1)
                    {
                        Vector3 weak=sa>sb ? left.Position : right.Position;
                        var at=Vector3.Lerp(weak,item.Position,.52f);
                        at.y=item.Position.y;
                        if (!world.Fracture.Split(item,at,axis,Vector3.down*excess*2,item.Mass*excess*23))
                        {
                            if (sa>sb) item.LeftBroken=true;
                            else item.RightBroken=true;
                        }
                        again=true;
                        continue;
                    }
                    again=true;
                }
                if (links==1)
                {
                    float moment = item.Mass*9.81f*span*.5f;
                    float load = item.Kind==PieceKind.Beam ? 4.4f : 1;
                    float capacity = Mathf.Max(1,1.7e6f*item.Size.y*item.Size.y*item.Size.z*(1-.85f*item.Char));
                    float strain = moment*load/capacity;
                    target = Mathf.Min(span*.33f,span*(.083f+.37f*strain));
                    item.Damage+=Mathf.Max(0,strain-.081f)*dt*2.7f;
                    if (item.Damage>1 || item.Char>.91f)
                    {
                        Vector3 anchor=a ? left.Position : right.Position;
                        Vector3 near=Vector3.Lerp(anchor,item.Position,.37f);
                        near.y=item.Position.y;
                        float failure=item.Mass*9.81f*Mathf.Max(.15f,item.Deflection);
                        if (!world.Fracture.Split(item,near,axis,Vector3.down*item.StrainRate,failure))
                            movement.Release(item);
                        again=true;
                        continue;
                    }
                    again=true;
                }
                float rate = 13.2f/Mathf.Sqrt(Mathf.Max(1,span));
                item.StrainRate+=(rate*rate*(target-item.Deflection)-rate*1.12f*item.StrainRate)*dt;
                item.Deflection+=dt*item.StrainRate;
                if (!a) sa=sb+item.Deflection;
                if (!b) sb=sa+item.Deflection;
                float down=Mathf.Lerp(sa,sb,p);
                float angle=Mathf.Atan2(sb-sa,Mathf.Max(.05f,delta.magnitude))*Mathf.Rad2Deg;
                Vector3 pivot=Vector3.Cross(axis,Vector3.down);
                var rot=Quaternion.AngleAxis(angle,pivot);
                SetPose(item,item.Origin-Vector3.up*down,rot*item.Basis,dt);
            }
            loaded=again;
        }
    }
}
