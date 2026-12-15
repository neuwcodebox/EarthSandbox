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

    // Interpolate only the last step during slow motion. Picking always
    // maps a visible point to the corresponding physical material.
    internal sealed class DisplayMotion
    {
        readonly List<(Piece part,Vector3 position,Quaternion rotation)> poses=new();
        readonly List<Flight> flights=new();
        readonly MaterialPropertyBlock properties=new();
        readonly List<Piece> shifted=new();
        static readonly int ShiftId=Shader.PropertyToID("_ESBackShift");
        static readonly int TurnId=Shader.PropertyToID("_ESBackTurn");
        long from=-1;
        bool ready;
        public float Back { get; private set; }

        public void Reset()
        {
            if (from<0) return;
            from=-1;
            ready=false;
            Back=0;
            foreach (var p in shifted) Clear(p);
            shifted.Clear();
            poses.Clear();
            flights.Clear();
        }

        public void Capture(Experiment w)
        {
            // A body never returns to the anchored collection. If it survives,
            // Show replaces its old transform in a single property upload.
            // Leave the shifted list intact until Show in case we pause first.
            Back=0;
            ready=false;
            from=w.Tick;
            poses.Clear();
            flights.Clear();
            var parts=w.Dynamics.Bodies;
            for (int i=0;i<parts.Count;i++)
            {
                var p=parts[i];
                if (p.Removed || p.Support!=Fixing.Free) continue;
                p.Node.GetPositionAndRotation(out var position,out var rotation);
                poses.Add((p,position,rotation));
            }
            var list=w.Entry.Path.Active;
            for (int i=0;i<list.Count;i++) flights.Add(list[i]);
            w.Surface.SaveLevel();
        }

        void Clear(Piece p)
        {
            p.BackShift=Vector3.zero;
            p.BackTurn=Quaternion.identity;
            if (!p.Removed) Bind(p);
        }

        void Bind(Piece p)
        {
            if (p.Renderer is null) return;
            p.Renderer.GetPropertyBlock(properties);
            properties.SetVector(ShiftId,p.BackShift);
            var q=p.BackTurn;
            properties.SetVector(TurnId,new Vector4(q.x,q.y,q.z,q.w));
            p.Renderer.SetPropertyBlock(properties);
        }

        public void Show(Experiment w,float back)
        {
            if (from<0) return;
            if (back<=0 || w.Tick!=from+1)
            {
                Reset();
                return;
            }
            Back=back;
            if (ready) return;
            // New pieces have no previous pose. A fracture or placement must
            // not discard the valid trajectories of all the other bodies.
            shifted.Clear();
            foreach (var (p,pos,rot) in poses)
            {
                if (!p.Mobile) continue;
                p.Node.GetPositionAndRotation(out var now,out var current);
                var shift=pos-now;
                var turn=rot*Quaternion.Inverse(current);
                if (turn.w<0) turn=new Quaternion(-turn.x,-turn.y,-turn.z,-turn.w);
                if (shift.sqrMagnitude<1e-12f && turn.x*turn.x+turn.y*turn.y+turn.z*turn.z<1e-12f)
                {
                    if (p.Shifted) Clear(p);
                    continue;
                }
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
                    if (flights[i].Number==f.Number && flights[i].Submerged==f.Submerged)
                        return Vector3.LerpUnclamped(f.Position,flights[i].Position,Back);
            return f.Position;
        }
    }
}
