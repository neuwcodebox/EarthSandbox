using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;
using Watch=System.Diagnostics.Stopwatch;

// Run from Play Mode, outside an export. Capture independently from the
// recorder, then compare all terrain vertices, water columns and piece IDs.
public static class CheckPlayback
{
    static SandboxGame Game => Object.FindAnyObjectByType<SandboxGame>();
    static void Require(bool ok,string message)
    {
        if (!ok) throw new Exception(message);
    }
    static SandboxGame Reset(int seed=1729)
    {
        var g=Game;
        g.ReturnToLive();
        g.ReturnToOriginal();
        g.Hud.Close();
        var options=WorldOptions.Default;
        options.Seed=seed;
        g.Generate(options);
        g.SetRecording(true);
        g.Clock.Pause(true);
        return g;
    }
    struct Part
    {
        public Vector3 Position,Velocity,Size,Crack;
        public Quaternion Rotation;
        public bool Removed;
        public Fixing Support;
        public float Kelvins,Char,Burn,Damage,Moisture;
        public Piece.Stain Wet;
    }
    sealed class State
    {
        public readonly long Tick;
        public readonly int Signals,Smoke,Heated,Entry,Flight,Crossed,Marks,Burning,Airborne,Working;
        public readonly float Cover;
        public readonly double Volume,Occupied,HeatWater;
        public readonly float[] Ground,Bed,Foam,Layer;
        public readonly Column[] Columns;
        public readonly byte[] Damp;
        public readonly int[] Runoff;
        public readonly Part[] Pieces;
        public readonly Signal[] Events;
        public readonly Reading? Gauge;
        public readonly WeatherState Weather;
        public readonly Vector3[] Drift;
        public readonly long Last;

        public State(Experiment w)
        {
            Tick=w.Tick;
            Cover=w.Forest.Cover;
            Ground=w.Basin.Ground.ToArray();
            Bed=w.Basin.Water.Bed.ToArray();
            Damp=w.Basin.BankWetness.ToArray();
            Runoff=new int[Damp.Length];
            for (int i=0;i<Runoff.Length;i++) Runoff[i]=w.Weather.Roofs.Outlet(i);
            Columns=w.Basin.Water.Cells.ToArray();
            Foam=w.Aeration.Foam.ToArray();
            Layer=w.Sediment.LayerDepth.ToArray();
            Volume=w.Basin.Water.Volume();
            Occupied=w.Dynamics.Water.Displacement;
            HeatWater=w.Thermal.HeldWater;
            Smoke=w.Thermal.Smoke.Count;
            Heated=w.Thermal.Heated.Count;
            Marks=w.Thermal.Marks.Count;
            Burning=w.Thermal.Burning;
            Entry=w.Entry.Struck;
            Flight=w.Entry.Path.WakeCount;
            Crossed=w.Entry.Crossed;
            Airborne=w.Entry.Path.Active.Count;
            Working=w.Entry.Working;
            Weather=w.Weather.State;
            Gauge=w.Gauges[0]?.Latest;
            Last=w.Gauges[0]?.End??-1;
            Signals=w.Events.Count;
            Events=new Signal[Signals-w.Events.First];
            Drift=new Vector3[Events.Length];
            for (int i=w.Events.First;i<Signals;i++)
            {
                Events[i-w.Events.First]=w.Events[i];
                Drift[i-w.Events.First]=w.Weather.Drift(w.Events[i]);
            }
            Pieces=new Part[w.Pieces.Count];
            for (int i=0;i<Pieces.Length;i++)
            {
                var p=w.Pieces[i];
                Pieces[i]=new Part {Position=p.Position,Rotation=p.Rotation,Support=p.Support,
                    Removed=p.Removed,Size=p.Size,Kelvins=p.Temperature,Char=p.Char,Burn=p.Heat.Flame,Damage=p.Damage,Moisture=p.Moisture,Crack=p.PaneCrack,Wet=p.Damp,
                    Velocity=p.Mobile?p.Body.linearVelocity:default};
            }
        }

