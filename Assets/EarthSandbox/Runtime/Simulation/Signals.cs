using UnityEngine;

namespace EarthSandbox
{
    public enum Occurrence
    {
        Excavate, Raise, Release, Break, Contact, Entry, Exit, BedHit, Inflow,
        Flame, Extinguish, Gust, Slip, Flash, Passage, Condense, Melt, Freeze
    }

    public readonly struct Signal
    {
        public readonly int Sequence, Source;
        public readonly long Tick;
        public readonly float Time, Radius, Energy;
        public readonly Occurrence Kind;
        public readonly Vector3 At, Motion, Normal;

        public Signal(int sequence,long tick,Occurrence kind,Vector3 point,Vector3 motion,Vector3 normal,
            float radius,float energy,int source,float phase)
        {
            Sequence=sequence;
            Source=source;
            Tick=tick;
            Time=(tick-1+Mathf.Clamp01(phase))*SimulationClock.StepSeconds;
            Radius=radius;
            Energy=energy;
            Kind=kind;
            At=point;
            Motion=motion;
            Normal=normal;
        }
    }

    /// <summary>Monotonic IDs let sound, particles, history and instruments consume the same physical facts.</summary>
    public sealed class Signals
    {
        const int Slots = 4096;
        readonly Signal[] entries = new Signal[Slots];
        public long Tick { get; internal set; }
        public int Count { get; private set; }
        public int First => Mathf.Max(0,Count-Slots);
        public Signal this[int i] => i>=First && i<Count ? entries[i%Slots] : default;

        public void Add(Occurrence kind,Vector3 at,Vector3 motion,float radius,float energy,int source=-1,
            Vector3 normal=default,float phase=1)
        {
            entries[Count%Slots] = new Signal(Count,Tick,kind,at,motion,normal,radius,energy,source,phase);
            Count++;
        }
    }
}
