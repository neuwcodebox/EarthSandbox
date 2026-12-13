using System;
using System.Collections.Generic;
using System.Text;
using System.IO;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckSound
{
    const int Rate=48000;
    static async Task<string> Record(string tag,Example example,int length)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        var w=g.World;
        Vector3 ear,right;
        if (tag.StartsWith("Rain") || tag=="Pane" || tag=="Steel" || tag=="Column")
        {
            var cabin=w.Settlement;
            var axis=cabin.Axes[0];
            if (tag.StartsWith("Rain"))
            {
                w.Weather.Set(new Vector2(8,3),1,1);
                float z=tag=="RainInside" ? -.56f : -7;
                ear=cabin.Plots[0]+axis*new Vector3(-1.55f,1.58f,z);
                if (w.Weather.Roofs.Overhead(ear)!=(tag=="RainInside")) throw new Exception("Overhead check");
            }
            else
            {
                var at=tag=="Pane" ? cabin.FrontWindow.Position : cabin.Column.Position;
                ear=at+axis*new Vector3(1.77f,.91f,-4.16f);
                var impact=new Intervention(Tool.Stone,at+axis*new Vector3(0,.3f,-3.45f),tag=="Pane" ? .125f : .477f)
                    {Direction=axis*Vector3.forward*14};
                if (tag=="Column")
                    impact=new Intervention(Tool.Stone,at+axis*new Vector3(3.45f,.30f,-.08f),.217f)
                        {Direction=axis*Vector3.left*14};
                w.Actions.Submit(impact);
            }
            right=axis*Vector3.right;
        }
        else
        {
            Examples.Begin(g,example);
            ear=tag=="Dive" ? w.Basin.Lake+new Vector3(-2,-1.1f,-7) : g.Eye.Position;
            right=g.Eye.Lens.transform.right;
        }
        var bus=new AudioBus(g.Sounds.Library);
        var field=new Hearing(bus);
        var cues=new HashSet<int>();
        var notes=new StringBuilder("tick,sequence,type,sample,time,arrival,delta,volume,pan,filter,echo\n");
        field.OnCue=cue=>
        {
            if (!cues.Add(cue.Sequence*2+(cue.Echo?1:0))) throw new Exception("Repeated "+cue.Sequence);
            var e=w.Events[cue.Sequence];
            notes.AppendLine($"{w.Tick},{cue.Sequence},{e.Kind},{cue.Sample},{e.Time:F4},{cue.Arrival:F4},{cue.Arrival-e.Time:F4},{cue.Volume:F4},{cue.Pan:F4},{cue.Brightness:F4},{(cue.Echo?1:0)}");
        };
        field.Listen(w,ear,right,1);
        float peak=0;
        double square=0;
        var block=new float[2*Rate/60];
        int size=block.Length*length*2;
        using (var wav=new BinaryWriter(File.Open("Artifacts/Field"+tag+".wav",FileMode.Create)))
        {
            wav.Write(Encoding.ASCII.GetBytes("RIFF"));
            wav.Write(36+size);
            wav.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            wav.Write(16);
            wav.Write((short)1);
            wav.Write((short)2);
            wav.Write(Rate);
            wav.Write(4*Rate);
            wav.Write((short)4);
            wav.Write((short)16);
            wav.Write(Encoding.ASCII.GetBytes("data"));
            wav.Write(size);
            for (int i=0;i<length;i++)
            {
                g.AdvanceOne();
                // Follow the first real breakup at a known offset. The observer
                // at ground level can be minutes away from hearing this cue.
                if (tag=="Breakup" && w.Entry.Blooms.Count>0)
                    ear=w.Entry.Blooms[0].At+new Vector3(0,0,240);
                field.Listen(w,ear,right,1);
                bus.Render(block,2,Rate);
                foreach (var v in block)
                {
                    if (float.IsNaN(v) || Mathf.Abs(v)>1) throw new Exception("Out of range");
                    peak=Mathf.Max(peak,Mathf.Abs(v));
                    square+=v*v;
                    wav.Write((short)(v*32767));
                }
                if (i%44==15) await Task.Yield();
            }
        }
        field.Listen(w,ear,right,0);
        bus.Render(block,2,Rate);
        foreach (var v in block) if (v!=0) throw new Exception("Uncancelled cue");
        File.WriteAllText("Artifacts/Field"+tag+".csv",notes.ToString());
        return $"{tag}: {w.Events.Count} emissions, {field.Direct}+{field.Echoes} direct+reflected, pending {field.Pending} dropped {field.Absorbed}/{bus.Rejected}, peak {peak:F3}, rms {Math.Sqrt(square*2/size):F4}";
    }

    public static async Task<string> Cabin()
    {
        var log=new StringBuilder();
        foreach (var tag in new[]{"RainInside","RainOutside","Pane","Steel","Column"})
            log.AppendLine(await Record(tag,default,tag.StartsWith("Rain") ? 398 : 155));
        File.WriteAllText("Artifacts/CabinAudio.txt",log.ToString());
        return log.ToString();
    }

    public static async Task<string> Mixes()
    {
        var log=new StringBuilder();
        log.AppendLine(await Record("Rock",Example.Rockfall,625));
        log.AppendLine(await Record("Wood",Example.Pier,380));
        log.AppendLine(await Record("Fire",Example.Wildfire,530));
        log.AppendLine(await Record("Storm",Example.Storm,420));
        log.AppendLine(await Record("Air",Example.Immersion,310));
        log.AppendLine(await Record("Dive",Example.Immersion,310));
        log.AppendLine(await Record("Sky",Example.Entry,926));
        File.WriteAllText("Artifacts/Mixes.txt",log.ToString());
        return log.ToString();
    }

    public static async Task<string> Distance()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        var w=g.World;
        Examples.Begin(g,Example.Immersion);
        var ear=w.Basin.Lake+new Vector3(-2,2,-9);
        var far=ear+new Vector3(100,33,-64);
        var monitors=new Hearing[3];
        var signals=new List<Cue>[3];
        for (int j=0;j<3;j++)
        {
            int id=j;
            monitors[j]=new Hearing(new AudioBus(g.Sounds.Library));
            signals[j]=new List<Cue>();
            monitors[j].OnCue=q=>{ if (!q.Echo && q.Sample==Sound.Plunge) signals[id].Add(q); };
        }
        for (int tick=0;tick<270;tick++)
        {
            for (int j=0;j<3;j++)
            {
                var pos=j==0 || j==2 && (tick<73 || tick>123) ? ear : far;
                monitors[j].Listen(w,pos,Vector3.right,1);
            }
            g.AdvanceOne();
            if (tick%43==0) await Task.Yield();
        }
        var log=new StringBuilder();
        foreach (var r in signals)
        {
            log.Append(r.Count+" entry events, ");
            var keys=new HashSet<int>();
            foreach (var cue in r)
            {
                if (!keys.Add(cue.Sequence)) throw new Exception("Duplicate after move");
                var e=w.Events[cue.Sequence];
                log.Append($"#{cue.Sequence} {cue.Arrival-e.Time:F4}s gain {cue.Volume:F2} ");
            }
            log.AppendLine();
        }
        if (signals[0].Count==0 || signals[1].Count==0 || signals[0][0].Arrival+.2f>=signals[1][0].Arrival)
            throw new Exception("Expected travel delay");
        return log.ToString();
    }

    public static async Task<string> Transients()
    {
        var log=new StringBuilder();
        foreach (var probe in new[]{("Sky",Example.Entry,970),("Breakup",Example.Entry,770),("Burst",Example.Blast,602)})
        {
            log.AppendLine(await Record(probe.Item1,probe.Item2,probe.Item3));
            int onsets=0,air=0;
            foreach(var line in File.ReadLines("Artifacts/Field"+probe.Item1+".csv"))
            {
                if (line.Contains(",Passage,")) throw new Exception("Flight sample generated a clap");
                if (line.Contains(",Flash,Clap,")) air++;
                if (line.Contains(",Clap,")) { onsets++; log.AppendLine(line); }
            }
            if (probe.Item1=="Breakup" && air==0) throw new Exception("Missing breakup report");
            if (onsets==0 || probe.Item2==Example.Blast && onsets!=1)
                throw new Exception("Unexpected number of primary reports "+onsets);
        }
        return log.ToString();
    }

    public static Task<string> Sky() => Record("Sky",Example.Entry,926);
    public static Task<string> Rock() => Record("Rock",Example.Rockfall,625);
}