        public float Check(Experiment w,bool full=false)
        {
            if (Tick!=w.Tick || w.Events.Count!=Signals) throw new Exception($"time/events {Tick} / {w.Tick} : {Signals} / {w.Events.Count}");
            if (w.Forest.Cover!=Cover || !Weather.Equals(w.Weather.State)) throw new Exception("forest/weather "+Tick);
            if (w.Thermal.Burning!=Burning || w.Thermal.Smoke.Count!=Smoke || w.Thermal.Heated.Count!=Heated ||
                w.Thermal.Marks.Count!=Marks || w.Thermal.HeldWater!=HeatWater) throw new Exception("heat "+Tick);
            if (Entry!=w.Entry.Struck || Flight!=w.Entry.Path.WakeCount || Crossed!=w.Entry.Crossed ||
                Airborne!=w.Entry.Path.Active.Count || full && Working!=w.Entry.Working) throw new Exception("flight "+Tick);
            if (Last!=(w.Gauges[0]?.End??-1) || !Nullable.Equals(Gauge,w.Gauges[0]?.Latest)) throw new Exception("gauge "+Tick);
            if (Occupied!=w.Dynamics.Water.Displacement) throw new Exception("displacement "+Tick);
            for (int i=0;i<Events.Length;i++)
            {
                var a=Events[i];
                var b=w.Events[i+w.Events.First];
                if (!a.Travel.Equals(b.Travel) || !Drift[i].Equals(w.Weather.Drift(b)))
                    throw new Exception($"airborne motion {Tick}, {i} expected {Drift[i]:F5}, saw {w.Weather.Drift(b):F5}");
                if (a.Kind!=b.Kind || a.Tick!=b.Tick || a.Source!=b.Source || !a.At.Equals(b.At) || a.Time!=b.Time)
                    throw new Exception($"signal {Tick}:{i}");
            }
            for (int i=0;i<Pieces.Length;i++)
            {
                var a=Pieces[i];
                var b=w.Pieces[i];
                if (a.Removed!=b.Removed || b.Removed==b.Node.gameObject.activeSelf ||
                    a.Support!=b.Support || a.Size!=b.Size || a.Kelvins!=b.Temperature || a.Char!=b.Char || a.Burn!=b.Heat.Flame ||
                    a.Damage!=b.Damage || a.Moisture!=b.Moisture || a.Crack!=b.PaneCrack || !a.Wet.Equals(b.Damp) || Vector3.Distance(a.Position,b.Position)>.0001f ||
                    Mathf.Abs(Quaternion.Dot(a.Rotation,b.Rotation))<.999998f)
                    throw new Exception($"pose {Tick} #{i}/{b.Kind} {a.Removed}/{b.Removed} {a.Support}/{b.Support} {a.Position:F4}/{b.Position:F4} heat {a.Kelvins}/{b.Temperature}, damage {a.Damage}/{b.Damage}");
                if (full && !w.ReadOnly && !b.Removed && a.Support==Fixing.Free &&
                    (!b.Mobile || Vector3.Distance(a.Velocity,b.Body.linearVelocity)>.0005f))
                    throw new Exception("velocity "+Tick+" #"+i);
            }
            for (int i=Pieces.Length;i<w.Pieces.Count;i++)
                if (!w.Pieces[i].Removed || w.Pieces[i].Node.gameObject.activeSelf) throw new Exception("future fragment "+i);
            float max=0;
            var basin=w.Basin;
            for (int i=0;i<Ground.Length;i++)
                if (basin.Ground[i]!=Ground[i]) throw new Exception($"ground {Tick} #{i}");
            for (int i=0;i<Columns.Length;i++)
            {
                if (Runoff[i]!=w.Weather.Roofs.Outlet(i)) throw new Exception($"roof outlet {Tick} #{i}");
                if (Damp[i]!=basin.BankWetness[i]) throw new Exception($"bank {Tick} #{i}");
                if (Bed[i]!=basin.Water.Bed[i]) throw new Exception($"bed {Tick} #{i}");
                var a=Columns[i];
                var v=basin.Water.Cells[i];
                float q=Mathf.Max(Mathf.Abs(a.X-v.X),Mathf.Abs(a.Z-v.Z));
                float s=Mathf.Abs(a.Silt-v.Silt);
                float foam=Mathf.Abs(w.Aeration.Foam[i]-Foam[i]);
                float layer=Mathf.Abs(w.Sediment.LayerDepth[i]-Layer[i]);
                if (!float.IsFinite(q+s+foam+layer) || q>(full?0:.0008f) || s>(full?0:.0000005f) ||
                    foam>(full?0:.003f) || layer>(full?0:.00005f) || (a.Depth>.029f)!=(v.Depth>.029f))
                    throw new Exception($"column {Tick} #{i} flux={q} suspended={s} foam={foam} layer={layer}");
                max=Mathf.Max(max,Mathf.Abs(v.Depth-a.Depth));
            }
            if (!float.IsFinite(max) || max>(full?0:.00025f)) throw new Exception($"water {Tick} max {max:E4}");
            if (full && Volume!=basin.Water.Volume()) throw new Exception("volume "+Tick);
            return max;
        }
    }

