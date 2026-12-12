using System;
using UnityEngine;

namespace EarthSandbox
{
    public readonly struct Reading
    {
        public readonly float Air, Ground, Level, Depth, Current, Bed, Celsius;
        public Reading(Experiment w,Vector3 at)
        {
            var water=w.Basin.Sample(at);
            Bed=w.Basin.Height(at.x,at.z);
            at.y=Bed;
            Air=w.Waves.Air.Sample(at.x,at.z);
            Ground=w.Waves.Ground.Sample(at.x,at.z);
            Depth=water.Depth;
            Current=water.Current.magnitude;
            Level=water.Level;
            Celsius=w.Thermal.At(at).Temperature-273.15f;
        }
    }

    // The gauges are fixed in XZ. They sample at the end of the physical step
    // even when the observer has left and even when presentation is hidden.
    public sealed class Station
    {
        public const int Samples=12*SimulationClock.Frequency+1;
        readonly Reading[] records=new Reading[Samples];
        public readonly Vector3 Anchor, Right;
        public readonly long Start;
        public readonly Reading Initial;
        public long End { get; private set; }
        public long First => Math.Max(Start,End-Samples+1);
        public Reading Latest => records[End%Samples];

        public Station(Experiment w,Vector3 location,Vector3 right)
        {
            Start=w.Tick;
            Anchor=location;
            Right=Vector3.ProjectOnPlane(right,Vector3.up).normalized;
            if (Right.sqrMagnitude<.001f) Right=Vector3.right;
            Capture(w);
            Initial=Latest;
        }

        internal Station(long start,Vector3 at,Vector3 right,Reading initial)
        {
            Start=start; Anchor=at; Right=right; Initial=initial;
        }

        internal void Record(RecordBuffer r,long tick,bool full)
        {
            if (!r.Write) End=tick;
            if (full) r.Data(records,Samples);
            else r.Data(records,1,(int)(tick%Samples));
        }

        internal void Capture(Experiment w)
        {
            End=w.Tick;
            records[End%Samples]=new Reading(w,Anchor);
        }

        public bool Read(long tick,out Reading reading)
        {
            if (tick>=First && tick<=End)
            {
                reading=records[tick%Samples];
                return true;
            }
            reading=default;
            return false;
        }

        public static float WaterChange(in Reading current,in Reading reference) =>
            current.Depth<=.001f && reference.Depth<=.001f ? 0 : current.Level-reference.Level;
    }

    public sealed class Instruments
    {
        public const int Slots=3;
        readonly Station[] stations=new Station[Slots];
        public Station this[int i] => i>=0 && i<Slots ? stations[i] : null;
        public int Next { get; private set; }
        public int Selected { get; private set; }
        public int Revision { get; private set; }

        public void Place(Experiment w, Vector3 at,Vector3 right)
        {
            if (!Basin.Contains(at.x,at.z)) return;
            Selected=Next;
            stations[Selected]=new Station(w,at,right);
            Next=(Next+1)%Slots;
            Revision++;
        }

        public void Select(int i)
        {
            if (this[i]==null) return;
            Selected=i;
            Revision++;
        }

        public void Clear()
        {
            Array.Clear(stations,0,Slots);
            Next=Selected=0;
            Revision++;
        }

        public void Capture(Experiment world)
        {
            foreach (var station in stations) station?.Capture(world);
        }

        internal void Record(RecordBuffer r,long tick)
        {
            int revision=r.Value(Revision);
            int selected=r.Value(Selected);
            if (r.Key || revision!=Revision) Selected=selected;
            Next=r.Value(Next);
            Revision=revision;
            for (int i=0;i<Slots;i++)
            {
                var s=stations[i];
                long start=r.Value(s?.Start??-1L);
                if (start<0) { stations[i]=null; continue; }
                bool full=r.Key || tick-start<=1;
                if (full)
                {
                    var at=r.Value(s?.Anchor??default);
                    var right=r.Value(s?.Right??default);
                    var initial=r.Value(s?.Initial??default);
                    if (!r.Write) s=stations[i]=new Station(start,at,right,initial);
                }
                s.Record(r,tick,full);
            }
        }
    }
}
