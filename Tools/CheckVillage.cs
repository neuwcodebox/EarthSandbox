using System;
using System.Text;
using UnityEngine;
using EarthSandbox;
using Object=UnityEngine.Object;

public static class CheckVillage
{
    public static string Sites()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var log=new StringBuilder();
        foreach (int seed in new[]{1729,4283,0,-1,6021,13931})
        {
            var o=WorldOptions.Default;
            o.Seed=seed;
            o.Settlement=1;
            o.Coast=seed==0 ? 1 : seed==-1 ? 0 : o.Coast;
            g.Generate(o);
            g.Clock.Pause(true);
            var w=g.World;
            var preview=Settlement.Plan(new Geography(o));
            float min=float.MaxValue,max=float.MinValue;
            int feet=0, trees=0;
            foreach (var p in w.Pieces.All)
            {
                if (p.Support==Fixing.Fixed && p.Kind==PieceKind.Concrete)
                {
                    float penetration=w.Basin.Height(p.Position.x,p.Position.z)+p.Size.y*.5f-p.Position.y;
                    min=Mathf.Min(min,penetration);
                    max=Mathf.Max(max,penetration);
                    feet++;
                    if (penetration<.04f) throw new Exception($"Unseated {seed} #{p.Id} {p.Position}");
                }
                if (p.Kind==PieceKind.Tree)
                {
                    var pos=p.Origin-p.Basis*Vector3.up*(p.Size.y*.5f);
                    if (w.Settlement.Cleared(pos.x,pos.z)) trees++;
                }
            }
            for (int j=0;j<preview.Length;j++)
            {
                var delta=preview[j]-w.Settlement.Plots[j];
                delta.y=0;
                if (delta.sqrMagnitude>.001f) throw new Exception("Preview discrepancy");
            }
            for (int i=0;i<30;i++) g.AdvanceOne();
            int overlaps=Overlaps(w,log);
            log.AppendLine($"{seed} overlaps {overlaps} sites {w.Settlement.Plots.Length}, piers {feet} ({min:F3}..{max:F3}), trees in plots {trees}, free {w.Dynamics.Bodies.Count}, {w.ConstructionMs:F0} ms");
            if (overlaps>0 || trees>0 || feet!=preview.Length*6 || preview.Length==0 || w.Dynamics.Bodies.Count!=0)
                throw new Exception(log.ToString());
        }
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        g.Eye.Visit(g.World,Lookout.Village);
        return log.ToString();
    }

    public static string Fit()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        g.Eye.Visit(w,Lookout.Village);
        var sb=new StringBuilder();
        int count=Overlaps(w,sb);
        return $"{count} overlaps\n{sb}";
    }

    static int Overlaps(Experiment w,StringBuilder log)
    {
        int errors=0;
        var built=new System.Collections.Generic.List<Piece>();
        foreach (var p in w.Pieces.All) if (p.Finish!=Finishing.Natural) built.Add(p);
        foreach (var p in built)
        foreach (var q in built)
        {
            if (q.Id<=p.Id || p.Variant!=q.Variant || !p.Collider.bounds.Intersects(q.Collider.bounds)) continue;
            if (Physics.ComputePenetration(p.Collider,p.Position,p.Rotation,q.Collider,q.Position,q.Rotation,
                out var _,out float depth) && depth>.004f)
            {
                if (++errors<=14)
                    log.AppendLine($"lot {p.Variant} #{p.Id} {p.Finish} + #{q.Id} {q.Finish} depth {depth:F4}");
            }
        }
        return errors;
    }

    public static string Bottom()
    {
        var w=Object.FindAnyObjectByType<SandboxGame>().World;
        var sb=new StringBuilder();
        int below=0;
        foreach (var p in w.Pieces.All)
        {
            if (p.Finish==Finishing.Natural || p.Removed) continue;
            float low=100,high=-100;
            foreach (var t in p.Shape.Hull)
            {
                var q=p.Node.TransformPoint(t);
                float gap=q.y-w.Basin.Height(q.x,q.z);
                low=Mathf.Min(low,gap);
                high=Mathf.Max(high,gap);
            }
            if ((p.Support!=Fixing.Fixed && low<-.004f) || high<-.005f)
                if (++below<=15) sb.AppendLine($"#{p.Id} {p.Kind} {p.Support} bottom {low:F2} top {high:F2} origin {p.Position}");
        }
        return $"{below} below bed\n{sb}";
    }

    // Match a secondary release to the nearest surface change.
    public static string Wake(int seed)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var settings=WorldOptions.Default;
        settings.Seed=seed;
        g.Generate(settings);
        Dig();
        var w=g.World;
        for (int k=0;k<785;k++) g.AdvanceOne();
        var p0=w.Settlement.Footing.Position;
        var heights=w.Basin.Ground;
        int n=Basin.GroundSide;
        var original=heights.ToArray();
        int previous=w.Dynamics.Awake,events=w.Events.Count;
        var sb=new StringBuilder();
        int revision=w.Terrain.Revision;
        int lastEdit=-1;
        float lastRange=0;
        Vector2 point=default;
        string tiles="";
        int wakes=0;
        for (int step=0;step<810;step++)
        {
            g.AdvanceOne();
            if (revision!=w.Terrain.Revision)
            {
                revision=w.Terrain.Revision;
                lastEdit=step;
                float best=float.MaxValue;
                tiles="";
                for (int j=0;j<heights.Length;j++)
                {
                    float height=heights[j];
                    if (height==original[j]) continue;
                    original[j]=height;
                    int x=j%n,z=j/n;
                    int tile=x/16+48*(z/16);
                    if (!tiles.Contains(" "+tile+" ")) tiles+=" "+tile+" ";
                    var p=new Vector2((x-n/2)*.5f,(z-n/2)*.5f);
                    float d=(p-new Vector2(p0.x,p0.z)).sqrMagnitude;
                    if (d>=best) continue;
                    best=d;
                    point=p;
                }
                lastRange=Mathf.Sqrt(best);
            }
            int awake=w.Dynamics.Awake;
            if (Mathf.Abs(awake-previous)>38 && ++wakes<42)
                sb.AppendLine($"{w.Tick} {previous}->{awake} events {w.Events.Count-events} terrain {step-lastEdit} ago, {point} d{lastRange:F2} tiles {tiles}");
            previous=awake;
            events=w.Events.Count;
        }
        return $"{seed} wake/sleep transitions {wakes} near {p0}\n"+sb;
    }

    // Diagnostic comparison of PhysX resting thresholds. Apply only after
    // the initial collapse so the pile and contact history start identically.
    public static string Pile(int seed,float threshold,float spin)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var settings=WorldOptions.Default;
        settings.Seed=seed;
        g.Generate(settings);
        Dig();
        var w=g.World;
        for (int k=0;k<516;k++) g.AdvanceOne();
        foreach (var p in w.Dynamics.Bodies)
        {
            if (!p.Mobile || p.Finish==Finishing.Natural) continue;
            p.Body.sleepThreshold=threshold;
            p.Body.angularDamping=spin;
        }
        string result=Rest();
        return $"seed {seed}, {threshold}, {spin}\n"+result;
    }

    public static string Rest()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        var sb=new StringBuilder();
        int escaped=0;
        for (int step=0;step<5;step++)
        {
            float vmax=0,spin=0,drift=0;
            int creeping=0,above=0;
            var initial=new Vector3[w.Pieces.Count];
            foreach (var p in w.Dynamics.Bodies) if (p.Mobile) initial[p.Id]=p.Body.worldCenterOfMass;
            int folds=0;
            for (int j=0;j<150;j++)
            {
                g.AdvanceOne();
                foreach (var p in w.Dynamics.Bodies)
                {
                    if (!p.Mobile) continue;
                    Vector3 at=p.Body.worldCenterOfMass;
                    if (!float.IsFinite(at.sqrMagnitude)) throw new Exception("Non-finite motion");
                    if (at.y<w.Basin.Height(at.x,at.z)-.25f) escaped++;
                }
            }
            foreach (var p in w.Dynamics.Bodies)
            {
                if (!p.Mobile) continue;
                if (p.Crease) folds++;
                spin=Mathf.Max(spin,p.Body.angularVelocity.magnitude);
                if (p.Id<initial.Length && initial[p.Id]!=Vector3.zero)
                {
                    float distance=Vector3.Distance(initial[p.Id],p.Body.worldCenterOfMass);
                    drift=Mathf.Max(drift,distance);
                    if (distance>.05f) creeping++;
                    if (p.Body.linearVelocity.sqrMagnitude>.1f*.1f) above++;
                }
                vmax=Mathf.Max(vmax,p.Body.linearVelocity.magnitude);
            }
            sb.AppendLine($"{w.Seconds:F1}s awake {w.Dynamics.Awake} v {vmax:F2} spin {spin:F2} drift {drift:F3} >5cm {creeping} >10cm/s {above} folds {folds/2} escaped {escaped} events {w.Events.Count}");
        }
        if (escaped!=0) throw new Exception(sb.ToString());
        return sb.ToString();
    }

    public static string Window() => Launch(true);
    public static string Steel() => Launch(false);
    static string Launch(bool window)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        var part=window ? w.Settlement.FrontWindow : w.Settlement.Column;
        var axis=w.Settlement.Axes[0];
        var at=part.Position;
        var eye=at+axis*new Vector3(1.77f,.91f,-4.16f);
        g.Eye.SetView(eye,at,51);
        var impact=new Intervention(Tool.Stone,at+axis*new Vector3(0,.3f,-3.45f),window ? .125f : .477f)
            {Direction=axis*Vector3.forward*14};
        w.Actions.Submit(impact);
        return $"# {part.Id} {part.Kind} mass {part.Mass:F1} target {at} eye {eye}";
    }

    // Shift the same input on the pane. Modes 2 and above inspect the facade before impact.
    public static string View(int angle,float dx,float dy,float radius)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        var glass=w.Settlement.FrontWindow;
        var axis=glass.Basis;
        var origin=w.Settlement.Plots[0];
        var point=glass.Origin+axis*new Vector3(dx,dy,0);
        Vector3 Local(float x,float y,float z) => origin+axis*new Vector3(x,y,z);
        switch (angle)
        {
            case 0: g.Eye.SetView(point+axis*new Vector3(.79f,.257f,-1.66f),point,46); break;
            case 1: g.Eye.SetView(point+axis*new Vector3(-.61f,.21f,1.31f),point,54); break;
            case 2: g.Eye.Visit(w,Lookout.Village); break;
            case 3: g.Eye.SetView(Local(3.8f,1.56f,-4.67f),Local(-.55f,1.38f,-2.49f),45); break;
            case 4: g.Eye.SetView(Local(-3.18f,1.49f,-3.77f),Local(-.36f,1.42f,-2.59f),57); break;
            case 5: g.Eye.SetView(Local(1.68f,1.57f,1.87f),Local(-1.38f,1.29f,-2.29f),61); break;
            case 6: g.Eye.SetView(Local(-4.42f,6.29f,-5.22f),Local(.81f,3.1f,-.65f),55); break;
            case 7: g.Eye.SetView(Local(.11f,-.78f,-5.62f),Local(3.2f,-1.03f,-2.49f),47); break;
            case 8: g.Eye.SetView(Local(-5.31f,1.28f,-2.28f),Local(-3.23f,1.6f,.37f),51); break;
            case 10: g.Eye.SetView(Local(.76f,1.66f,-2.03f),Local(-1.68f,.94f,.33f),61); break;
            case 11: g.Eye.SetView(Local(-1.12f,1.45f,1.88f),Local(-3.36f,1.51f,-.53f),55); break;
            case 9: g.Eye.SetView(Local(-1.59f,1.67f,-2.98f),Local(-1.42f,.38f,-2.46f),61); break;
        }
        if (radius>0)
            w.Actions.Submit(new Intervention(Tool.Stone,point+axis*new Vector3(0,.3f,-3.45f),radius)
                {Direction=axis*Vector3.forward*14});
        return $"window #{glass.Id} at {glass.Origin} eye {g.Eye.Position}";
    }

    public static string WindowStrike()
    {
        var game=Object.FindAnyObjectByType<SandboxGame>();
        game.Generate(WorldOptions.Default);
        Window();
        for (int tick=0;tick<36;tick++) game.AdvanceOne();
        string result=CheckPane();
        if (!game.World.Settlement.FrontWindow.Removed) throw new Exception("Pane intact. "+result);
        return result;
    }

    public static string CheckPane()
    {
        var w=Object.FindAnyObjectByType<SandboxGame>().World;
        var window=w.Settlement.FrontWindow;
        int shards=0;
        float mass=0;
        long tick=-1;
        Vector2 contact=default;
        for (int i=w.Events.First;i<w.Events.Count;i++)
        {
            var e=w.Events[i];
            if (e.Kind!=Occurrence.Contact || e.Target!=window.Id) continue;
            contact=Quaternion.Inverse(window.Basis)*(e.At-window.Origin);
            tick=e.Tick;
            break;
        }
        if (tick<0) throw new Exception("no contact");
        float max=0;
        foreach (var p in w.Pieces.All)
        {
            if (p.Removed || p.GrainId!=window.Id) continue;
            if (p.Fragment) shards++;
            max=Mathf.Max(max,Vector2.Distance(contact,p.PaneCrack));
            mass+=p.Mass;
            if (!float.IsFinite(p.Position.sqrMagnitude)) throw new Exception("non-finite position");
        }
        float error=Mathf.Abs(1-mass/window.Mass);
        var result=$"{tick} hit {contact:F4}, stress {window.PaneCrack.z:F3}, shards {shards}, origin error {max:F5} m, mass error {error*100:F6}%";
        if (error>.001f || window.PaneCrack.z>0 && max>.001f || window.Removed && shards<2) throw new Exception(result);
        return result;
    }

    public static string Dig()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        g.Eye.Visit(w,Lookout.Village);
        var p=w.Settlement.Footing;
        w.Actions.Submit(new Intervention(Tool.Dig,p.Origin,1.93f,3.73f));
        return $"excavating #{p.Id} {p.Position} eye {g.Eye.Position}";
    }

    // Run just the rainfall source, before any lateral flow can bring water
    // back under a cabin, and check its ledger independently of the solver.
    public static string Gutter()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var report=new StringBuilder();
        foreach (int seed in new[]{1729,4283,6021})
        {
            var options=WorldOptions.Default;
            options.Seed=seed;
            options.Settlement=1;
            g.Generate(options);
            g.Clock.Pause(true);
            var w=g.World;
            var grid=w.Basin.Water;
            var air=w.Weather;
            double initial=grid.Volume();
            var before=grid.Cells.ToArray();
            air.Set(new Vector2(4,2),1,1);
            for (int tick=1;tick<=32;tick++) air.Step(tick,SimulationClock.StepSeconds);
            var expected=new int[before.Length];
            int roofs=0,max=0;
            for (int k=0;k<before.Length;k++)
            {
                int outlet=air.Roofs.Outlet(k);
                if (outlet<0) continue;
                if (grid.Cells[k].Depth!=before[k].Depth) throw new Exception($"Rain under roof {seed} {k}");
                max=Mathf.Max(max,++expected[outlet]);
                roofs++;
            }
            double delivered=0;
            for (int k=0;k<expected.Length;k++)
            {
                if (expected[k]==0) continue;
                double amount=grid.Cells[k].Depth-before[k].Depth;
                if (amount<=0 || air.Roofs.Outlet(k)>=0) throw new Exception("Missing eave "+k);
                delivered+=amount;
            }
            double error=grid.Volume()-initial-air.RainVolume;
            if (Math.Abs(error)>.0001 || roofs<1 || max<2) throw new Exception("Discrepant runoff");
            report.AppendLine($"{seed} runoff {roofs} cells, max concentration {max}, added {air.RainVolume:F4}, outlets {delivered:F5} m3, residual {error:E3} m3");
        }
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        return report.ToString();
    }

    public static string Cover()
    {
        var w=Object.FindAnyObjectByType<SandboxGame>().World;
        var a=w.Weather;
        var s=w.Settlement;
        if (s.Plots.Length==0) throw new Exception("Choose a world with a cabin");
        var origin=s.Plots[0];
        var dir=s.Axes[0];
        var here=origin+dir*new Vector3(-1.55f,1.58f,-.56f);
        var away=origin+dir*new Vector3(-1.55f,1.58f,-7);
        bool inside=a.Roofs.Overhead(here);
        bool outside=a.Roofs.Overhead(away);
        int inner=Basin.Cell(here.x,here.z);
        int drain=a.Roofs.Outlet(inner);
        Vector2 outlet=drain>=0 ? Basin.XZ(drain) : default;
        Vector3 local=Quaternion.Inverse(dir)*(new Vector3(outlet.x,origin.y,outlet.y)-origin);
        int seats=0,exposed=0;
        double table=0,steps=0;
        foreach (var p in w.Pieces.All)
        {
            if (p.Removed || !p.Wood || p.Finish==Finishing.Natural) continue;
            var pos=Quaternion.Inverse(dir)*(p.Position-origin);
            if (Mathf.Abs(pos.x)>4 || pos.z>3 || pos.z< -10) continue;
            if (pos.z< -4)
            {
                exposed++;
                steps+=p.Moisture;
            }
            if (pos.z> -2.1f && Mathf.Abs(pos.x)<2.9f && pos.y>.024f && pos.y<1.1f)
            {
                seats++;
                table+=p.Moisture;
            }
        }
        int cells=0,recaptured=0;
        for (int i=0;i<Basin.Side*Basin.Side;i++)
        {
            int j=a.Roofs.Outlet(i);
            if (j<0) continue;
            cells++;
            if (a.Roofs.Outlet(j)>=0) recaptured++;
        }
        table/=Math.Max(1,seats);
        steps/=Math.Max(1,exposed);
        string message=$"{w.Tick} inside {inside} outside {outside} drain {drain} local {local:F2} redirected {cells} to covered {recaptured} table {seats} wet {table:F3} stair {exposed} wet {steps:F3} input {a.RainVolume:F4}";
        if (w.Settlement.Footing.Attached && (!inside || outside || drain<0 || local.z<3 || recaptured>0 ||
            w.Tick>290 && a.State.Rain>.98f && (seats<1 || exposed<1 || table>.25 || steps<.81)))
            throw new Exception(message);
        return message;
    }

    public static string Status()
    {
        var w=Object.FindAnyObjectByType<SandboxGame>().World;
        var v=w.Settlement;
        int fragments=0,glass=0,metal=0,concrete=0,timber=0;
        float peak=0;
        foreach (var p in w.Dynamics.Bodies)
        {
            if (!p.Mobile) continue;
            if (p.Fragment) fragments++;
            if (p.Kind==PieceKind.Glass) glass++;
            if (p.Kind==PieceKind.Metal) metal++;
            if (p.Kind==PieceKind.Concrete) concrete++;
            if (p.Wood) timber++;
            peak=Mathf.Max(peak,p.Body.linearVelocity.magnitude);
        }
        return $"t {w.Seconds:F2} column {v.Column.Damage:F3} failed {v.Column.Removed} glass {v.FrontWindow.Damage:F3} failed {v.FrontWindow.Removed} timber {timber} glass {glass} metal {metal} concrete {concrete} fragments {fragments} vmax {peak:F1}m/s";
    }
}
