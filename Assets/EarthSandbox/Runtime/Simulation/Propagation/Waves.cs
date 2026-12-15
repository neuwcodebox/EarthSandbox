using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>Couple local low-frequency waves to terrain, supports, clasts and
    /// panels. Dynamic responses use the same fields that the instruments read.</summary>
    public sealed class Waves : IDisposable
    {
        readonly Experiment world;
        internal const float MinPressure=16, MinShock=.045f, RootPressure=650;
        public readonly WaveField Air=new WaveField(WaveField.Medium.Air);
        public readonly WaveField Ground=new WaveField(WaveField.Medium.Ground);
        public readonly WaveField Shear=new WaveField(WaveField.Medium.Shear);
        long shearUntil;
        public NativeArray<float4> Motion;
        readonly List<Rupture> faults=new List<Rupture>();
        internal readonly Rarefaction Mist=new Rarefaction();
        int nextSignal;
        long until;
        bool clear=true;
        public bool Active => !clear;
        public int Faults => faults.Count;

        public Waves(Experiment world)
        {
            this.world=world;
            Motion=new NativeArray<float4>(Air.N*Air.N,Allocator.Persistent);
        }

        public void Dispose()
        {
            if (Motion.IsCreated) Motion.Dispose();
            Air.Dispose();
            Ground.Dispose();
            Shear.Dispose();
        }

        internal void Slip(Intervention a)
        {
            if (a.Strength==0) return;
            faults.Add(new Rupture(a));
        }

        internal void Radiate(Vector3 point,float width,float compression,float shear)
        {
            if (compression!=0) Pulse(point,width,compression*105,compression);
            if (shear==0) return;
            Shear.Disturb(point,width,shear);
            shearUntil=until=world.Tick+180;
            clear=false;
        }

        public void Impulse(Vector3 at,float radius,float pressure,float shake,float phase)
        {
            Pulse(at,radius,pressure,shake);
            Mist.Begin(world,at,radius,pressure,phase);
        }

        public void Pulse(Vector3 at,float radius,float pa,float speed)
        {
            if (pa==0 && speed==0) return;
            if (pa!=0) Air.Disturb(at,radius,pa);
            if (speed!=0) Ground.Disturb(at,radius,speed);
            until=world.Tick+180;
            clear=false;
        }

        void Impacts()
        {
            var events=world.Events;
            nextSignal=Max(nextSignal,events.First);
            for (;nextSignal<events.Count;nextSignal++)
            {
                var e=events[nextSignal];
                bool entry=e.Kind==Occurrence.Entry;
                if (e.Energy<9200 || !entry && e.Kind!=Occurrence.BedHit && e.Kind!=Occurrence.Contact) continue;
                // A fast solid crossing already forced both media at its
                // fractional contact time. Don't reinject it as falling rubble.
                if (e.Source<0 && !entry) continue;
                float amplitude=Sqrt(e.Energy);
                float solid=entry ? 0 : e.Target<0 ? .000092f : .000039f;
                float coupling=e.Kind==Occurrence.BedHit ? .009f : .047f;
                Pulse(e.At,Max(e.Radius*2.2f,6.2f),Min(670,amplitude*coupling),Min(.43f,amplitude*solid));
            }
        }

        public void Step(float dt)
        {
            Mist.Step(world.Seconds);
            for (int i=faults.Count-1;i>=0;i--)
            {
                var f=faults[i];
                if (f.Step(world,dt)) faults.RemoveAt(i);
                else faults[i]=f;
            }
            Impacts();
            if (shearUntil!=0 && world.Tick>shearUntil)
            {
                shearUntil=0;
                Shear.Clear();
            }
            if (clear) return;
            if (world.Tick>until)
            {
                clear=true;
                Air.Clear();
                Ground.Clear();
                new Response { Clear=true,Wind=Air.Value,Wave=Ground.Value,Shear=Shear.Value,Motion=Motion }.Run();
                return;
            }
            int index=world.Terrain.Revision+(world.Terrain.Dirty.Count>0 ? 1 : 0);
            var patches=world.Land.Changes.Active.AsArray();
            Air.MediumAt(world.Basin,index,Travel.Sound(world.Weather.State.AirK),patches);
            // No exchange between media until both have advanced to this tick.
            // Let the longer air stencil run while this thread advances ground.
            var pressure=Air.ScheduleStep();
            JobHandle transverse=default;
            if (shearUntil!=0)
            {
                Shear.MediumAt(world.Basin,index,0,patches);
                transverse=Shear.ScheduleStep();
            }
            JobHandle.ScheduleBatchedJobs();
            Ground.MediumAt(world.Basin,index,0,patches);
            Ground.Step();
            world.Pieces.Anchors.PrepareMotion(world);
            pressure.Complete();
            transverse.Complete();
            // Both the visual response and the physical loads only read the
            // completed wave fields. Neither depends on the other's output.
            var motion=new Response { Wind=Air.Value,Wave=Ground.Value,Shear=Shear.Value,Motion=Motion,
                AirN=Air.N,GroundN=Ground.N }.Schedule();
            JobHandle.ScheduleBatchedJobs();
            world.Costs?.Mark(Stage.Pressure);
            try { React(dt); }
            finally { motion.Complete(); }
        }

        void React(float dt)
        {
            var all=world.Pieces;
            var affected=all.Anchors.Wave(world);
            int dust=0;
            for (int i=0;i<affected.Length;i++)
            {
                var signal=affected[i];
                var p=all[signal.Id];
                if (p.Removed) continue;
                bool attached=p.Support!=Fixing.Free;
                float pa=signal.Pressure,wave=signal.Wave;
                var lateral=new Vector3(signal.Gradient.x,0,signal.Gradient.y);
                var drag=new Vector3(signal.Push.x,0,signal.Push.y);
                if (p.Support==Fixing.Rooted)
                {
                    // A trunk moving with its roots does not accumulate wind
                    // damage. Only relative air load acts here. A torn bed,
                    // crown collision or failed roots have their own paths.
                    float load=Abs(pa)/RootPressure*(1+p.Char)*(.34f+Clamp01(p.Size.y/15)*.79f);
                    if (load>1.35f) p.WindLoad+=(load-1.35f)*dt*3;
                    if (p.WindLoad>=1)
                    {
                        var push=Vector3.ClampMagnitude(drag*.003f,4);
                        world.Dynamics.Release(p,push,Vector3.Cross(Vector3.up,push)*.19f);
                    }
                    continue;
                }
                float sizeW=Max(p.Size.x,p.Size.z);
                float area=Max(sizeW*p.Size.y,p.Size.x*p.Size.z);
                float shake=Sqrt(wave*wave+signal.Shear*signal.Shear)+.74f*signal.Gradient.magnitude;

                if (!attached)
                {
                    if (!p.Mobile) continue;
                    float height=signal.Height;
                    float contact=Clamp01(1.28f-height/Max(.25f,p.Size.y*.55f));
                    Vector3 drift=drag*(dt*area/Max(.2f,p.Mass));
                    if (contact>0) drift+=(Vector3.up*wave+lateral*.7f)*(contact*.22f);
                    if (drift.sqrMagnitude>.000025f &&
                        (drift.sqrMagnitude>.007f || !p.Body.IsSleeping() && p.RestTicks<15))
                        p.Body.AddForce(Vector3.ClampMagnitude(drift,1.35f),ForceMode.VelocityChange);
                    continue;
                }
                var reaction=lateral*.85f+Vector3.up*Max(.036f,wave*.62f);
                if (p.Support==Fixing.Resting)
                {
                    float limit=p.Kind==PieceKind.Rock ? 1.83f : .28f+.63f*Min(sizeW,1);
                    limit*=Lerp(.51f,1,p.SupportedFraction);
                    if (shake<=limit) continue;
                    if (p.Kind==PieceKind.Shingle)
                    {
                        // Buried gravel follows the vibrating bed until it can clear
                        // its pocket. Excavation, direct hits and support loss bypass this test.
                        var centre=p.Position;
                        float lip=Clamp(world.Basin.Height(centre.x,centre.z)-centre.y+.5f*p.Size.y,0,.5f*p.Size.y);
                        if (shake*shake<limit*limit+2*9.81f*lip*p.SupportedFraction) continue;
                    }
                    world.Dynamics.Release(p,reaction);
                    var at=p.Position-Vector3.up*(p.Size.y*.45f);
                    if (dust<6 && world.Basin.Sample(at).Depth<.08f)
                    {
                        world.Events.Add(Occurrence.Rattle,at,reaction*2,.52f,1400*shake,p.Id,Vector3.up);
                        dust++;
                    }
                    continue;
                }
                // Foundation motion weakens fasteners according to the span's
                // remaining bearing and material. A fractured piece is mobile on
                // the next evaluation, so it cannot fail the same joint twice.
                bool glass=p.Kind==PieceKind.Glass;
                float strain=shake+Abs(pa)*(glass ? .00185f : .00019f);
                float resistance=glass ? .74f : p.Kind==PieceKind.Metal ? 2.87f : 1.72f;
                float loadRatio=strain*(1+.63f*p.Char)/Max(.2f,resistance*(.56f+.44f*p.SupportedFraction));
                if (loadRatio<=.65f) continue;
                float previous=p.Damage;
                p.Damage=Min(1.1f,p.Damage+dt*3.61f*(loadRatio-.65f)*loadRatio);
                if ((int)(p.Damage*9)!=(int)(previous*9)) all.Redraw(p);
                if (p.Damage<1) continue;
                if (glass)
                {
                    var direction=p.Basis*new Vector3(1,.44f,.13f);
                    if (!world.Fracture.Split(p,p.Position,direction,reaction,p.Mass*5.7f)) continue;
                }
                else if (p.Support==Fixing.Supported && p.Right>=0)
                {
                    if (Vector3.Dot(lateral,p.Basis*Vector3.right)>0) p.LeftBroken=true;
                    else p.RightBroken=true;
                    world.Dynamics.Supports.Invalidate();
                }
                else world.Dynamics.Release(p,reaction);
            }
        }
    }
}
