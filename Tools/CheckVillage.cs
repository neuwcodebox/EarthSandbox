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
            log.AppendLine($"{seed} sites {w.Settlement.Plots.Length}, piers {feet} ({min:F3}..{max:F3}), trees in plots {trees}, free {w.Dynamics.Bodies.Count}, {w.ConstructionMs:F0} ms");
            if (trees>0 || feet!=preview.Length*6 || preview.Length==0 || w.Dynamics.Bodies.Count!=0)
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
        int errors=0;
        foreach (var p in w.Pieces.All)
        {
            if (p.Finish==Finishing.Natural || p.Variant!=0) continue;
            foreach (var q in w.Pieces.All)
            {
                if (q.Id<=p.Id || q.Finish==Finishing.Natural || q.Variant!=0) continue;
                if (!p.Collider.bounds.Intersects(q.Collider.bounds)) continue;
                if (Physics.ComputePenetration(p.Collider,p.Position,p.Rotation,q.Collider,q.Position,q.Rotation,
                    out var _,out float depth) && depth>.004f)
                {
                    if (++errors<=14) sb.AppendLine($"#{p.Id} {p.Finish} + #{q.Id} {q.Finish}: {depth:F3}");
                }
            }
        }
        return $"{errors} overlaps\n{sb}";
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

    public static string Rest()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        var sb=new StringBuilder();
        int escaped=0;
        for (int step=0;step<5;step++)
        {
            float vmax=0;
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
                vmax=Mathf.Max(vmax,p.Body.linearVelocity.magnitude);
            }
            sb.AppendLine($"{w.Seconds:F1}s awake {w.Dynamics.Awake} v {vmax:F2} folds {folds/2} escaped {escaped} events {w.Events.Count}");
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
