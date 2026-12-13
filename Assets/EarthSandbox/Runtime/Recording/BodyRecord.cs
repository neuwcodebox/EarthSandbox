using System;
using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    public sealed partial class Piece
    {
        internal bool FrameDirty=true;
        bool removed;
        public bool Removed
        {
            get=>removed;
            set { FrameDirty|=value!=removed; removed=value; }
        }
        internal Vector3 RecordedVelocity,RecordedSpin;
        internal bool Sleeping;
        internal float LastWet,LastDamage,LastHold;

        // Purely descriptive data. The source owns immutable fracture meshes
        // for as long as a replay or its single child branch can refer to them.
        internal struct Pose
        {
            public int Id,BrokenBoughs,Target;
            public Vector3 Position,Size,Velocity,Spin,Contact,LastHit,Crack;
            public Quaternion Rotation;
            public Fixing Support;
            public HeatState Heat;
            public Stain Damp;
            public float Volume,Damage,Held,Wind,Fluid,Shock,Deflection,Strain,HitTime,Flux,Steam,Latent;
            public bool LeftBroken,RightBroken,Removed,InWater,Uprooted,Heated,Sleeping;
            public long Entered,Broken;
        }

        internal bool Changed => FrameDirty || !Removed && (Support==Fixing.Free || Heated ||
            LastWet!=Moisture || LastDamage!=Damage || LastHold!=SupportedFraction || Node.hasChanged);

        internal Pose SavePose()
        {
            LastWet=Moisture;
            LastDamage=Damage;
            LastHold=SupportedFraction;
            FrameDirty=false;
            Node.hasChanged=false;
            bool moving=Mobile;
            return new Pose
            {
                Id=Id,Position=Position,Rotation=Rotation,Size=Size,Volume=Volume,Support=Support,Heat=Heat,Damp=Damp,
                Removed=Removed,Damage=Damage,Crack=PaneCrack,Held=SupportedFraction,Deflection=Deflection,Strain=StrainRate,
                Wind=WindLoad,Uprooted=Uprooted,BrokenBoughs=BrokenBoughs,LeftBroken=LeftBroken,RightBroken=RightBroken,
                Contact=ContactLocal,Heated=Heated,Flux=Flux,Steam=Steam,Latent=Latent,
                Fluid=Submerged,InWater=InWater,Entered=LastEntry,Broken=BrokenAt,Shock=LastImpact,
                HitTime=ContactTime,LastHit=LastContact,Target=LastTarget,
                Sleeping=moving && Body.IsSleeping(),Velocity=moving ? Body.linearVelocity : default,
                Spin=moving ? Body.angularVelocity : default
            };
        }

        internal void RestorePose(in Pose p,ShapeLibrary shapes,MaterialPropertyBlock block)
        {
            bool paint=Removed!=p.Removed || Support!=p.Support || Moisture!=p.Heat.Moisture || Char!=p.Heat.Char ||
                Heat.Flame!=p.Heat.Flame || Temperature!=p.Heat.Temperature || Damage!=p.Damage ||
                Volume!=p.Volume || PaneCrack!=p.Crack || ContactLocal!=p.Contact || Damp.State!=p.Damp.State || FrameDirty;
            if (Volume!=p.Volume) Node.localScale=p.Size;
            Size=p.Size;
            Volume=p.Volume;
            PoseIfChanged(p);
            Support=p.Support;
            Damage=p.Damage;
            PaneCrack=p.Crack;
            Deflection=p.Deflection;
            StrainRate=p.Strain;
            SupportedFraction=p.Held;
            WindLoad=p.Wind;
            BrokenBoughs=p.BrokenBoughs;
            Uprooted=p.Uprooted;
            LeftBroken=p.LeftBroken;
            RightBroken=p.RightBroken;
            Heat=p.Heat;
            Damp=p.Damp;
            Heated=p.Heated;
            Flux=p.Flux;
            Steam=p.Steam;
            Latent=p.Latent;
            ContactLocal=p.Contact;
            LastContact=p.LastHit;
            LastTarget=p.Target;
            LastEntry=p.Entered;
            BrokenAt=p.Broken;
            LastImpact=p.Shock;
            ContactTime=p.HitTime;
            InWater=p.InWater;
            Submerged=p.Fluid;
            RecordedVelocity=p.Velocity;
            RecordedSpin=p.Spin;
            Sleeping=p.Sleeping;
            if (Uprooted) RootPlate.Attach(this,shapes);
            else if (Roots) Roots.SetActive(false);
            if (Removed!=p.Removed) Node.gameObject.SetActive(!p.Removed);
            Removed=p.Removed;
            if (paint) Paint(block);
            FrameDirty=false;
        }

        void PoseIfChanged(in Pose p)
        {
            // Avoid moving static colliders that have not moved across this key.
            if (Node.position.Equals(p.Position) && Node.rotation.Equals(p.Rotation)) return;
            Node.SetPositionAndRotation(p.Position,p.Rotation);
        }
    }

    public sealed partial class PieceStore
    {
        int available;

        internal void Record(RecordBuffer r,PieceStore source)
        {
            int count=r.Value(Count);
            if (!r.Write)
            {
                for (int i=count;i<Count;i++)
                {
                    var p=parts[i];
                    if (p.Removed) continue;
                    p.Removed=true;
                    p.Node.gameObject.SetActive(false);
                }
                while (parts.Count<count) Borrow(source[parts.Count]);
                available=count;
            }
            var states=r.Scratch<Piece.Pose>(count);
            int n=0;
            if (r.Write)
                for (int i=0;i<count;i++)
                {
                    var p=parts[i];
                    if (r.Key || p.Changed) states[n++]=p.SavePose();
                }
            n=r.Value(n);
            r.Data(states,n);
            if (!r.Write)
                for (int i=0;i<n;i++)
                {
                    ref var state=ref states[i];
                    parts[state.Id].RestorePose(state,shapes,block);
                }
            if (!r.Write) world.Weather.Roofs.Refresh(this);
        }

        void Borrow(Piece s)
        {
            if (s==null || s.Id!=Count) throw new InvalidOperationException("Unknown part in recording");
            var p=new Piece(s.Id,s.Kind,s.Variant,s.Origin,s.Basis,s.BornSize,s.Support,shapes,root,
                s.Fragment ? s.Shape : null)
            {
                ParentId=s.ParentId,TextureOffset=s.TextureOffset,InitialSize=s.InitialSize,GrainId=s.GrainId,Formation=s.Formation,
                Splits=s.Splits,Left=s.Left,Right=s.Right,Finish=s.Finish,Crown=s.Crown,Bough=s.Bough
            };
            parts.Add(p);
            lookup.Add(p.Collider,p);
        }

        internal void ForgetFuture()
        {
            // A branch is free to reuse IDs after the restored frame.
            while (parts.Count>available)
            {
                var p=parts[^1];
                lookup.Remove(p.Collider);
                parts.RemoveAt(parts.Count-1);
                UnityEngine.Object.Destroy(p.Node.gameObject);
            }
            world.Weather.Roofs.Refresh(this);
        }
    }
}
