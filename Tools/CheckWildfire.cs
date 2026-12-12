using System;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckWildfire
{
    static SandboxGame Game => Object.FindAnyObjectByType<SandboxGame>();
    static Vector3 Root(Piece p) => p.Position-p.Node.up*(p.Size.y*.5f-.62f);

    public static string Wild()
    {
        var g=Game;
        g.Restart();
        g.Clock.Pause(true);
        Examples.Begin(g,Example.Wildfire);
        return Game.Eye.Position.ToString();
    }

    public static string Below()
    {
        var g=Game;
        var w=g.World;
        var at=Root(w.Forest.Focal);
        var eye=at+new Vector3(-4,0,2.4f);
        eye.y=w.Basin.Height(eye.x,eye.z)+.92f;
        g.Eye.SetView(eye,at+Vector3.up*.18f,53);
        return Game.Eye.Position.ToString();
    }

    public static string Above()
    {
        var g=Game;
        var w=g.World;
        var at=w.Forest.Focal.Origin;
        g.Eye.SetView(at+new Vector3(-16,29,19),at+new Vector3(4,1,1),52);
        return Game.Eye.Position.ToString();
    }

    public static async Task<string> Repeat()
    {
        var sb=new StringBuilder();
        var g=Game;
        var settings=g.Options;
        foreach (int seed in new[] {1729,4283,6021})
        {
            string first=null;
            for (int pass=0;pass<3;pass++)
            {
                var options=settings;
                options.Seed=seed;
                g.Generate(options);
                g.Clock.Pause(true);
                var w=g.World;
                if (pass==0) Examples.Begin(g,Example.Wildfire);
                else
                {
                    var p=w.Forest.Focal;
                    Vector3 point=Root(p);
                    var dir=new Vector3(1,0,.34f)*(pass==1 ? 1 : -1);
                    w.Actions.Submit(new Intervention(Tool.Wind,point,70,7){Direction=dir,Duration=24});
                    w.Actions.Submit(new Intervention(Tool.Heat,point,1.66f,1.39f){Target=p.Id,Duration=3.2f});
                    g.Eye.Visit(w,Lookout.Coast);
                }
                for (int j=1;j<=720;j++)
                {
                    g.AdvanceOne();
                    if (j%90==0) await Task.Yield();
                }
                int count=0;
                Vector2 offset=Vector2.zero;
                float total=0;
                var t=w.Thermal;
                foreach (int i in t.Marks)
                {
                    var c=t.Field(i);
                    if (c.Heat.Char<=.005f) continue;
                    total+=c.Heat.Char;
                    offset+=Thermal.Location(i)*c.Heat.Char;
                    count++;
                }
                var root=Root(w.Forest.Focal);
                offset=offset/Mathf.Max(.01f,total)-new Vector2(root.x,root.z);
                string state=$"t={w.Seconds:F1} active {t.Burning}/{t.LitPieces} scorched {count} mean {offset:F3} char {total:F3} cinders {t.Landed} smoke {t.Smoke.Count}";
                sb.AppendLine($"{seed} {(pass==0 ? "preset" : pass==1 ? "manual-away" : "reverse")} {state}");
                if (pass==1 && first!=state) throw new Exception(sb.ToString());
                first=state;
            }
        }
        g.Generate(settings);
        g.Clock.Pause(true);
        return sb.ToString();
    }
}
