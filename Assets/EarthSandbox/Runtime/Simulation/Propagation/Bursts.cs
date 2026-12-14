using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>Falling light orbs for the sandbox. Size is an art control shared
    /// by the marker, flare and ground effects. It has no real-world yield.</summary>
    internal sealed class Bursts
    {
        internal const int MaxCount=8,Capacity=24,MaxSize=210;
        const int Flight=42,Gap=24;
        internal struct Orb
        {
            public long Begin;
            public Vector3 Site;
            public float Size,Height;
            public int Id;
            public Vector3 Centre(Basin b)
            {
                return Position(b,Site,Height);
            }

            public bool Display(Basin basin,float seconds,out Vector3 point)
            {
                float t=(seconds*SimulationClock.Frequency-Begin)/Flight;
                point=default;
                if (t<0 || t>1) return false;
                point=Centre(basin)+Vector3.up*((1-t*t)*(34+Size*.9f));
                return true;
            }
        }

        struct Arrival
        {
            public long Tick;
            public Vector3 Site;
            public float Span,Gain;
        }

        internal readonly List<Orb> Falling=new List<Orb>(Capacity);
        readonly List<Arrival> arrivals=new List<Arrival>(Capacity);
        internal int Pending=>Falling.Count;
        // Keep the final descending segment until the interpolated display
        // reaches the same instant as the strike.
        internal Orb Landed { get; private set; }
        int next;
        long last;
        public int Fired { get; private set; }

        public static Vector3 Site(in Intervention a,int index) =>
            a.Point+a.Direction*(index/(float)Max(1,a.Count-1));

        public static float Width(float size) => 1.46f+.24f*size+.0034f*size*size;

        internal static Vector3 Position(Basin basin,Vector3 site,float elevation)
        {
            var c=basin.Sample(site);
            float depth=c.HasSurface ? Max(0,c.Depth-.08f) : 0;
            site.y=c.Level+Max(elevation,-depth);
            return site;
        }

        public void Start(in Intervention a,long tick)
        {
            // A burst train follows the player's stroke, even if they leave
            // the area. Stagger overlapping clicks to bound work per step.
            long begin=System.Math.Max(tick-1,Falling.Count==0 ? 0 : last+6);
            for (int i=0;i<a.Count;i++)
            {
                Falling.Add(new Orb { Begin=begin,Site=Site(a,i),Size=a.Radius,Height=a.Strength,Id=next++ });
                last=begin;
                begin+=Gap;
            }
        }

        // Already emitted sound, heat, waves and ejecta continue to propagate.
        public void Stop()
        {
            Falling.Clear();
            last=0;
        }

        public void Step(Experiment world)
        {
            while (Falling.Count>0 && world.Tick>=Falling[0].Begin+Flight)
            {
                var orb=Falling[0];
                Falling.RemoveAt(0);
                Landed=orb;
                Emit(world,orb);
                Fired++;
            }
            for (int i=arrivals.Count-1;i>=0;i--)
            {
                var a=arrivals[i];
                if (world.Tick<a.Tick) continue;
                arrivals.RemoveAt(i);
                world.Waves.Pulse(a.Site,a.Span,a.Gain*2980,a.Gain*.52f);
                Splash(world,a.Site,a.Span,a.Gain);
            }
        }

        void Emit(Experiment w,in Orb orb)
        {
            var b=w.Basin;
            var centre=orb.Centre(b);
            var water=b.Sample(centre);
            var surface=centre;
            surface.y=water.Level;
            float span=Width(orb.Size);
            float level=Clamp01(orb.Size*.01f);
            // Give the optional world-scale end of the slider a broader
            // pulse while preserving the existing small orb settings.
            float power=Sqrt(level)+.52f*SmoothStep(0,1,(orb.Size-120)/90);
            float footprint=Max(5.7f,span*.65f);
            float depth=Max(0,water.Level-centre.y);
            bool under=depth>.04f;
            bool air=orb.Height>.12f;
            // Brightness drives a short flash, the far sound and the vapour shell.
            // The airborne shape has its own expanding, buoyant plume.
            float flash=1e7f*(1+level*level*98000);
            w.Entry.Push(centre,Vector3.down,span,flash,1,-1,air);
            float pressure=370+2760*power;
            if (under)
            {
                // An expanding submerged pocket drives a broad surface boil.
                // The visible spray starts at the free surface, never on the bed.
                float vent=power/(1+depth/Max(2,span*.46f));
                w.Aeration.Deposit(surface,Max(2,span*.57f),power*1.67f);
                w.Waves.Pulse(surface,footprint,pressure*vent*.46f,.98f*power);
                var bottom=surface;
                bottom.y=b.Height(surface.x,surface.z);
                if (centre.y-bottom.y<Max(2,span*.47f))
                    w.Sediment.Stir(bottom,Max(2,span*.53f),flash);
                Splash(w,surface,footprint,vent,rising:true);
                w.Thermal.Apply(centre,Min(span*.33f,depth+1),310*power);
                return;
            }
            w.Waves.Mist.Begin(w,centre,footprint,pressure,1);
            // Keep intense heating in the incandescent core. The short
            // optical flash, pressure front and spray travel much farther.
            float core=span<=94 ? span : 94+48*Log(1+(span-94)/48);

            // The top-down wave field takes over only after the pulse reaches
            // the surface. A distant flash leaves no fictitious pit in the ground.
            float contact=1-SmoothStep(0,1,orb.Height/(span*.69f));
            float shake=power*(1-SmoothStep(0,1,orb.Height/(span*2.4f+26)));
            if (air)
            {
                if (shake>.001f)
                    arrivals.Add(new Arrival { Site=surface,Span=footprint,Gain=shake,
                        Tick=w.Tick+Max(1,CeilToInt(orb.Height*SimulationClock.Frequency/Travel.Sound(w.Weather.Ambient(centre)))) });
            }
            else
            {
                w.Waves.Pulse(surface,footprint,pressure,(water.HasSurface ? .85f : 2.96f)*power);
                Splash(w,surface,footprint,power);
            }
            float reach=core*.52f*contact;
            float cut=reach-Max(0,water.Depth)*1.74f;
            w.Thermal.Flash(centre,core*(.9f-.23f*level*level),480+1460*Min(power,1.16f),cut);
            if (cut<.85f) return;
            var bed=surface;
            bed.y=b.Height(centre.x,centre.z);
            if (water.HasSurface) w.Sediment.Stir(bed,cut,flash);
            w.Entry.Open(new Excavation(w,bed,Vector3.zero,cut,water.HasSurface,Min(power,1.12f),orb.Id,true));
        }

        static void Splash(Experiment w,Vector3 at,float span,float power,bool rising=false)
        {
            var column=w.Basin.Sample(at);
            if (column.HasSurface)
            {
                at.y=column.Level;
                w.Events.Add(Occurrence.Wash,at,Vector3.up*(9+17*power),span*.47f,2200*power,-1,Vector3.up);
            }
            // Faces on the wet side of a bank can move even when the centre is dry.
            w.Entry.MoveWater(at,Vector3.zero,Max(2,span),power,rising);
        }
    }
}