    // Sample after the same constraints as presentation, then seek out
    // of order and restore the recorded lens. Include multi-step frames.
    public static async Task<string> Lens()
    {
        var report=new StringBuilder();
        foreach (int batch in new[]{1,4})
        {
            var g=Reset(1729);
            var w=g.World;
            Examples.Begin(g,Example.Entry);
            g.Eye.ToggleEntry();
            var positions=new Dictionary<long,(Vector3 position,Vector3 forward)>();
            while (w.Tick<640)
            {
                for (int i=0;i<batch;i++) g.AdvanceOne();
                g.Eye.Constrain(w);
                if (w.Tick%64==0 || w.Tick>=608)
                    positions.Add(w.Tick,(g.Eye.Position,g.Eye.Lens.transform.forward));
                if (w.Tick%64==0) await Task.Yield();
            }
            Require(g.Review(),"No recording");
            float max=0,pixels=0;
            foreach (var sample in positions.Reverse())
            {
                Require(g.Seek(sample.Key),"Seek "+sample.Key);
                g.Eye.Restore(g.History.RecordedEye);
                g.Eye.Constrain(g.World);
                var delta=Vector3.Distance(sample.Value.position,g.Eye.Position);
                float angular=Vector3.Distance(sample.Value.forward,g.Eye.Lens.transform.forward);
                float offset=angular*540/Mathf.Tan(g.Eye.Pose.Fov*Mathf.Deg2Rad*.5f);
                max=Mathf.Max(delta,max);
                pixels=Mathf.Max(offset,pixels);
                if (sample.Key==64 || sample.Key==616 || sample.Key==620)
                    report.AppendLine($"batch {batch} tick {sample.Key} difference {delta:F5} m, direction {offset:F5} px");
            }
            g.ReturnToLive();
            report.AppendLine($"batch {batch} {positions.Count} views max {max:F5} m, direction {pixels:F5} px");
            Require(max<.001f && pixels<.1f,report.ToString());
        }
        return report.ToString();
    }

    // Re-apply only accepted tool commands in a fresh world while looking
    // away. Gauges are observations, so recreate their initial positions.
    public static async Task<string> Direct(int seed)
    {
        var result=new StringBuilder();
        foreach (Example example in Enum.GetValues(typeof(Example)))
        {
            int end=example switch {
                Example.Entry=>786, Example.Rockfall=>432, Example.Flood=>495, Example.Wildfire=>525,
                Example.Storm=>380, Example.Immersion=>256, _=>288
            };
            var g=Reset(seed);
            var w=g.World;
            Examples.Begin(g,example);
            var gauges=new List<(Vector3,Vector3)>();
            for (int k=0;k<Instruments.Slots;k++)
                if (w.Gauges[k] is Station m) gauges.Add((m.Anchor,m.Right));
            var extra=new Intervention(Tool.Dig,w.Basin.Outlet+Vector3.right*3.73f,2.08f,1.08f);
            var first=new Dictionary<int,State>();
            int intervene=end/2;
            for (int i=1;i<=end;i++)
            {
                if (i==intervene) Require(w.Actions.Submit(extra),"additional cut");
                g.AdvanceOne();
                if (i==1 || i==intervene-1 || i==intervene+2 || i==end) first.Add(i,new State(w));
                if (i%63==0) await Task.Yield();
            }
            var commands=g.History.Commands.ToArray();
            Require(commands.Length>=2 && commands[0].Tick==1 && commands[^1].Tick==intervene,"missing input");
            int next=0;
            g=Reset(seed);
            w=g.World;
            g.Eye.Visit(w,Lookout.Aerial);
            foreach (var m in gauges) w.Gauges.Place(w,m.Item1,m.Item2);
            for (int i=1;i<=end;i++)
            {
                while (next<commands.Length && commands[next].Tick==i)
                    Require(w.Actions.Submit(commands[next++].Input),"manual input");
                g.AdvanceOne();
                if (first.TryGetValue(i,out var test))
                {
                    try { test.Check(w,true); }
                    catch (Exception ex) { throw new Exception($"{seed} {example} at {i}: {ex.Message}"); }
                }
                if (i%59==0) await Task.Yield();
            }
            Require(next==commands.Length,"missing manual intervention");
            result.AppendLine($"{seed} {example} 1..{end} {next} inputs, cut {intervene}, {w.Events.Count} events, {w.Pieces.Count} IDs, {first.Count} checks");
            File.WriteAllText("Artifacts/Direct"+seed+".txt",result.ToString());
        }
        return result.ToString();
    }

