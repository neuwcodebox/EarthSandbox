using System;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckCover
{
    static SandboxGame Game => Object.FindAnyObjectByType<SandboxGame>();

    static Vector3 Site(Experiment w,float x,float z,float offset)
    {
        var at=w.Forest.Focal.Origin+new Vector3(x,0,z);
        at.y=w.Basin.Height(at.x,at.z)+offset;
        return at;
    }

    static async Task<string> Start(bool rain)
    {
        var g=Game;
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        var centre=Site(w,-2.67f,1.14f,0);
        var eye=Site(w,-5.7f,4.41f,2.81f);
        g.Eye.SetView(eye,centre,45);
        if (rain) w.Actions.Submit(new Intervention(Tool.Rain,centre,52,1){Duration=3.4f});
        w.Actions.Submit(new Intervention(Tool.Wind,centre,45,9)
            { Duration=9, Direction=new Vector3(0,0,1) });
        for (int i=1;i<=240;i++)
        {
            g.AdvanceOne();
            if (i%60==0) await Task.Yield();
        }
        w.Actions.Submit(new Intervention(Tool.Dig,centre,1.62f,1.33f));
        g.AdvanceOne();
        for (int i=w.Events.Count-1;i>=w.Events.First;i--)
        {
            var e=w.Events[i];
            if (e.Kind!=Occurrence.Excavate) continue;
            float height=w.Basin.Height(centre.x,centre.z);
            if (height>=centre.y-1.29f || rain && e.Wetness<.53f || !rain && e.Wetness>.23f)
                throw new Exception($"unexpected excavation at {centre} bed={height} film={e.Wetness}");
            return $"time {w.Seconds:F3} centre {centre:F3} bed {height:F3} water {w.Basin.Sample(centre).Depth:F3} wet {e.Wetness:F3} wind {e.Wind:F2}";
        }
        throw new InvalidOperationException("Missing excavation");
    }
    public static Task<string> Wet() => Start(true);
    public static Task<string> Dry() => Start(false);

    public static string Upright()
    {
        var g=Game;
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        var eye=Site(w,-5.7f,4.41f,.51f);
        var centre=Site(w,-2.67f,1.14f,.38f);
        g.Eye.SetView(eye,centre,43);
        w.Actions.Submit(new Intervention(Tool.Wind,centre,45,13)
            { Duration=4, Direction=new Vector3(0,0,1) });
        return $"{eye} toward {centre}";
    }
}
