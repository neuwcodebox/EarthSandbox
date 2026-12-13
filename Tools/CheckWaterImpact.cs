using System;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckWaterImpact
{
    static SandboxGame Game => Object.FindAnyObjectByType<SandboxGame>();

    static void Place(SandboxGame g,Vector3 at)
    {
        var m=g.Input;
        m.Select(Tool.Stone);
        m.Settings.Radius=.56f;
        m.Settings.Power=4.5f;
        var ray=new Ray(at+Vector3.up*75,Vector3.down);
        m.Handle(ray,false,true,false);
        m.Handle(ray,false,false,true);
        if (g.World.Actions.Pending!=1) throw new Exception("Stone not queued");
    }

    public static string Dry()
    {
        var g=Game;
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        var b=w.Basin;
        for (int j=0;j<70;j++)
        {
            var q=b.Pier+new Vector3(-6-j%9,0,-6-j/9);
            q.y=b.Height(q.x,q.z);
            var target=g.Input.Trace(new Ray(q+Vector3.up*75,Vector3.down));
            if (!target.Valid || target.Water || target.Part!=null || b.Normal(q.x,q.z).y<.94f ||
                q.y<b.Lake.y+1.35f || w.Physics.CheckSphereApproximation(q)) continue;
            g.Eye.SetView(q+new Vector3(3,1.8f,-6),q+Vector3.up*.68f,47);
            Place(g,q);
            return $"dry land {q}, elevation {q.y-b.Lake.y:F2} m above lake";
        }
        throw new Exception("No clear dry site");
    }

    static bool CheckSphereApproximation(this PhysicsScene scene,Vector3 q)
    {
        var hits=new Collider[1];
        return scene.OverlapSphere(q+Vector3.up*1.6f,1,hits,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore)>0;
    }

    public static string VerifyDry()
    {
        var w=Game.World;
        int contact=0;
        for (int i=w.Events.First;i<w.Events.Count;i++)
        {
            var e=w.Events[i];
            if (e.Kind==Occurrence.Entry || e.Kind==Occurrence.Wash || e.Kind==Occurrence.BedHit)
                throw new Exception("Water event on land");
            if (e.Kind==Occurrence.Contact && e.Source==w.Actions.LastPlacement.Id) contact++;
        }
        if (contact==0 || Game.View.Sprays!=0) throw new Exception("Missing contact or unexpected spray");
        return $"{w.Tick} steps, {contact} dry contacts, no entry, no spray";
    }

    // Compare the water present in the four columns with what a body
    // experiences between samples on a sloping, freshly cut bank.
    static float Deepest(Basin b,Vector3 p)
    {
        int x=Mathf.FloorToInt(p.x);
        int z=Mathf.FloorToInt(p.z);
        float h=0;
        for (int i=0;i<4;i++)
            h=Mathf.Max(h,b.Water.Cells[Basin.Cell(x+(i&1),z+(i>>1))].Depth);
        return h;
    }

    public static async Task<string> Film(int seed)
    {
        var g=Game;
        var options=WorldOptions.Default;
        options.Seed=seed;
        g.Generate(options);
        g.Clock.Pause(true);
        g.SetRecording(false);
        var w=g.World;
        var b=w.Basin;
        g.Eye.Visit(w,Lookout.Village);
        for (int i=0;i<240;i++) g.AdvanceOne();
        w.Weather.Set(new Vector2(9,5),1,1);
        var foot=w.Settlement.Footing;
        var pivot=foot.Origin;
        w.Actions.Submit(new Intervention(Tool.Dig,pivot,1.93f,3.73f));
        int events=w.Events.Count;
        float mixed=0,near=0;
        int fields=0;
        string record="";
        float film=0,ghost=0,peak=0;
        Vector3 location=default;
        int airborne=0,mistakes=0,submerged=0,samples=0;
        var log=new StringBuilder();
        for (int tick=1;tick<=1440;tick++)
        {
            g.AdvanceOne();
            for (;events<w.Events.Count;events++)
            {
                var e=w.Events[events];
                if (e.Kind!=Occurrence.Entry && e.Kind!=Occurrence.BedHit && e.Kind!=Occurrence.Wash) continue;
                airborne++;
                float actual=Deepest(b,e.At);
                if (actual>Basin.Film) continue;
                if (mistakes++<4)
                    log.AppendLine($"{w.Tick} {e.Kind} {e.At:F2} depth {e.Depth:F4} max column {actual:F5} m");
            }
            if (tick%30!=0) continue;
            float local=0;
            for (int x=-36;x<=36;x++)
            for (int z=-36;z<=36;z++)
            {
                var p=pivot+new Vector3(.5f*x,0,.5f*z);
                float d=Deepest(b,p);
                float h=b.Sample(p).Depth;
                if (d>Basin.Film)
                {
                    fields++;
                    if (h-d>mixed)
                    {
                        mixed=h-d;
                        near=d;
                        record=$"tick {w.Tick} p {p:F2} ground {b.Height(p.x,p.z):F4} depth {h:F5} cells";
                        for (int j=0;j<4;j++)
                        {
                            int k=Basin.Cell(Mathf.FloorToInt(p.x)+(j&1),Mathf.FloorToInt(p.z)+(j>>1));
                            record+=$" {b.Water.Bed[k]:F3} + {b.Water.Cells[k].Depth:F4}";
                        }
                    }
                    continue;
                }
                if (d<=0) continue;
                local=Mathf.Max(local,h);
                samples++;
                if (h-d<=ghost) continue;
                location=p;
                ghost=h-d;
                film=d;
            }
            foreach (var p in w.Dynamics.Bodies)
                if (!p.Removed && p.InWater && p.Finish!=Finishing.Natural && Deepest(b,p.Position)<=Basin.Film) submerged++;
            peak=Mathf.Max(peak,local);
            if (tick%360==0)
                log.AppendLine($"{w.Tick} film only, deepest sample {local:F5}, occupied {w.Dynamics.Water.Displacement:F6}, awake {w.Dynamics.Awake}");
            await Task.Yield();
        }
        g.SetRecording(true);
        log.AppendLine($"{seed} {fields} pool samples, excess {mixed:F5} for {near:F5} m, {record}");
        log.AppendLine($"{seed} {samples} film samples, max {peak:F5}, excess {ghost:F5} at {location:F2} with {film:F5} m, thin centre flags {submerged}, events {mistakes}/{airborne} in film");
        if (samples==0 || ghost>.00001f || mistakes!=0) throw new Exception(log.ToString());
        return log.ToString();
    }

    public static async Task<string> Run()
    {
        var g=Game;
        var report=new StringBuilder();
        foreach (int seed in new[] {1729,4283})
        {
            var options=WorldOptions.Default;
            options.Seed=seed;
            g.Generate(options);
            Dry();
            for (int i=0;i<119;i++) g.AdvanceOne();
            await Task.Yield();
            report.AppendLine(seed+" "+VerifyDry());
            Vector3 first=default;
            for (int view=0;view<=1;view++)
            {
                g.Restart();
                g.Clock.Pause(true);
                var w=g.World;
                g.Eye.Visit(w,view==0 ? Lookout.Pier : Lookout.Coast);
                Place(g,w.Basin.Lake);
                int events=0,bed=0,index=0;
                float time=0,depth=0;
                double initial=w.Basin.Water.Volume();
                for (int j=0;j<275;j++)
                {
                    g.AdvanceOne();
                    while (index<w.Events.Count)
                    {
                        var e=w.Events[index++];
                        if (e.Source!=w.Actions.LastPlacement.Id) continue;
                        if (e.Kind==Occurrence.Entry)
                        {
                            events++;
                            time=e.Time;
                            depth=e.Depth;
                            if (Mathf.Abs(e.At.y-w.Basin.Lake.y)>.055f) throw new Exception("Crossing away from actual surface");
                        }
                        if (e.Kind==Occurrence.BedHit)
                        {
                            if (events==0 || e.Time<time) throw new Exception("Bed plume preceded entry");
                            bed++;
                        }
                    }
                    if (j%26==0) await Task.Yield();
                }
                var p=w.Actions.LastPlacement.Position;
                if (view==0) first=p;
                if (view==1 && Vector3.Distance(first,p)>.001f) throw new Exception($"View affected landing {first} -> {p}");
                if (events!=1 || bed==0 || depth<2) throw new Exception("Missing or duplicate event");
                double residual=w.Basin.Water.Volume()-initial-w.Basin.SpringVolume-w.Basin.Water.BoundaryVolume;
                report.AppendLine($"view {view} entry {time:F3}s bed hits={bed} point={p:F3}, water residual={residual:F4}m3");
            }
        }
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        return report.ToString();
    }
}