    public static async Task<string> Compare(string tag,int seed,int[] ticks,int fork)
    {
        var g=Reset(seed);
        var w=g.World;
        var b=w.Basin;
        var record=g.History;
        var saved=new Dictionary<int,State>();
        void Prime()
        {
            if (tag=="coast") w.Weather.Set(new Vector2(-12,5),.41f,0);
            if (tag=="rain") Examples.Begin(g,Example.Storm);
            if (tag=="dam") Examples.Begin(g,Example.Flood);
            if (tag=="lift")
                Require(w.Actions.Submit(new Intervention(Tool.Log,b.Lake+Vector3.up*.53f,1.47f)
                    {Rotation=Quaternion.Euler(0,12,90)}),"float log");
            if (tag=="cliff") Examples.Begin(g,Example.Rockfall);
            if (tag=="pier") Examples.Begin(g,Example.Pier);
            if (tag=="sky") Examples.Begin(g,Example.Entry);
            if (tag=="forest") Examples.Begin(g,Example.Wildfire);
            if (tag=="quake") Examples.Begin(g,Example.Quake);
            if (tag=="cover") Examples.Begin(g,Example.Immersion);
            if (tag=="lodge")
            {
                w.Weather.Set(new Vector2(9,5),1,1);
                w.Actions.Submit(new Intervention(Tool.Dig,w.Settlement.Footing.Origin,1.93f,3.73f));
            }
            if (tag=="glass")
            {
                var pane=w.Settlement.FrontWindow;
                Vector3 start=pane.Origin+pane.Basis*new Vector3(.24f,.63f,-3.45f);
                w.Actions.Submit(new Intervention(Tool.Stone,start,.125f){Direction=pane.Basis*Vector3.forward*14});
            }
            if (tag=="water")
            {
                Examples.Begin(g,Example.Immersion);
                Examples.Begin(g,Example.Flood);
                Examples.Begin(g,Example.Storm);
            }
        }
        int end=ticks.Max();
        var timer=Watch.StartNew();
        for (int tick=0;tick<=end;tick++)
        {
            if (tick>0)
            {
                if (tag=="lift" && tick==241)
                {
                    var log=w.Actions.LastPlacement;
                    Require(w.Actions.Submit(new Intervention(Tool.Hand,log.Position,.51f)
                        {Target=log.Id,Direction=log.Position+Vector3.up*1.03f,Duration=.24f}),"lift log");
                }
                if (tag=="cover")
                {
                    if (tick==9) g.Plant(.07f);
                    if (tick==71) g.Plant(.99f);
                    if (tick==149) g.Plant(0);
                }
                g.AdvanceOne();
            }
            else if (ticks.Contains(0)) saved.Add(0,new State(w));
            if (tick==0) Prime();
            if (tick>0 && ticks.Contains(tick)) saved.Add(tick,new State(w));
            if (tick%41==22) await Task.Yield();
        }
        long ms=timer.ElapsedMilliseconds;
        Require(record.Last==end && record.Error==null,$"capture {record.First}..{record.Last} {record.Error}");
        var eye=g.Eye.Pose;
        var input=new Intervention(Tool.Dig,b.Lake,2.5f,.4f);
        Require(w.Actions.Submit(input),"paused input");
        timer.Restart();
        Require(g.Review() && g.World!=w && g.World.ReadOnly && g.Clock.Paused,"enter "+g.PlaybackError);
        long opening=timer.ElapsedMilliseconds;
        Require(!g.World.Actions.Submit(input),"editable replay");
        float error=0;
        int tests=0;
        timer.Restart();
        foreach (int t in ticks.Reverse().Concat(ticks))
        {
            g.Eye.Visit(g.World,tests%2==0 ? Lookout.Below : Lookout.Aerial);
            Require(g.Seek(t) && g.Clock.Tick==t,"seek "+t+" "+g.PlaybackError);
            float diff=saved[t].Check(g.World,t==g.RestoreTick);
            error=Mathf.Max(error,diff);
            tests++;
            if (tests%3==0) await Task.Yield();
        }
        long seeking=timer.ElapsedMilliseconds;
        Require(!g.Seek(record.First-1) && !g.Seek(end+1) && g.Clock.Tick==end,"bounds");
        g.AdvanceOne();
        Require(g.Clock.Tick==end,"step end");
        g.ReturnToLive();
        Require(w==g.World && g.Clock.Tick==end && g.Clock.Paused && w.Actions.Pending>0,"live not restored");
        Require(Vector3.Distance(g.Eye.Position,eye.Eye)<.0001f && Mathf.Abs(g.Eye.Pose.Fov-eye.Fov)<.001f,"eye not restored");
        saved[end].Check(w,true);
        Require(g.Review() && g.Seek(fork+7) && g.RestoreTick==fork && g.Branch(),"branch "+g.PlaybackError);
        var child=g.World;
        saved[fork].Check(child,true);
        var p=child.Basin.Pier;
        p.x+=38;
        float initial=child.Basin.Height(p.x,p.z);
        Require(child.Actions.Submit(new Intervention(Tool.Dig,p,3,2)),"branch edit");
        for (int i=0;i<42;i++) g.AdvanceOne();
        float cut=initial-child.Basin.Height(p.x,p.z);
        Require(cut>1.3f && w.Tick==end && g.Clock.Tick==fork+42 && !child.ReadOnly && g.History.Marks!=null,"forked excavation");
        Require(g.Review() && !g.CanBranch && !g.Branch() && g.Seek(fork),"child replay");
        saved[fork].Check(g.World,true);
        g.ReturnToLive();
        Require(child==g.World && g.World.Tick==fork+42,"child restore");
        g.ReturnToOriginal();
        Require(!g.InBranch && w==g.World && g.History==record && g.Clock.Tick==end && w.Actions.Pending>0,"original restore");
        saved[end].Check(g.World,true);
        g.AdvanceOne();
        Require(w.Actions.Pending==0 && w.Tick==end+1,"pending edit on return");
        string result=$"{tag} seed {seed} {record.First}..{end}, {tests} comparisons, depth max {error*1000:F4} mm, {record.Bytes/1048576f:F1} MiB, {ms}ms live, {opening}ms open, {seeking}ms seek+verify, {saved[end].Signals} events, {record.Marks.Count} marks, branch {fork} cut {cut:F3} m, restored";
        File.AppendAllText("Artifacts/Playback.txt",result+Environment.NewLine);
        return result;
    }

