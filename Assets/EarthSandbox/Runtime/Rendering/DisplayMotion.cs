using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    public sealed partial class Piece
    {
        internal Vector3 BackShift;
        internal Quaternion BackTurn=Quaternion.identity;
        internal bool Shifted => BackShift.sqrMagnitude>0 || BackTurn.x!=0 || BackTurn.y!=0 || BackTurn.z!=0;
        internal Vector3 DrawPoint(Vector3 point,float back)
        {
            if (back<=0 || !Shifted) return point;
            var origin=Position;
            return origin+BackShift*back+Quaternion.LerpUnclamped(Quaternion.identity,BackTurn,back)*(point-origin);
        }
        internal Vector3 DrawPosition(float back) => Position+BackShift*back;
        internal Quaternion DrawRotation(float back) =>
            back>0 ? Quaternion.LerpUnclamped(Quaternion.identity,BackTurn,back)*Rotation : Rotation;
    }

    // Only slow playback keeps a pair of consecutive samples. Collision shapes,
    // commands and records always refer to the last completed step.
    internal sealed class DisplayMotion
    {
        readonly List<(Piece part,Vector3 position,Quaternion rotation)> poses=new();
        readonly List<Flight> flights=new();
        readonly MaterialPropertyBlock properties=new();
        readonly List<Piece> shifted=new();
        long from=-1;
        int count;
        bool ready;
        LensPose eye;
        public float Back { get; private set; }

        public void Reset()
        {
            if (from<0) return;
            from=-1;
            ready=false;
            Back=0;
            foreach (var p in shifted)
            {
                p.BackShift=Vector3.zero;
                p.BackTurn=Quaternion.identity;
                Bind(p);
            }
            shifted.Clear();
            poses.Clear();
            flights.Clear();
        }

        public void Capture(Experiment w,LensPose oldEye)
        {
            Reset();
            from=w.Tick;
            count=w.Pieces.Count;
            eye=oldEye;
            var parts=w.ReadOnly ? w.Pieces.All : w.Dynamics.Bodies;
            for (int i=0;i<parts.Count;i++)
            {
                var p=parts[i];
                if (p.Removed || p.Support!=Fixing.Free) continue;
                poses.Add((p,p.Position,p.Rotation));
            }
            var list=w.Entry.Path.Active;
            for (int i=0;i<list.Count;i++) flights.Add(list[i]);
            w.Surface.SaveLevel();
        }

        void Bind(Piece p)
        {
            if (!p.Renderer) return;
            p.Renderer.GetPropertyBlock(properties);
            properties.SetVector("_ESBackShift",p.BackShift);
            var q=p.BackTurn;
            properties.SetVector("_ESBackTurn",new Vector4(q.x,q.y,q.z,q.w));
            p.Renderer.SetPropertyBlock(properties);
        }

        public void Show(Experiment w,float back)
        {
            if (from<0) return;
            var list=w.Entry.Path.Active;
            if (back<=0 || w.Tick!=from+1 || count!=w.Pieces.Count || flights.Count!=list.Count)
            {
                Reset();
                return;
            }
            Back=back;
            if (ready) return;
            // Never blend across a split, impact into another medium or removal.
            for (int j=0;j<flights.Count;j++)
                if (list[j].Number!=flights[j].Number || list[j].Submerged!=flights[j].Submerged)
                { Reset(); return; }
            foreach (var (p,pos,rot) in poses)
            {
                if (p.Removed || p.Support!=Fixing.Free) { Reset(); return; }
                var shift=pos-p.Position;
                var turn=rot*Quaternion.Inverse(p.Rotation);
                if (turn.w<0) turn=new Quaternion(-turn.x,-turn.y,-turn.z,-turn.w);
                if (shift.sqrMagnitude<1e-12f && turn.x*turn.x+turn.y*turn.y+turn.z*turn.z<1e-12f) continue;
                p.BackShift=shift;
                p.BackTurn=turn;
                Bind(p);
                shifted.Add(p);
            }
            ready=true;
        }

        // Convert the pointing ray to the completed pose. Distances are
        // unchanged by this rigid transform. The hit is a material point in
        // the physical world so the command still applies at the right lever.
        public bool Pick(Ray ray,float range,out RaycastHit closest)
        {
            closest=default;
            if (Back<=0) return false;
            bool found=false;
            for (int i=0;i<shifted.Count;i++)
            {
                var p=shifted[i];
                if (p.Removed || !p.Collider) continue;
                var undo=Quaternion.Inverse(Quaternion.LerpUnclamped(Quaternion.identity,p.BackTurn,Back));
                var origin=p.Position;
                var local=new Ray(origin+undo*((ray.origin-origin)-p.BackShift*Back),undo*ray.direction);
                if (!p.Collider.bounds.IntersectRay(local,out float distance) || distance>range) continue;
                if (!p.Collider.Raycast(local,out var hit,range) || !Basin.Contains(hit.point.x,hit.point.z)) continue;
                found=true;
                range=hit.distance;
                closest=hit;
            }
            return found;
        }

        public Vector3 Head(in Flight f)
        {
            if (Back>0)
                for (int i=0;i<flights.Count;i++)
                    if (flights[i].Number==f.Number)
                        return Vector3.LerpUnclamped(f.Position,flights[i].Position,Back);
            return f.Position;
        }

        public LensPose View(LensPose next)
        {
            // Preserve camera cuts. A tracked flight can cover hundreds of
            // metres per step, while an ordinary free camera cannot.
            if (Back<=0 || Vector3.Dot(eye.Forward,next.Forward)<.92f ||
                flights.Count==0 && (next.Eye-eye.Eye).sqrMagnitude>16) return next;
            return new LensPose(Vector3.Lerp(next.Eye,eye.Eye,Back),
                Vector3.Slerp(next.Forward,eye.Forward,Back),Mathf.Lerp(next.Fov,eye.Fov,Back));
        }
    }
}
