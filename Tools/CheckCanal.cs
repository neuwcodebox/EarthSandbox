using System;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckCanal
{
    static SandboxGame Game=>Object.FindAnyObjectByType<SandboxGame>();

    public static string Close()
    {
        var game=Game;
        Examples.Begin(game,Example.Flood);
        var p=game.World.Basin.Outlet;
        return $"raising dam at {p:F2}";
    }

    public static string Open() => Breach(false);
    public static string Slot() => Breach(true);

    static string Breach(bool narrow)
    {
        var game=Game;
        var w=game.World;
        var b=w.Basin;
        var p=b.Outlet;
        var along=new Vector3(b.Shape.Channel(p.z+2)-b.Shape.Channel(p.z-2),0,4).normalized;
        var across=Vector3.Cross(along,Vector3.up);
        var a=p-across*2.3f;
        var end=p+across*2.3f;
        // The toes spread beyond the original brush after the fill relaxes.
        w.Actions.Submit(new Intervention(Tool.Dig,a,narrow ? 2.3f : 3.64f,narrow ? 3.8f : 3.08f) { Path=new [] {end} });
        return $"opening from {a} to {end}";
    }

    static double Discharge(Basin basin,float z)
    {
        float x=basin.Shape.Channel(z);
        double sum=0;
        for (int i=-17;i<=17;i++) sum-=basin.Water.Cells[Basin.Cell(x+i,z)].Z;
        return sum;
    }

    static SurfaceSample At(Basin b,float z) => b.Sample(new Vector3(b.Shape.Channel(z),0,z));

    public static Task<string> Run() => Observe(false);
    public static Task<string> Narrow() => Observe(true);

    static async Task<string> Observe(bool narrow)
    {
        var g=Game;
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        var b=w.Basin;
        var p=b.Outlet;
        var s=new StringBuilder();
        double initial=b.Water.Volume();
        double through=0, blocked=0, opened=0;
        float crest=-1e5f;
        float peakLoad=0,undisturbed=0;
        for (int n=0;n<=1800;n++)
        {
            if (n>0) g.AdvanceOne();
            var upper=At(b,p.z+6);
            var dam=At(b,p.z);
            var lower=At(b,p.z-7);
            var q=Discharge(b,p.z-5);
            if (n>300 && n<=480) through+=q/180;
            if (n>960 && n<=1200)
            {
                blocked+=q/240;
                crest=Mathf.Max(crest,upper.Level);
            }
            if (n>1380 && n<=1620) opened+=q/240;
            if (n%120==0 || n==1230 || n==1260)
                s.AppendLine($"{w.Seconds:F1}s up={upper.Level:F3} damD={dam.Depth:F3} dn={lower.Level:F3} Q={q:F3} m3/s bed={b.Height(p.x,p.z):F3} silt={lower.Silt:F6}");
            if (n==480) { undisturbed=upper.Level; Close(); }
            if (n>=1200) peakLoad=Mathf.Max(peakLoad,lower.Silt);
            if (n==1200) Breach(narrow);
            if (n%32==0) await Task.Yield();
        }
        double residual=b.Water.Volume()-initial-b.SpringVolume-b.Water.BoundaryVolume-w.Actions.WaterAdded-w.Weather.RainVolume;
        s.AppendLine($"seed {g.Options.Seed} mean Q={through:F3} -> {blocked:F3} -> {opened:F3} m3/s, peak={crest:F3}, residual={residual:F5} m3");
        var solids=w.Sediment;
        double carry=solids.Suspended(), fine=solids.FineBed();
        double real=0;
        for (int i=0;i<b.Ground.Length;i++) real+=(b.Ground[i]-b.Original[i])*.25;
        real+=w.Terrain.Excavated-w.Terrain.Imported;
        s.AppendLine($"solid m3 lift={solids.Lifted:F5} suspended={carry:F5} settled={solids.Settled:F5} exported={solids.Exported:F5} geometry={real:F5} film={fine:F5} residual={real+fine+carry+solids.Exported:F6} peakDownstream={peakLoad:P3} updates={solids.Published} slid={solids.Slid:F3}");
        s.AppendLine($"barrier={(Math.Abs(blocked)<Math.Abs(through) && opened>blocked && crest>undisturbed)}");
        return s.ToString();
    }
}
