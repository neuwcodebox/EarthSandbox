using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>The short-lived mist lags the pressure front. A geometric
    /// envelope represents the air above the 2D acoustic field. It never
    /// drives bodies, instruments, heat, sound or surface water.</summary>
    internal struct Expansion
    {
        internal Vector3 Centre,Drift;
        internal float Width,Gain,Moisture,Speed,Birth,Reach;
        internal float Last => Birth+Reach/Speed;

        internal bool Observe(float time,out float radius,out float strength,out float progress)
        {
            float distance=(time-Birth)*Speed;
            progress=Clamp01(distance/Reach);
            // The condensation appears only in expanding air behind the
            // compression. Its outer edge must not lead the measured wave.
            radius=distance-Width*(.19f+.16f*progress);
            float mature=SmoothStep(0,1,(radius-Width*.72f)/(Width*1.42f));
            float evaporation=1-SmoothStep(0,1,(progress-.34f)*1.5152f);
            strength=Gain*mature*evaporation;
            return strength>.006f && radius>0;
        }
    }

    internal sealed class Rarefaction
    {
        const int Limit=6;
        internal readonly List<Expansion> Clouds=new List<Expansion>(Limit);

        internal void Step(float time)
        {
            for (int i=Clouds.Count-1;i>=0;i--)
                if (Clouds[i].Last+SimulationClock.StepSeconds<time) Clouds.RemoveAt(i);
        }

        public void Begin(Experiment w,Vector3 centre,float width,float pressure,float phase,bool impact=false)
        {
            // A visual range in this world's air field. Gradual sources
            // and weak disturbances leave the acoustic field fully active.
            float intensity=SmoothStep(0,1,(pressure-675)*.00051f);
            if (impact) intensity=Max(intensity,SmoothStep(0,1,(pressure-260)*.0012f));
            if (intensity<.031f || width<1) return;
            var column=w.Basin.Sample(centre);
            if (column.HasSurface && centre.y<column.Level-.23f) return;
            var air=w.Weather.At(centre);
            float surface=column.HasSurface ? Clamp01(1-(centre.y-column.Level)/42) : 0;
            float damp=Clamp01(w.Weather.State.Humidity+.48f*air.w+.28f*air.z+.13f*surface);
            float gain=SmoothStep(0,1,(damp-.54f+.214f*intensity)*2.54f)*intensity;
            // Fine ejecta and entrained moisture reveal a broader shell on a
            // violent entry. Preserve the near-absence of mist in dry air.
            if (impact) gain=Max(gain,1.36f*intensity*SmoothStep(0,1,(damp-.16f)*2.53f));
            if (gain<.016f) return;
            float ambient=w.Weather.Ambient(centre);
            var front=new Expansion {
                Centre=centre, Width=width, Gain=gain, Moisture=damp,
                Drift=w.Weather.WindAt(centre), Speed=Travel.Sound(ambient),
                Birth=(w.Tick-1+Clamp01(phase))*SimulationClock.StepSeconds,
                Reach=width*(3.3f+4.9f*damp+2.73f*intensity)*(impact ? 1.32f : 1)
            };
            if (Clouds.Count<Limit)
            {
                Clouds.Add(front);
                return;
            }
            int weak=-1;
            float importance=front.Gain*front.Width;
            for (int i=0;i<Clouds.Count;i++)
            {
                var f=Clouds[i];
                float score=f.Gain*f.Width*Clamp01((f.Last-w.Seconds)*f.Speed/f.Reach);
                if (score>=importance) continue;
                weak=i;
                importance=score;
            }
            if (weak>=0) Clouds[weak]=front;
        }
    }
}
