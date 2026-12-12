using System;
using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    public readonly struct CommandRecord
    {
        public readonly long Tick;
        public readonly Intervention Input;
        public CommandRecord(long tick,Intervention input) { Tick=tick; Input=input; }
    }

    /// <summary>Rolling physical-time history. A block always begins with a
    /// resumable state. Trimming a block never orphans a dependent frame.</summary>
    public sealed class Chronicle : IDisposable
    {
        public const int Seconds=15;
        const int Rate=SimulationClock.Frequency;
        readonly Dictionary<Type,Array> workspace=new Dictionary<Type,Array>();
        readonly List<RecordBuffer> blocks=new List<RecordBuffer>(Seconds+2);
        readonly List<Signal> marks=new List<Signal>();
        readonly Queue<CommandRecord> commands=new Queue<CommandRecord>();
        readonly Stack<byte[]> free;
        readonly SurfaceRecord surface;
        readonly Experiment source;
        readonly int limit;
        int nextEvent;
        bool disposed;
        Experiment reader;
        long displayed=-1;
        public readonly WorldOptions Seed;
        public IReadOnlyList<Signal> Marks => marks;
        public IEnumerable<CommandRecord> Commands => commands;
        public int Bytes { get; private set; }
        public bool Trimmed { get; private set; }
        public string Error { get; private set; }
        public long First => blocks.Count==0 ? source.Tick : blocks[0].Start;
        public long Last => blocks.Count==0 ? source.Tick : blocks[^1].Last;
        public bool Available => blocks.Count>0 && Last>First;
        public LensPose RecordedEye { get; private set; }

        internal Chronicle(Experiment world,WorldOptions initial,Stack<byte[]> pool,int megabytes)
        {
            Seed=initial;
            source=world;
            free=pool;
            limit=megabytes*1024*1024;
            surface=new SurfaceRecord();
            source.Terrain.ChangedVertices=surface.Edits;
            source.Actions.Applied=Remember;
            nextEvent=source.Events.Count;
        }

        void Remember(Intervention a) => commands.Enqueue(new CommandRecord(source.Tick,a));

        void Mark()
        {
            var events=source.Events;
            nextEvent=Math.Max(nextEvent,events.First);
            for (;nextEvent<events.Count;nextEvent++)
            {
                var e=events[nextEvent];
                if (e.Kind!=Occurrence.Break && e.Kind!=Occurrence.Entry && e.Kind!=Occurrence.BedHit &&
                    e.Kind!=Occurrence.Slip && e.Kind!=Occurrence.Flame && e.Kind!=Occurrence.Strike &&
                    e.Kind!=Occurrence.Flash && e.Kind!=Occurrence.Freeze && e.Kind!=Occurrence.Release &&
                    (e.Kind!=Occurrence.Contact || e.Energy<120)) continue;
                bool near=false;
                for (int i=marks.Count-1;i>=0 && e.Tick-marks[i].Tick<Rate;i--)
                {
                    if (e.Kind!=marks[i].Kind) continue;
                    // The timeline merges nearby labels. Keep separate points of
                    // entry so its camera can frame the entire splash.
                    if (e.Kind==Occurrence.Entry && marks[i].Source!=e.Source) continue;
                    near=true;
                    break;
                }
                if (!near) marks.Add(e);
            }
        }

        void RemoveOldest()
        {
            Trimmed=true;
            var first=blocks[0];
            Bytes-=first.Bytes;
            first.Recycle();
            blocks.RemoveAt(0);
            long floor=First;
            while (commands.Count>0 && commands.Peek().Tick<floor) commands.Dequeue();
            int skip=0;
            while (skip<marks.Count && marks[skip].Tick<floor) skip++;
            if (skip!=0) marks.RemoveRange(0,skip);
        }

        internal void Capture(LensPose eye)
        {
            if (Error!=null) return;
            try
            {
                long tick=source.Tick;
                while (blocks.Count>0 && tick-First>=Seconds*Rate) RemoveOldest();
                if (blocks.Count==0 || tick-blocks[^1].Start>=Rate || blocks[^1].Bytes>=limit/3)
                    blocks.Add(new RecordBuffer(free,workspace));
                var r=blocks[^1];
                int start=r.Bytes;
                r.Begin(tick,true);
                r.Value(eye);
                Transfer(r,source);
                r.Finish();
                Bytes+=r.Bytes-start;
                Mark();
                while (Bytes>limit && blocks.Count>1) RemoveOldest();
                if (Bytes>limit) throw new InvalidOperationException("Record exceeds memory budget");
            }
            catch (Exception e)
            {
                Error="기록이 중단됐습니다. 현재 실험은 계속됩니다.";
                source.Actions.Applied=null;
                source.Terrain.ChangedVertices=null;
                if (blocks.Count>0)
                {
                    var r=blocks[^1];
                    r.Recycle();
                    blocks.RemoveAt(blocks.Count-1);
                    Bytes=0;
                    foreach (var block in blocks) Bytes+=block.Bytes;
                }
                Debug.LogException(e);
            }
        }

        void Transfer(RecordBuffer r,Experiment w)
        {
            surface.Transfer(r,w);
            w.Basin.Record(r);
            w.Terrain.Record(r);
            w.Weather.Record(r,w.Tick);
            w.Sediment.Record(r);
            w.Waves.Record(r);
            w.Pieces.Record(r,source.Pieces);
            w.Forest.Record(r);
            w.Dynamics.Record(r);
            w.Thermal.Record(r);
            w.Entry.Record(r);
            w.Actions.Record(r);
            if (r.Key) w.Fracture.Record(r);
            w.Events.Record(r);
            w.Gauges.Record(r,w.Tick);
        }

        RecordBuffer Find(long tick)
        {
            for (int i=blocks.Count-1;i>=0;i--)
                if (blocks[i].Start<=tick && tick<=blocks[i].Last) return blocks[i];
            throw new ArgumentOutOfRangeException(nameof(tick));
        }

        public long Anchor(long tick) => Find(tick).Start;

        internal void Display(Experiment target,long tick)
        {
            if (target==source || disposed) throw new InvalidOperationException("Invalid history target");
            if (reader==target && displayed==tick) return;
            var r=Find(tick);
            long begin=reader==target && displayed>=r.Start && tick>displayed ? displayed+1 : r.Start;
            reader=null;
            for (long t=begin;t<=tick;t++)
            {
                r.Begin(t,false);
                target.Tick=target.Events.Tick=t;
                RecordedEye=r.Value(default(LensPose));
                Transfer(r,target);
                r.Finish();
            }
            target.Land.Flush();
            Physics.SyncTransforms();
            displayed=tick;
            reader=target;
        }

        internal void Detach() => reader=null;

        public void Dispose()
        {
            if (disposed) return;
            disposed=true;
            source.Terrain.ChangedVertices=null;
            source.Actions.Applied=null;
            surface.Dispose();
            foreach (var r in blocks) r.Recycle();
            workspace.Clear();
            blocks.Clear();
            commands.Clear();
            marks.Clear();
            reader=null;
        }
    }
}
