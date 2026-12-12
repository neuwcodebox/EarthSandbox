using System;
using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    public sealed partial class Dynamics
    {
        struct Fold
        {
            public int A,B;
            public Vector3 Axis,Anchor,Other;
            public JointLimits Limits;
            public float Force,Torque;
        }
        readonly List<Fold> hinges=new List<Fold>();

        internal void Record(RecordBuffer r)
        {
            Awake=r.Value(Awake);
            Water.Record(r);
            if (!r.Key) return;
            Supports.Record(r);
            Trees.Record(r);
            r.Parts(moving,world.Pieces);
            if (r.Write)
            {
                hinges.Clear();
                foreach (var p in moving)
                {
                    var j=p.Crease;
                    if (p.Removed || !j || j.transform!=p.Node || !j.connectedBody) continue;
                    var other=j.connectedBody.GetComponent<CollisionReporter>()?.Part;
                    if (other==null || other.Removed) continue;
                    hinges.Add(new Fold
                    {
                        A=p.Id,B=other.Id,Axis=j.axis,Anchor=j.anchor,Other=j.connectedAnchor,
                        Limits=j.limits,Force=j.breakForce,Torque=j.breakTorque
                    });
                }
            }
            r.Items(hinges);
        }

        // Only called once, after promoting an exact key frame. Read-only
        // playback has no dynamic bodies and never invokes Physics.Simulate.
        internal void Resume()
        {
            var order=moving.ToArray();
            moving.Clear();
            foreach (var p in order)
            {
                if (p.Removed) continue;
                if (p.Support!=Fixing.Free || p.Body) throw new InvalidOperationException("Invalid body "+p.Id);
                Release(p,p.RecordedVelocity,p.RecordedSpin);
            }
            foreach (var fold in hinges)
            {
                var a=world.Pieces[fold.A];
                var b=world.Pieces[fold.B];
                var joint=a.Node.gameObject.AddComponent<HingeJoint>();
                joint.connectedBody=b.Body;
                joint.autoConfigureConnectedAnchor=false;
                joint.anchor=fold.Anchor;
                joint.connectedAnchor=fold.Other;
                joint.axis=fold.Axis;
                joint.limits=fold.Limits;
                joint.useLimits=true;
                joint.breakForce=fold.Force;
                joint.breakTorque=fold.Torque;
                joint.enablePreprocessing=false;
                a.Crease=b.Crease=joint;
            }
            Physics.SyncTransforms();
            foreach (var p in moving) if (p.Sleeping) p.Body.Sleep();
        }
    }
}