    public static Task<string> Lift()=>Compare("lift",1729,new[]{0,16,61,131,240,242,244,245,248,251,256,269,296,302,341},240);
    public static Task<string> Rain()=>Compare("rain",6021,new[]{0,1,12,54,60,90,172,300,359,406,492,582,661},300);
    public static Task<string> Dam()=>Compare("dam",4283,new[]{0,1,3,24,80,102,183,220,300,315,381,489,600,714},300);
    public static Task<string> Lodge()=>Compare("lodge",1729,new[]{0,2,23,42,63,90,121,167,207,217,245,299,300,341,409,490},300);
    public static Task<string> Glass()=>Compare("glass",4283,new[]{0,11,14,15,16,18,23,34,49,60,69,79,93,126,160},60);
    public static Task<string> Pier()=>Compare("pier",1729,new[]{0,7,23,29,39,60,61,99,120,139,164,224},60);
    public static Task<string> Quake()=>Compare("quake",4283,new[]{0,2,9,21,41,60,77,120,143,190,210,298},120);
    public static Task<string> Forest()=>Compare("forest",1729,new[]{0,44,116,120,212,300,383,441,512,601,675},300);
    public static Task<string> Cliff()=>Compare("cliff",1729,new[]{0,16,60,94,177,241,300,372,398,399,402,489,613},300);
    public static Task<string> Water()=>Compare("water",4283,new[]{0,59,60,61,68,78,87,146,157,190,235,299},60);
    public static Task<string> Coast()=>Compare("coast",6021,new[]{0,1,43,59,60,61,182,214,327,480,563,600,668},480);
    public static Task<string> Sky()=>Compare("sky",1729,new[]{0,126,215,407,576,600,615,617,618,621,637,660,685,732,821},660);
    public static Task<string> Cover()=>Compare("cover",4283,new[]{0,8,9,60,71,96,120,148,149,180,240},120);

