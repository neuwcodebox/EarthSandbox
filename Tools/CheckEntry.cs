using EarthSandbox;
using UnityEngine;
using System;
using System.Text;
using System.Threading.Tasks;
using Object=UnityEngine.Object;

public static class CheckEntry
{
    static SandboxGame Reset(int seed)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var options=WorldOptions.Default;
        options.Seed=seed;
        g.Generate(options);
        g.Clock.Pause(true);
        return g;
    }

    static Intervention Set(SandboxGame g,string which)
    {
        var w=g.World;
        var b=w.Basin;
        var site=new Vector3(123,b.Height(123,85),85);
        bool lake=which=="water" || which=="air" || which=="skip" || which=="edge";
        var at=which=="edge"?new Vector3(-180,b.Height(-180,117),117):lake?b.Lake:site;
        float size=which=="air"?.13f:which=="large"?8:which=="skip"?.72f:2;
        float speed=which=="air"?26:13;
        float angle=which=="air"?46:which=="skip"?16:53;
        var action=new Intervention(Tool.Entry,at,size,speed)
            { Direction=Flight.Direction(new Vector3(1,0,-.25f),angle) };
        if (!w.Actions.Submit(action)) throw new Exception("Entry rejected");
        g.Eye.SetView(at+(lake?new Vector3(22,23,-36):new Vector3(-27,49,-52)),at,lake?56:49);
        return action;
    }

    static string Focus(string which)
    {
        var g=Reset(1729);
        var i=Set(g,which);
        return $"{which} {i.Point:F3} {i.Direction:F4} eye {g.Eye.Position:F2}";
    }
    public static string Dry() => Focus("dry");
    public static string Water() => Focus("water");
    public static string Air() => Focus("air");
    public static string Large() => Focus("large");
    public static string Sun()
    {
        var g=Reset(1729);
        Set(g,"water");
        g.Eye.Visit(g.World,Lookout.Pier);
        return g.Eye.Position.ToString();
    }

    // Fixed viewpoints let the camera observe the gas long after the last
    // fragment passes. Use the same launch as the ground and water checks.
    public static string Skyline(int seed,int wind,int view)
    {
        var g=Reset(seed);
        var w=g.World;
        if (wind!=0) w.Weather.Set(new Vector2(wind,1.49f),w.Weather.State.Overcast,0);
        Set(g,"water");
        var at=new Vector3(-7610,10506,1958);
        Vector3 offset=new Vector3(-300,140,-1270);
        float fov=50;
        switch(view)
        {
            case 1: offset=new Vector3(-1140,-1406,-6720); break;
            case 2: at=new Vector3(-27574,37993,6949);
                offset=new Vector3(-743,202,-2945); break;
            case 3: at=new Vector3(-3141,4346,841);
                offset=new Vector3(-74,44,-339); fov=64; break;
            case 4: at=new Vector3(-6400,11500,1600);
                offset=new Vector3(6490,-11462,-1600); fov=61; break;
            case 5: at=new Vector3(-9150,12800,2249);
                offset=new Vector3(-7130,-4110,-24100); fov=58; break;
        }
        g.Eye.SetView(at+offset,at,fov);
        return $"seed={seed} wind={wind} eye={g.Eye.Position:F1}";
    }

    // A point on the same gas column should not tear away from the preceding
    // strip under shear. Report the maximum separation in world metres.
    public static string Column()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        var path=w.Entry.Path;
        var sb=new StringBuilder();
        Condensation? previous=null;
        int count=0;
        float widest=0,at=0;
        for (int i=path.First;i<path.WakeCount;i++)
        {
            var q=path.Wake(i);
            if (q.Body!=1) continue;
            count++;
            if (previous.HasValue)
            {
                var a=previous.Value;
                if ((q.A.Position-a.B.Position).sqrMagnitude<.0001f)
                {
                    float gap=((q.A.Wind-a.B.Wind)*(w.Seconds-q.A.Time)).magnitude;
                    if (gap>widest) { widest=gap; at=q.A.Position.y; }
                }
            }
            previous=q;
            foreach (int layer in new[]{100,1000,4300,11000,19000,38000,70000})
                if (q.B.Position.y<=layer && q.A.Position.y>layer)
                    sb.AppendLine($"{layer}m wind={q.B.Wind:F2} light={q.B.Light:F3} age={w.Seconds-q.B.Time:F3}");
        }
        return $"{w.Tick} #1 {count} of {path.WakeCount} segments, max offset {widest:F3} at {at:F1} m\n"+sb;
    }

    public static async Task<string> Track()
    {
        var g=Reset(1729);
        var w=g.World;
        Set(g,"water");
        var log=new StringBuilder();
        int count=0;
        Vector3 drift=default;
        foreach (int step in new[]{1,128,241,355,404,466,520,569,598,609,616,617,618,623,629,648,709,800})
        {
            while (w.Tick<step) g.AdvanceOne();
            var frame=Time.frameCount;
            do { await Task.Yield(); } while (Time.frameCount<=frame);
            var q=w.Entry.Path;
            for (;count<q.WakeCount;count++)
            {
                var cell=q.Wake(count);
                if (cell.Body==1 && Mathf.Abs(cell.B.Position.y-11000)<100) drift=cell.B.Wind;
            }
            bool head=w.Entry.Lead(out var body);
            log.AppendLine($"{step} m {body.Height:F1} {body.Speed:F1} {body.Watts:E2} at {body.Position:F2} light {g.View.Glow:F3} ray {g.View.Illumination:F4} wind {drift:F1}");
        }
        System.IO.File.WriteAllText("Artifacts/FlightAngles.txt",log.ToString());
        return log.ToString();
    }

    public static string Preset()
    {
        var g=Reset(1729);
        Examples.Begin(g,Example.Entry);
        return g.Eye.Position.ToString();
    }

    // Fixed atmosphere and initial bed. Vary only how often control
    // returns to the outer clock. No terrain changes after the crossings.
    public static async Task<string> Temporal()
    {
        var result=new StringBuilder();
        foreach (int seed in new[]{1729,4283})
        {
            var g=Reset(seed);
            var w=g.World;
            var b=w.Basin;
            foreach (string test in new[]{"water","dry","edge","air","skip","large"})
            {
                var action=Set(g,test);
                w.Actions.CancelPending();
                Crossing baseline=default;
                int hits=0;
                foreach (int hz in new[]{60,240,480})
                {
                    var path=new FlightPath(b,w.Weather);
                    path.Launch(action,0);
                    Crossing last=default;
                    int water=0,land=0,lost=0;
                    double error=0;
                    for (int tick=1;tick<=360*hz && path.Active.Count>0;tick++)
                    {
                        path.Step(tick/(double)hz);
                        error=Math.Max(error,Math.Abs(path.Error));
                        foreach (var item in path.Changes)
                        {
                            if (item.Body.Primary) last=item;
                            if (item.Kind==Arrival.Water) water++;
                            if (item.Kind==Arrival.Ground) land++;
                            if (item.Kind==Arrival.Outside) lost++;
                        }
                    }
                    if (hz==60) { baseline=last; hits=land; }
                    if (path.Active.Count!=0 || !last.Body.Primary || last.Kind!=baseline.Kind || error>.001)
                        throw new Exception($"{seed}/{test}/{hz} primary {last.Kind}, mass error {error:E3}");
                    float delta=(last.At-baseline.At).magnitude;
                    double ms=(last.Time-baseline.Time)*1000;
                    double speed=last.Body.Speed-baseline.Body.Speed;
                    result.AppendLine($"{seed} {test} {hz} Hz {water}/{land}/{lost} dLand {land-hits} main {last.Kind} at {last.At:F2} s {last.Time:F6} diff {delta:F3}m {ms:F4}ms {speed:F4}m/s error {error:E2}");
                }
                await Task.Yield();
                System.IO.File.WriteAllText("Artifacts/EntryTemporal.txt",result.ToString());
            }
        }
        return result.ToString();
    }

    public static async Task<string> Boundary()
    {
        var sb=new StringBuilder();
        float[] unedited=null;
        for (int pass=0;pass<4;pass++)
        {
            var g=Reset(1729);
            var w=g.World;
            var b=w.Basin;
            if (pass==1) Set(g,"air");
            if (pass>=2)
            {
                var near=new Vector3(188,b.Height(188,182),182);
                w.Actions.Submit(new Intervention(Tool.Entry,near,2,13)
                    { Direction=Flight.Direction(Vector3.right,53) });
                if (pass==3) g.Eye.Visit(w,Lookout.Pier);
            }
            int lost=0,land=0;
            for (int i=1;i<=816;i++)
            {
                g.AdvanceOne();
                foreach (var h in w.Entry.Path.Changes)
                {
                    if (h.Kind==Arrival.Ground || h.Kind==Arrival.Outside)
                    {
                        sb.Append($" #{h.Body.Number}/{h.Kind} {h.At:F2}");
                        if (h.Kind==Arrival.Outside) lost++;
                        else land++;
                    }
                }
                if (i%45==0) await Task.Yield();
            }
            if (pass==0 || pass==2) unedited=b.Ground.ToArray();
            float difference=0;
            for (int k=0;k<b.Ground.Length;k++) difference=Mathf.Max(difference,Mathf.Abs(b.Ground[k]-unedited[k]));
            sb.AppendLine($"pass {pass} out {lost} land {land} max diff {difference} air mass {w.Entry.Path.Departed:F3}");
            if (pass==1 && difference>0 || pass>=2 && (land==0 || lost==0 || difference>.002f)) throw new Exception(sb.ToString());
        }
        return sb.ToString();
    }

    public static async Task<string> Compare()
    {
        var sb=new StringBuilder();
        foreach (var seed in new[]{1729,4283})
        foreach (var kind in new[]{"air","water","dry","edge"})
        {
            var g=Reset(seed);
            var w=g.World;
            var b=w.Basin;
            var e=w.Entry;
            var a=Set(g,kind);
            if (seed==4283) g.Eye.Visit(w,Lookout.Coast);
            var path=e.Path;
            double water=b.Water.Volume();
            double peakError=0,overfill=0;
            int peak=0,first=0,last=0,pulses=0;
            double firstVolume=0;
            float speed=0,deform=0;
            var results=new StringBuilder();
            for (int tick=1;tick<=816;tick++)
            {
                g.AdvanceOne();
                peak=Math.Max(peak,w.Dynamics.Awake);
                peakError=Math.Max(peakError,Math.Abs(path.Error));
                overfill=Math.Max(overfill,-e.Fines);
                if (first==0 && e.Excavated>0) { first=tick;firstVolume=e.Excavated; }
                if (e.Working>0) last=tick;
                if (w.Waves.Active) pulses++;
                for (int i=0;i<path.Changes.Count;i++)
                {
                    var h=path.Changes[i];
                    results.Append($" {h.Body.Number}:{h.Kind}@{h.Time:F6}");
                    if (h.Body.Primary) results.Append($" {h.At:F2}m {h.Body.Speed:F1}m/s {h.Body.Mass:F3}kg");
                }
                if (tick%48==0) await Task.Yield();
            }
            double residual=b.Water.Volume()-water+w.Thermal.HeldWater-b.SpringVolume-b.Water.BoundaryVolume-w.Weather.RainVolume;
            int escaped=0;
            foreach (var p in w.Dynamics.Bodies)
            {
                if (p.Removed || !p.Mobile) continue;
                if (!float.IsFinite(p.Position.sqrMagnitude+p.Body.linearVelocity.sqrMagnitude)) throw new Exception("Invalid body");
                speed=Mathf.Max(speed,p.Body.linearVelocity.magnitude);
                if (Basin.Contains(p.Position.x,p.Position.z) && p.Position.y<b.Height(p.Position.x,p.Position.z)-.5f) escaped++;
            }
            for (int k=0;k<b.Ground.Length;k++)
                deform=Mathf.Max(deform,Mathf.Abs(b.Ground[k]-b.Original[k]));
            sb.AppendLine($"{seed} {kind}{results}");
            sb.AppendLine($"wake {path.WakeCount} active {path.Active.Count} waves {pulses} air {path.AirWork:E2} water {path.WaterWork:E2} kg {path.Initial:F2} lost {path.Entrained:F3} outside {path.Departed:F3} landed {path.Landed:F3} error {peakError:E2}");
            sb.AppendLine($"cut {first}..{last} {firstVolume:F3}->{e.Excavated:F3}m3 airborne {e.Ballistic:F4} fill {e.Rebuilt:F4} fines {e.Fines:F5} overfill {overfill:F6} max deformation {deform:F2}m wet {e.Crossed} ground {e.Struck} bodies {peak} vmax {speed:F2} escaped {escaped} steam {w.Thermal.Evaporated:F3} water error {residual:F5}");
            System.IO.File.WriteAllText("Artifacts/EntryCheck.txt",sb.ToString());
            if (overfill>.001 || e.Working>0 || Math.Abs(e.Fines)>.001) throw new Exception(sb.ToString());
            if (peakError>.0001 || !float.IsFinite(deform) || Math.Abs(residual)>.35) throw new Exception(sb.ToString());
            if (kind=="air" && (e.Crossed+e.Struck!=0 || e.Excavated!=0 || e.Dispersed==0)) throw new Exception(sb.ToString());
            if (kind=="water" && (e.Wet.Time<=0 || e.Solid.Time<=e.Wet.Time)) throw new Exception(sb.ToString());
            if (kind=="dry" && (first==0 || first>=last || e.Excavated<=firstVolume || e.Ballistic<=0)) throw new Exception(sb.ToString());
        }
        return sb.ToString();
    }
}
