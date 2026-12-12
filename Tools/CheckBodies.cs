using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;

// Drive the ordinary input queue at fixed steps. The box equilibrium probe is independent of the placement tools.
public static class CheckBodies
{
    static SandboxGame Restart()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Restart();
        g.Clock.Pause(true);
        return g;
    }

    static async Task Step(SandboxGame g,int count)
    {
        for (int i=1;i<=count;i++)
        {
            g.Clock.SingleStep(g.World.Step);
            if (i%30==0) await Task.Yield();
        }
    }

    static void Events(Experiment w,StringBuilder s)
    {
        s.AppendLine($"tick {w.Tick} dynamic {w.Dynamics.Bodies.Count}, awake {w.Dynamics.Awake} signals {w.Events.Count}");
        for (int i=w.Events.First;i<Mathf.Min(20,w.Events.Count);++i)
        {
            var e=w.Events[i];
            s.AppendLine($" {e.Time:F3}s #{e.Source} {e.Kind} at {e.At:F2} v {e.Motion.magnitude:F2}m/s");
        }
    }

    public static async Task<string> Draft()
    {
        var g=Restart();
        var world=g.World;
        var b=world.Basin;
        var s=new StringBuilder();
        double initial=b.Water.Volume();
        var box=world.Dynamics.Spawn(PieceKind.Board,b.Lake+Vector3.up*.25f,new Vector3(2,.5f,.5f),Quaternion.identity);
        box.Body.constraints=RigidbodyConstraints.FreezeRotation;
        box.Body.mass=300;
        for (int j=0;j<10;j++)
        {
            await Step(g,60);
            var level=b.Sample(box.Position).Level;
            float draft=level-(box.Position.y-.25f);
            s.AppendLine($"{j+1}s draft={draft:F4}m level={level:F4} v={box.Body.linearVelocity.y:F4} vol={box.Submerged:F4}m3");
        }
        double balance=b.Water.Volume()-initial-b.SpringVolume-b.Water.BoundaryVolume;
        s.AppendLine($"water residual={balance:F5} displaced={world.Dynamics.Water.Displacement:F5}");
        Events(world,s);
        return s.ToString();
    }

    public static string DropSetup()
    {
        var g=Restart();
        var w=g.World;
        var lake=w.Basin.Lake;
        g.Eye.SetView(lake+new Vector3(-5,2.4f,-12),lake+new Vector3(0,1,0));
        w.Actions.Submit(new Intervention(Tool.Stone,lake+new Vector3(-2,5.6f,0),.8f)
            { Rotation=Quaternion.Euler(0,29,0) });
        w.Actions.Submit(new Intervention(Tool.Log,lake+new Vector3(2,5.6f,0),1.64f)
            { Rotation=Quaternion.Euler(14,39,74) });
        return $"pending {w.Actions.Pending} stage {lake.y:F3}";
    }

    public static async Task<string> Drop()
    {
        DropSetup();
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        var s=new StringBuilder();
        int id=w.Pieces.Count;
        for (int j=0;j<16;j++)
        {
            await Step(g,j<10 ? 12 : 54);
            var stone=w.Pieces[id];
            var log=w.Pieces[id+1];
            s.AppendLine($"{w.Seconds:F2}s stone {stone.Position.y:F3}m {stone.Body.linearVelocity.y:F2}m/s log {log.Position.y:F3}m {log.Body.linearVelocity.y:F2}m/s submerged {log.Submerged/log.Volume:P0} pitch {log.Node.up.y:F3}");
        }
        Events(w,s);
        return s.ToString();
    }

    public static async Task<string> Joint()
    {
        var g=Restart();
        var w=g.World;
        var s=new StringBuilder();
        var main=w.Pieces.Headstone;
        var p=main.Origin-Vector3.up*main.Size.y*.5f;
        g.Eye.Visit(w,Lookout.Cliff);
        w.Actions.Submit(new Intervention(Tool.Dig,p+Vector3.right*1.58f,1.14f,.75f));
        await Step(g,30);
        s.AppendLine($"minor {main.Support} {main.SupportedFraction:P1} {main.Position:F2}");
        w.Actions.Submit(new Intervention(Tool.Dig,p+new Vector3(1.38f,0,0),3.13f,3.8f));
        for (int j=0;j<16;j++)
        {
            await Step(g,18);
            s.AppendLine($"{w.Seconds:F2} {main.Support} {main.Position:F2} angle {Quaternion.Angle(main.Rotation,main.Basis):F1}");
        }
        Events(w,s);
        return s.ToString();
    }

    public static async Task<string> Pier()
    {
        var g=Restart();
        var w=g.World;
        var s=new StringBuilder();
        g.Eye.SetView(w.Basin.Pier+new Vector3(16,3,-12),w.Pieces.PierEnd.Position-Vector3.right*5);
        Vector3 p=default;
        int k=0;
        foreach (var item in w.Pieces.All)
            if (item.Kind==PieceKind.Post && k++==6) { p=item.Position; break; }
        w.Actions.Submit(new Intervention(Tool.Dig,p,1.51f,3));
        for (int j=0;j<6;j++)
        {
            await Step(g,30);
            float max=0;
            foreach (var item in w.Pieces.All) max=Mathf.Max(max,item.Deflection);
            s.AppendLine($"{w.Seconds:F2} max sag {max:F3} bodies {w.Dynamics.Bodies.Count}");
        }
        Events(w,s);
        return s.ToString();
    }
}