    // Exercise the same directory transaction and the same render path as the
    // playback panel. Read the files independently from the in-memory capture.
    public static async Task<string> Output()
    {
        string root=Path.GetFullPath("Artifacts/Proof-"+Guid.NewGuid().ToString("N").Substring(0,8));
        Directory.CreateDirectory(root);
        var result=new StringBuilder(root+Environment.NewLine);
        int[] at={165,57,76,133,257,227,32,615};
        int[] rates={15,30,60};
        int[] widths={1280,1920,3840};
        foreach (Example example in Enum.GetValues(typeof(Example)))
        {
            int index=(int)example;
            int start=at[index];
            int fps=rates[index%3];
            int width=widths[index%3];
            bool locked=index%2==1;
            int stop=start+4*(60/fps)+1;
            var g=Reset(index%3==1 ? 4283 : 1729);
            var w=g.World;
            var capture=g.Export;
            Examples.Begin(g,example);
            if (example==Example.Entry) g.Eye.ToggleEntry();
            while (w.Tick<=stop+6)
            {
                g.AdvanceOne();
                if (w.Tick%47==0) await Task.Yield();
            }
            var stamp=new State(w);
            Require(g.Review() && g.Seek(start-2),"open");
            if (!locked) g.Eye.Visit(g.World,Lookout.Aerial);
            var pose=g.Eye.Pose;
            var speed=g.Clock.Speed;
            if (index==0)
            {
                Require(!capture.Begin(-1,stop,fps,width,locked,root) && !string.IsNullOrEmpty(capture.Message),"range");
                Require(!capture.Begin(start,g.History.Last+1,fps,width,locked,root),"end");
                Require(!capture.Begin(start,stop,47,width,locked,root),"rate");
                string file=Path.Combine(root,"unavailable");
                File.WriteAllText(file,"file in place of directory");
                Require(!capture.Begin(start,stop,fps,width,locked,file) && !capture.Active &&
                    capture.Saved==null && !string.IsNullOrEmpty(capture.Message),"IO failure");
                Require(capture.Begin(start,stop,fps,width,locked,root),"cancel start");
                while (capture.Active && capture.Written<1) await Task.Yield();
                capture.Cancel();
                Require(capture.Saved==null && !capture.Active && capture.Written>0 &&
                    Directory.GetDirectories(root,"*.partial").Length==1,"cancel");
                Require(g.Reviewing && g.World.Tick==start-2 && g.Clock.Speed==speed,"error recovery");
                result.AppendLine("Invalid start/end/rate, IO failure, cancel after "+capture.Written+" ok");
            }
            Require(capture.Begin(start,stop,fps,width,locked,root),capture.Message);
            Require(!g.Seek(start) && !g.Branch() && !capture.Begin(start,stop,fps,width),"busy");
            while (capture.Active) await Task.Yield();
            int count=(stop-start)/(60/fps)+1;
            Require(capture.Saved!=null && capture.Written==count && capture.Count==count,capture.Message);
            Require(g.World.Tick==start-2 && g.Clock.Speed==speed && g.Clock.Paused,"return tick");
            Require(Vector3.Distance(g.Eye.Position,pose.Eye)<.001f &&
                Vector3.Distance(pose.Forward,g.Eye.Pose.Forward)<.0001f,"return view");
            Require(Directory.GetFiles(capture.Saved,"frame_*.png").Length==count &&
                File.Exists(Path.Combine(capture.Saved,"capture.json")),"disk count");
            result.AppendLine($"{example} {g.Options.Seed} {start}..{stop} {width}p wide {fps} Hz {count} frames camera={locked} {Path.GetFileName(capture.Saved)}");
            if (example==Example.Entry)
            {
                Require(g.Branch(),"child");
                var edit=new Intervention(Tool.Dig,g.World.Basin.Outlet,2,1);
                Require(g.World.Actions.Submit(edit),"edit");
                for (int i=0;i<12;i++) g.AdvanceOne();
                long parent=g.BranchPoint;
                Require(g.Review() && capture.Begin(parent,parent+12,15,1280,false,root),"child export");
                while (capture.Active) await Task.Yield();
                Require(capture.Saved!=null && capture.Written==4,"child files");
                result.AppendLine($"Branch {parent}..{parent+12} {Path.GetFileName(capture.Saved)}");
                g.ReturnToOriginal();
            }
            else g.ReturnToLive();
            Require(w==g.World && !g.Reviewing && !g.InBranch,"original");
            stamp.Check(w,true);
            File.WriteAllText(Path.Combine(root,"trial.txt"),result.ToString());
        }
        return result.ToString();
    }

