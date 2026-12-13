using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>Tracks the first arrival along each path. A camera move changes the
    /// remaining distance but does not re-arm an impulse already heard at this time.</summary>
    public sealed partial class Hearing
    {
        const int Limit=768;
        struct Route
        {
            public Signal Signal;
            public Vector3 Start;
            public float StartTime,Travelled,Weight,Arrival;
            public bool Echo,InWater;
            public Sound Voice;
        }

        readonly List<Route> waiting=new List<Route>(Limit);
        readonly AudioBus bus;
        Experiment world;
        int epoch,read;
        long last=-1;
        Vector3 previous;
        bool underwater,muted;
        float speed=-1;
        float lastStrike=-10, lastBreakup=-10;
        readonly float[] lastDebris=new float[(int)Sound.Clap+1];
        public int Pending => waiting.Count;
        public float Master=.74f, Background=.56f, Effects=.81f;
        public Action<Cue> OnCue;
        public int Absorbed { get; private set; }
        public int Echoes { get; private set; }
        public int Direct { get; private set; }

        public Hearing(AudioBus audio) => bus=audio;

        public void Reset()
        {
            world=null;
            last=-1;
            read=0;
            waiting.Clear();
            lastStrike=lastBreakup=-10;
            Array.Fill(lastDebris,-10f);
            bus.Publish(new MixFrame { Epoch=++epoch });
        }

        public void Listen(Experiment w,Vector3 ear,Vector3 right,float rate)
        {
            bool seek=w!=world || w.Tick<last;
            if (seek)
            {
                Reset();
                world=w;
                Direct=Echoes=Absorbed=0;
            }
            SurfaceSample surface=Swell.Observe(w,ear);
            bool below=surface.HasSurface && ear.y<surface.Level;
            float now=w.ScreenTime;
            if (speed!=rate || underwater!=below || muted!=(Master<.0001f)) epoch++;
            muted=Master<.0001f;
            speed=rate;
            bool moved=(ear-previous).sqrMagnitude>.32f || underwater!=below || seek;
            if (moved) previous=ear;
            underwater=below;
            int budget=6;
            read=Max(read,w.Events.First);
            for (;read<w.Events.Count;read++)
            {
                var e=w.Events[read];
                if (!Classify(w,e,out Sound voice,out float gain)) continue;
                var path=new Route { Signal=e,Start=e.At,StartTime=e.Time,Weight=gain,Voice=voice,
                    InWater=e.Kind==Occurrence.BedHit || e.Kind==Occurrence.Entry || e.At.y<e.Surface-.02f && e.Depth>.02f };
                path.Arrival=Due(path,ear);
                if (!seek || path.Arrival>=now) Store(path);
                if (budget<=0 || gain<.23f || voice==Sound.Clap || now-e.Time>1.8f) continue;
                budget--;
                if (Bounce(ref path,ear) && (!seek || path.Arrival>=now)) Store(path);
            }
            int occlusionTests=10;
            for (int j=waiting.Count-1;j>=0;j--)
            {
                var path=waiting[j];
                if (moved)
                {
                    path.Arrival=Due(path,ear);
                    waiting[j]=path;
                }
                if (path.Arrival>now+1e-5f) continue;
                waiting[j]=waiting[^1];
                waiting.RemoveAt(waiting.Count-1);
                if (rate<=0 || muted || seek && path.Arrival<now-.001f) continue;
                if (now-path.Arrival>.17f) continue;
                // Several fragments can intersect a shoreline almost together.
                // Resolve one onset and keep later independent arrivals.
                if (path.Voice==Sound.Clap)
                {
                    if (path.Signal.Kind==Occurrence.Flash)
                    {
                        if (now-lastBreakup<.33f) continue;
                        lastBreakup=now;
                    }
                    else
                    {
                        if (now-lastStrike<.18f) continue;
                        lastStrike=now;
                    }
                }
                SoundAt(path,ear,right,ref occlusionTests);
            }

            var frame=rate>0 ? Surroundings(w,ear,right) : default;
            frame.Epoch=epoch;
            frame.Volume=Master;
            frame.Speed=rate;
            frame.Ambient=Background;
            frame.Impacts=Effects;
            frame.Water=underwater ? 1 : 0;
            frame.When=now;
            bus.Publish(frame);
            last=w.Tick;
        }

        static bool Classify(Experiment w,in Signal e,out Sound voice,out float gain)
        {
            voice=Sound.Stones;
            gain=Clamp(.078f*Pow(Max(.0001f,e.Energy),.194f),0,1.1f);
            if (e.Energy<.27f) return false;
            switch (e.Kind)
            {
                case Occurrence.Contact:
                case Occurrence.BedHit:
                case Occurrence.Break:
                case Occurrence.Release:
                case Occurrence.Rattle:
                    var p=w.Pieces[e.Source];
                    var other=w.Pieces[e.Target];
                    if (e.Kind==Occurrence.Release)
                    {
                        if (p?.Kind!=PieceKind.Tree && p?.Kind!=PieceKind.Rock) return false;
                        gain*=.19f;
                    }
                    if (e.Kind==Occurrence.Contact && e.Motion.sqrMagnitude<.46f) return false;
                    bool split=e.Kind==Occurrence.Break || e.Kind==Occurrence.Release;
                    if (p?.Kind==PieceKind.Glass || other?.Kind==PieceKind.Glass)
                    {
                        // Only the first split of a pane has the sharp pressure
                        // release. Each subsequent impact is a travelling chip.
                        var pane=p?.Kind==PieceKind.Glass ? p : other;
                        bool whole=split && !pane.Fragment;
                        voice=whole ? Sound.Shatter : split ? Sound.Shard : Sound.Chink;
                        gain*=whole ? 2.38f : split ? .91f : .62f;
                    }
                    else if (p?.Kind==PieceKind.Ice) voice=Sound.Glass;
                    else if (p?.Kind==PieceKind.Metal || other?.Kind==PieceKind.Metal)
                    {
                        voice=split ? Sound.Clatter : e.Energy>54 ? Sound.Plate : Sound.Metal;
                        gain*=split ? 1.12f : voice==Sound.Plate ? .87f : .49f;
                    }
                    else if (p?.Wood==true || other?.Wood==true)
                    {
                        voice=split ? Sound.Crack : Sound.Wood;
                        bool structure=p?.Wood==true && p.Finish!=Finishing.Natural ||
                            other?.Wood==true && other.Finish!=Finishing.Natural;
                        if (structure) gain*=split ? 1.57f : .93f;
                        else gain*=split ? 2.42f : 1.45f;
                    }
                    else if (e.Radius>.28f) voice=Sound.Stones;
                    else voice=split ? Sound.Pebbles : e.Energy<19 ? Sound.Knock : Sound.Scree;
                    if (e.Source<=-2) gain*=.46f;
                    if (e.Kind==Occurrence.Rattle) gain*=.37f;
                    if (e.Kind==Occurrence.Contact && e.Energy<14) gain*=.47f;
                    break;
                case Occurrence.Excavate:
                case Occurrence.Raise: voice=Sound.Scree; gain*=.61f;break;
                case Occurrence.Entry: voice=Sound.Plunge;gain*=1.16f;break;
                case Occurrence.Exit:
                case Occurrence.Wash: voice=Sound.Spread;gain*=.37f;break;
                case Occurrence.Slip: voice=Sound.Low;gain*=1.23f;break;
                case Occurrence.AirFlash:
                case Occurrence.Strike: voice=Sound.Clap;gain*=1.27f;break;
                // Passage samples drive the air field every six steps. Only
                // actual breaks in the train should schedule a separate report.
                case Occurrence.Flash:
                    if (e.Energy<1e8f) return false;
                    voice=Sound.Clap;gain*=.72f;break;
                case Occurrence.Freeze: voice=Sound.Glass;gain*=.16f;break;
                case Occurrence.Melt: voice=Sound.Hiss;gain*=.19f;break;
                case Occurrence.Flame:
                    if ((e.Sequence&3)!=0) return false;
                    voice=Sound.Crack;gain*=.18f;break;
                case Occurrence.Extinguish:
                    // Fuel exhaustion on dry ground does not quench anything.
                    if (e.Wetness<.24f && e.Depth<.019f && w.Weather.At(e.At).w<.06f) return false;
                    voice=Sound.Hiss;gain*=.46f;break;
                case Occurrence.Inflow: voice=Sound.Spread;gain*=.67f;break;
                default: return false;
            }
            return gain>.021f;
        }

        float Due(in Route path,Vector3 ear)
        {
            if (underwater && path.InWater)
                return path.StartTime+Travel.Seconds(path.Start,ear,1475);
            return path.StartTime+Travel.AirTime(path.Start,ear,world.Weather);
        }

        void Store(in Route path)
        {
            if (waiting.Count<Limit) { waiting.Add(path);return; }
            // Keep the loudest path in this group of slots. A shower of close
            // contacts does not consume every slot reserved for distant arrivals.
            int first=(path.Signal.Sequence*11&63)*12,slot=-1;
            float lowest=path.Weight;
            for (int i=first;i<first+12;i++)
            {
                var p=waiting[i];
                if (p.Weight>=lowest || p.Voice==Sound.Clap && !p.Echo) continue;
                slot=i;
                lowest=p.Weight;
            }
            Absorbed++;
            if (slot>=0) waiting[slot]=path;
        }

        bool Bounce(ref Route path,Vector3 ear)
        {
            var e=path.Signal;
            Vector3 from=path.Start+Vector3.up*Max(.33f,Min(2,e.Radius));
            if (!Basin.Contains(from.x,from.z) || from.y>200 || path.InWater && underwater) return false;
            Vector3 wall=default;
            float best=0,travel=0;
            for (int k=0;k<5;k++)
            {
                float theta=k*(PI*2/5)+e.Sequence*.317f;
                var d=new Vector3(Cos(theta),.067f,Sin(theta));
                if (!world.Physics.Raycast(from,d,out var hit,165)) continue;
                if (hit.distance<3.5f || hit.normal.y>.82f) continue;
                var surface=world.Pieces.Find(hit.collider);
                if (surface?.Kind==PieceKind.Tree || surface?.Wood==true && surface.Finish==Finishing.Natural) continue;
                float reflect=DotTo(ear-hit.point,Vector3.Reflect(d,hit.normal));
                if (reflect<-.32f) continue;
                float range=hit.distance+Vector3.Distance(ear,hit.point);
                if (range-Vector3.Distance(ear,from)<6) continue;
                float amount=(.46f+.54f*reflect)/(1+.006f*range);
                if (amount<=best) continue;
                best=amount;
                wall=hit.point+hit.normal*.22f;
                travel=hit.distance;
            }
            if (best==0) return false;
            path.Echo=true;
            path.Travelled=travel;
            path.Weight*=best*.74f;
            path.Start=wall;
            path.StartTime+=Travel.AirTime(from,wall,world.Weather);
            path.Arrival=Due(path,ear);
            return path.Weight>.016f;
        }

        static float DotTo(Vector3 path,Vector3 direction) =>
            Clamp(Vector3.Dot(path,direction)/Max(.001f,path.magnitude),-1,1);

        void SoundAt(in Route path,Vector3 ear,Vector3 right,ref int occlusionTests)
        {
            var e=path.Signal;
            Vector3 delta=path.Start-ear;
            float distance=delta.magnitude+path.Travelled;
            bool airburst=e.Kind==Occurrence.Flash;
            float range=airburst ? 710+Pow(e.Energy,.28f) : (e.Kind==Occurrence.Strike || e.Kind==Occurrence.AirFlash) ? 435 :
                e.Kind==Occurrence.Slip ? 128 : 9+Min(49,Sqrt(e.Energy)*.037f);
            float gain=path.Weight/(1+distance/range);
            if (gain<.005f) return;
            float high=1/(1+distance*.014f);
            if (airburst)
            {
                gain=Min(.69f,gain);
                high=Clamp(high,.036f,.41f);
            }
            if (path.Echo) high*=.37f;
            if (underwater!=path.InWater && e.Kind!=Occurrence.Entry)
            {
                high*=.23f;
                gain*=.48f;
            }
            if (occlusionTests>0 && !underwater && !airburst && distance>4)
            {
                occlusionTests--;
                float length=delta.magnitude-Max(.87f,e.Radius);
                if (length>0 && world.Physics.Raycast(ear,delta.normalized,out var hit,length))
                {
                    var p=world.Pieces.Find(hit.collider);
                    if (p==null || p.Id!=e.Source && p.Id!=e.Target)
                    {
                        high*=.27f;
                        gain*=.58f;
                    }
                }
            }
            if (!path.Echo && (e.Kind==Occurrence.Contact || e.Kind==Occurrence.Break ||
                e.Kind==Occurrence.Release || e.Kind==Occurrence.Rattle || e.Kind==Occurrence.Wash))
            {
                int slot=(int)path.Voice;
                if (path.Arrival-lastDebris[slot]<.042f) return;
                lastDebris[slot]=path.Arrival;
                gain*=.69f;
            }
            float variation=((e.Sequence*947+431)&1023)/1024f;
            float pitch=(.89f+.25f*variation)/Sqrt(.88f+Min(4,e.Radius)*.69f);
            var cue=new Cue
            {
                Epoch=epoch,Sequence=e.Sequence,Sample=path.Voice,
                Volume=gain,Pitch=pitch,Pan=DotTo(delta,right),Echo=path.Echo,
                Brightness=Clamp(high,.023f,1),Arrival=path.Arrival
            };
            if (path.Echo) Echoes++;
            else Direct++;
            if (e.Kind==Occurrence.Flame) cue.Pitch*=1.57f;
            else if (cue.Sample==Sound.Crack && variation<.28f) cue.Sample=Sound.Snap;
            else if (cue.Sample==Sound.Wood && variation>.59f) cue.Sample=Sound.Plank;
            else if (cue.Sample==Sound.Crack && (e.Radius>.44f || variation>.56f)) cue.Sample=Sound.Split;
            if (cue.Sample==Sound.Plunge && underwater) cue.Sample=Sound.Bubbles;
            if (cue.Sample==Sound.Low || cue.Sample==Sound.Clap)
            {
                cue.Pitch=airburst ? 1.37f+.21f*variation : .91f+.19f*variation;
                if (path.InWater) { cue.Pitch*=.72f; cue.Brightness*=.46f; }
            }
            bus.Enqueue(cue);
            OnCue?.Invoke(cue);
            if (path.Echo || e.Kind==Occurrence.Flame) return;
            if (cue.Sample==Sound.Plunge || cue.Sample==Sound.Bubbles)
            {
                cue.Sample=underwater ? Sound.Plunge : Sound.Spread;
                cue.Volume*=.83f;
                cue.Delay=.061f;
                cue.Pitch*=.74f;
            }
            else if (cue.Sample==Sound.Clap || cue.Sample==Sound.Low)
            {
                cue.Sample=cue.Sample==Sound.Clap ? Sound.Low : Sound.Stones;
                cue.Delay=.038f;
                cue.Volume*=airburst ? .34f : .68f;
                cue.Pitch*=airburst ? 1.13f : .91f;
            }
            else if (cue.Sample==Sound.Plate || cue.Sample==Sound.Clatter)
            {
                // Add the ringing member to the short strike, leaving room for
                // the neighbouring timber and ground to supply the low end.
                cue.Sample=Sound.Metal;
                cue.Volume*=.68f;
                cue.Pitch*=1.19f;
                cue.Delay=.002f;
            }
            else if (cue.Sample==Sound.Shard || cue.Sample==Sound.Chink || cue.Sample==Sound.Shatter) return;
            else if (e.Energy>43 && e.Kind!=Occurrence.Melt && e.Kind!=Occurrence.Extinguish)
            {
                cue.Sample=Sound.Thud;
                cue.Volume*=e.Kind==Occurrence.Break ? .53f : .81f;
                cue.Pitch*=1.21f;
            }
            else return;
            bus.Enqueue(cue);
        }
    }
}
