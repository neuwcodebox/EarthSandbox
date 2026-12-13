using UnityEngine;

namespace EarthSandbox
{
    public enum Occurrence
    {
        Excavate, Raise, Release, Break, Contact, Entry, Exit, BedHit, Inflow,
        Flame, Extinguish, Gust, Slip, Flash, Passage, Condense, Melt, Freeze, Wash, Harden, Rattle, Strike
    }

    public readonly struct Signal
    {
        public readonly int Sequence, Source, Target;
        public readonly long Tick;
        public readonly float Time, Radius, Energy;
        public readonly Occurrence Kind;
        public readonly Vector3 At, Motion, Normal, Offset, Axis, Wind;
        public readonly Vector2 Travel;
        public readonly float Wetness, Depth, Surface;

        public Signal(int sequence,long tick,Occurrence kind,Vector3 point,Vector3 motion,Vector3 normal,
            float radius,float energy,int source,float phase,Vector3 offset,Vector3 axis,Vector3 wind,Vector2 travel,float wet,SurfaceSample column,int target=-1)
        {
            Sequence=sequence;
            Source=source;
            Target=target;
            Tick=tick;
            Time=(tick-1+Mathf.Clamp01(phase))*SimulationClock.StepSeconds;
            Radius=radius;
            Energy=energy;
            Kind=kind;
            At=point;
            Motion=motion;
            Normal=normal;
            Offset=offset;
            Axis=axis;
            Wind=wind;
            Travel=travel;
            Wetness=wet;
            Depth=column.Depth;
            Surface=column.Level;
        }
    }

    /// <summary>Monotonic IDs let sound, particles, history and instruments consume the same physical facts.</summary>
    public sealed class Signals
    {
        const int Slots = 4096;
        readonly Signal[] entries = new Signal[Slots];
        readonly Basin basin;
        readonly Weather atmosphere;

        public Signals(Basin basin, Weather weather)
        {
            this.basin=basin;
            atmosphere=weather;
        }
        public long Tick { get; internal set; }
        public int Count { get; private set; }
        public int First => Mathf.Max(0,Count-Slots);
        public Signal this[int i] => i>=First && i<Count ? entries[i%Slots] : default;

        public void Add(Occurrence kind,Vector3 at,Vector3 motion,float radius,float energy,int source=-1,
            Vector3 normal=default,float phase=1,Vector3 offset=default,Vector3 axis=default,int target=-1)
        {
            var column=basin.Sample(at);
            float wet=column.HasSurface && at.y<=column.Level+.016f ? 1 :
                atmosphere.Roofs.Overhead(at) ? 0 : atmosphere.At(at).z;
            if (wet<1 && Basin.Contains(at.x,at.z) && at.y<=basin.Height(at.x,at.z)+.17f)
                wet=Mathf.Max(wet,basin.BankWetness[Basin.Cell(at.x,at.z)]/255f);
            entries[Count%Slots] = new Signal(Count,Tick,kind,at,motion,normal,radius,energy,source,phase,
                offset,axis,atmosphere.WindAt(at),atmosphere.TravelAt(at),wet,column,target);
            Count++;
        }

        internal void Record(RecordBuffer r)
        {
            int previous=r.Write ? r.Signals : Count;
            Count=r.Value(Count);
            r.Ring(entries,r.Key ? First : Mathf.Max(previous,First),Count);
            if (r.Write) r.Signals=Count;
        }
    }
}