    public static async Task<string> Wrap()
    {
        var g=Reset(6021);
        var w=g.World;
        var b=w.Basin;
        var history=g.History;
        Examples.Begin(g,Example.Flood);
        int peak=0;
        for (int i=0;i<1543;i++)
        {
            if (i==970) Examples.Begin(g,Example.Immersion);
            if (i==1220) Examples.Begin(g,Example.Rockfall);
            g.AdvanceOne();
            peak=Math.Max(peak,history.Bytes);
            if (i%48==0) await Task.Yield();
        }
        long start=history.First,stop=history.Last;
        int initial=w.Events.Count;
        var current=new State(w);
        Require(history.Trimmed && start>0 && stop==w.Tick && peak<=640L*1024*1024,"retention");
        Require(g.Review() && !g.Seek(start-1) && g.Seek(start),"old history");
        Require(w.Tick==stop && g.Clock.Tick==start,"separate times");
        long count=0;
        while(g.World.Tick<stop)
        {
            g.AdvanceOne();
            if (count++%51==0) await Task.Yield();
        }
        float depth=current.Check(g.World);
        Require(g.Clock.Tick==stop && g.World.Events.Count==initial,"wrap at end");
        g.ReturnToLive();
        current.Check(w,true);
        var msg=$"wrap 6021 {start}..{stop} replay {count} frames peak {peak/1048576f:F1}MiB, {initial} events {history.Marks.Count} marks max {depth*1000:F4} mm";
        File.AppendAllText("Artifacts/Playback.txt",msg+Environment.NewLine);
        return msg;
    }

    public static async Task<string> StateAtBirth()
    {
        var g=Reset();
        var w=g.World;
        Examples.Begin(g,Example.Immersion);
        for (int i=0;i<140;i++) g.AdvanceOne();
        Require(g.Review() && g.Seek(0) && g.World.Events.Count==0 && g.World.Pieces.LastAdded.Removed,"future piece");
        Require(g.Branch() && g.World.Tick==0 && g.World.Pieces.Count==w.Pieces.Count-2,"future count");
        var child=g.World;
        Examples.Begin(g,Example.Immersion);
        for (int i=0;i<64;i++) g.AdvanceOne();
        await Task.Yield();
        for (int i=0;i<2;i++)
        {
            var e=child.Events[i];
            var d=w.Events[i];
            Require(e.Kind==Occurrence.Entry && e.Source==d.Source && e.Tick==d.Tick &&
                Vector3.Distance(e.At,d.At)<.004f,"new placement incorrect");
        }
        g.ReturnToOriginal();
        return "no pre-birth bodies or effects, two fresh IDs, same entry ticks";
    }
}
