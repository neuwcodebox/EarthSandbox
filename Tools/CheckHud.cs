using System;
using System.Collections.Generic;
using EarthSandbox;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using TMPro;
using Object=UnityEngine.Object;

public static class CheckHud
{
    static SandboxGame Game => Object.FindAnyObjectByType<SandboxGame>();
    static GameObject Find(string path) => GameObject.Find("Observation/"+path) ?? throw new Exception("Can't find "+path);

    static void Click(string path)
    {
        Canvas.ForceUpdateCanvases();
        var obj=Find(path);
        var rect=(RectTransform)obj.transform;
        var pointer=new PointerEventData(EventSystem.current)
        {
            position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(rect.rect.center)),
            button=PointerEventData.InputButton.Left,
        };
        var hits=new List<RaycastResult>();
        EventSystem.current.RaycastAll(pointer,hits);
        if (hits.Count==0 || hits[0].gameObject!=obj) throw new Exception($"Hit {(hits.Count==0 ? "nothing" : hits[0].gameObject.name)} instead of {path} at {pointer.position}, screen {Screen.width}x{Screen.height}");
        ExecuteEvents.Execute(obj,pointer,ExecuteEvents.pointerDownHandler);
        ExecuteEvents.Execute(obj,pointer,ExecuteEvents.pointerUpHandler);
        if (!ExecuteEvents.Execute(obj,pointer,ExecuteEvents.pointerClickHandler)) throw new Exception("Ignored "+path);
    }

    public static string Run()
    {
        var g=Game;
        g.Hud.SetVisible(true);
        g.Hud.Close();
        g.Clock.Pause(false);
        Click("Time/Pause");
        if (!g.Clock.Paused) throw new Exception("Clock didn't stop");
        long tick=g.Clock.Tick;
        Click("Time/Step");
        if (!g.Clock.Paused || g.Clock.Tick!=tick+1) throw new Exception("Expected one step");
        Click("Tools/Stone");
        g.Hud.Update();
        var icon=Find("Tools/Stone/Icon").GetComponent<CanvasRenderer>();
        if (icon==null || icon.GetMesh()==null || icon.GetMesh().vertexCount==0) throw new Exception("Missing tool drawing");
        var size=Find("Tool options/Parameter/Level").GetComponent<Slider>();
        size.value=1.65f;
        if (g.Input.Current!=Tool.Stone || Mathf.Abs(g.Input.Settings.Radius-1.65f)>.01f) throw new Exception("Tool size mismatch");
        return $"tool {g.Input.Current}, radius {g.Input.Settings.Radius} m, icons {icon.GetMesh().vertexCount} vertices, tick {tick} -> {g.Clock.Tick}";
    }

    public static string Audio()
    {
        var g=Game;
        g.Hud.SetVisible(true);
        g.Hud.Close();
        Click("Preferences/Settings");
        var items=Find("Settings").GetComponentsInChildren<Slider>();
        var sound=g.Sounds.Field;
        if (!g.Hud.Modal || !g.Clock.Paused || items.Length!=6) throw new Exception("Settings controls");
        float[] levels={sound.Master,sound.Background,sound.Effects};
        items[3].value=.34f;
        items[4].value=.13f;
        items[5].value=.91f;
        if (sound.Master!=.34f || sound.Background!=.13f || sound.Effects!=.91f) throw new Exception("Level binding");
        for (int j=0;j<3;j++) items[j+3].value=levels[j];
        return $"master {sound.Master}, ambient {sound.Background}, cues {sound.Effects}";
    }

    public static string Preview()
    {
        var g=Game;
        var w=g.World;
        Click("World/New world");
        var seed=Find("New Basin/Basin Design/Seed").GetComponent<TMP_InputField>();
        seed.text="2147483648";
        g.Hud.Update();
        if (Find("New Basin/Basin Design/세계 생성").GetComponent<Button>().interactable) throw new Exception("Invalid seed");
        seed.text="4283";
        g.Hud.Update();
        if (!g.Hud.Modal || g.World!=w || !g.Clock.Paused) throw new Exception("Preview changed simulation");
        return "Preview active, world remains "+g.Options.Seed;
    }

    public static string Create()
    {
        var g=Game;
        int id=g.World.Generation;
        Click("New Basin/Basin Design/세계 생성");
        if (g.Hud.Modal || g.World.Generation!=id+1 || g.Options.Seed!=4283) throw new Exception("Generation not applied");
        return $"created {g.World.Generation}";
    }

    public static async System.Threading.Tasks.Task<string> Thin()
    {
        var g=Game;
        g.Hud.SetVisible(true);
        g.Hud.Close();
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        var w=g.World;
        var p=w.Forest.Focal;
        w.Actions.Submit(new Intervention(Tool.Cut,p.Position-p.Node.up*(p.Size.y*.36f),.24f){Target=p.Id});
        w.Actions.Submit(new Intervention(Tool.Dig,w.Basin.Outlet,1.5f,1.53f));
        w.Actions.Submit(new Intervention(Tool.Rain,w.Basin.Lake,17,1){Duration=4});
        g.AdvanceOne();
        g.Eye.Visit(w,Lookout.Pines);
        g.Hud.Update();
        int frame=Time.frameCount;
        do { await System.Threading.Tasks.Task.Yield(); } while (Time.frameCount==frame);
        Click("World/New world");
        var sliders=Find("New Basin/Basin Design").GetComponentsInChildren<Slider>();
        sliders[2].value=0;
        g.Hud.Update();
        if (!Find("New Basin/Basin Design/식생만 적용").GetComponent<Button>().interactable) throw new Exception("No apply");
        return $"simulation {w.Tick}, physical trees {w.Forest.Trees.Count}, cut {p.Removed}";
    }

    public static string ApplyCover()
    {
        var g=Game;
        var w=g.World;
        var b=w.Basin;
        var h=b.Ground.ToArray();
        double water=b.Water.Volume();
        var tick=w.Tick;
        float shower=w.Weather.State.ShowerTime;
        int revision=w.Terrain.Revision, next=w.Actions.NextVariant;
        int size=w.Pieces.Count;
        int Count()
        {
            int count=0;
            foreach (var p in w.Forest.Trees)
                if (!p.Removed && p.Support==Fixing.Rooted && p.Kind==PieceKind.Tree) count++;
            return count;
        }
        var saved=w.Settlement.FrontWindow;
        int initial=Count();
        Click("New Basin/Basin Design/식생만 적용");
        int bare=Count();
        if (bare!=0 || w.Dynamics.Bodies.Count==0 || !saved.Attached || g.Hud.Modal)
            throw new Exception($"Trees {bare} bodies {w.Dynamics.Bodies.Count} window={saved.Attached}");
        var before=w.Pieces.LastAdded;
        g.Plant(.27f);
        int sparse=Count();
        g.Plant(WorldOptions.Default.TreeCover);
        int restored=Count();
        if (w.Pieces.Count!=size || restored!=initial || !before.Mobile)
            throw new Exception($"Restoration {size} {w.Pieces.Count} {restored}/{initial} mobile={before.Mobile}");
        for (int k=0;k<h.Length;k++) if (h[k]!=b.Ground[k]) throw new Exception("Planting sculpted the ground");
        if (g.World!=w || w.Tick!=tick || w.Terrain.Revision!=revision || water!=b.Water.Volume() ||
            w.Weather.State.ShowerTime!=shower || next!=w.Actions.NextVariant)
            throw new Exception("Changed experiment");
        return $"trees {initial} -> {bare} -> {sparse} -> {restored}, {size} objects, tick {tick} shower {shower:F3} terrain {revision} water {water:F4}";
    }

    public static string QuakeTool()
    {
        var g=Game;
        g.Hud.SetVisible(true);
        g.Generate(WorldOptions.Default);
        g.Hud.Update();
        g.Clock.Pause(true);
        Click("Tools/Quake");
        g.Hud.Update();
        var w=g.World;
        var input=g.Input;
        Vector3 point=w.Basin.Lake;
        Ray From(Vector3 p) => new Ray(p+Vector3.up*98,Vector3.down);
        input.Handle(From(point),false,true,false);
        input.Handle(From(point+Vector3.left*5),false,false,false);
        if (input.Proposed.Direction.x>-.999f) throw new Exception("Wrong uplift side");
        input.Cancel();
        if (w.Actions.Pending!=0) throw new Exception("Cancelled fault was queued");
        input.Handle(From(point),false,true,false);
        input.Handle(From(point+Vector3.right*4),false,false,true);
        if (w.Actions.Pending!=1 || w.Waves.Active) throw new Exception("Fault did not wait");
        var g1=w.Gauges;
        g1.Place(w,point+Vector3.right*22,Vector3.right);
        g1.Place(w,point+Vector3.right*74,Vector3.right);
        g1.Select(0);
        for (int k=0;k<34;k++) g.AdvanceOne();
        g.Eye.SetView(point+new Vector3(-34,26,-42),point+Vector3.right*23,54);
        return $"tick {w.Tick} revision {w.Terrain.Revision}";
    }

    public static string Charts()
    {
        var g=Game;
        Click("Explore/계측");
        g.Hud.Update();
        return "instruments open";
    }

    public static string Zoom()
    {
        var g=Game;
        Click("Instruments/Measurements/Range");
        var w=g.World;
        var taps=w.Gauges;
        var a=taps[0];
        var b=taps[1];
        if (a.End!=34 || b.End!=34 || !a.Read(3,out var near) || !b.Read(12,out var far))
            throw new Exception("Missing or advanced record");
        if (near.Air<120 || far.Air<42 || near.Air<=far.Air) throw new Exception("Missing pressure trace");
        return $"direct {near.Air:F2} / {far.Air:F2}, tick {a.End}";
    }

    public static string Section()
    {
        var g=Game;
        Click("Tools/Inspect");
        Click("Instruments/Measurements/지층 단면");
        var p=g.World.Basin.Lake;
        var ray=new Ray(p+Vector3.up*64,Vector3.down);
        g.Input.Handle(ray,false,true,false);
        g.Input.Handle(ray,false,false,true);
        g.Hud.Update();
        return "inspect station";
    }

    public static string Place()
    {
        var g=Game;
        Click("Observations/고정   P");
        var s=g.World.Gauges[2];
        if (s==null || s.Start!=34 || s.Latest.Depth<7) throw new Exception("Bad cross section");
        Click("Instruments/Measurements/Range");
        var old=s.Latest;
        g.AdvanceOne();
        if (s.End!=35 || s.Latest.Bed!=g.World.Basin.Height(s.Anchor.x,s.Anchor.z))
            throw new Exception("Stale after one step");
        return $"station C {s.Anchor:F2} {old.Depth:F3}->{s.Latest.Depth:F3}";
    }

    public static async System.Threading.Tasks.Task<string> LongGauge()
    {
        var g=Game;
        var s=g.World.Gauges[0];
        g.Hud.SetVisible(false);
        g.Eye.Visit(g.World,Lookout.Coast);
        for (int step=0;step<768;step++)
        {
            g.AdvanceOne();
            if (step%45==0) await System.Threading.Tasks.Task.Yield();
        }
        if (s.End!=g.Clock.Tick || s.End-s.First!=720 || s.Read(s.First-1,out _) ||
            !s.Read(s.End,out var v) || !s.Read(s.First,out _)) throw new Exception("Lost ring boundary");
        g.Hud.SetVisible(true);
        g.Hud.Update();
        await Awaitable.NextFrameAsync();
        Click("Instruments/Measurements/Station 0");
        Click("Instruments/Measurements/파동");
        return $"station A {s.First}..{s.End}, latest {v.Level:F3}";
    }

    public static string Weather()
    {
        Click("Tools/Inspect");
        Click("Explore/날씨");
        return "Weather opened";
    }

    public static string Storm()
    {
        var g=Game;
        Click("Weather/폭우");
        if (g.World.Weather.State.TargetRain<.9f) throw new Exception("Storm not applied");
        return $"new world {g.Options.Seed}, generation {g.World.Generation}, rain {g.World.Weather.State.TargetRain}";
    }

    public static async System.Threading.Tasks.Task<string> Recorded()
    {
        var g=Game;
        g.ReturnToLive();
        g.ReturnToOriginal();
        g.Hud.SetVisible(true);
        g.Hud.Close();
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        Examples.Begin(g,Example.Immersion);
        for (int i=0;i<252;i++)
        {
            g.AdvanceOne();
            if (i%32==0) await System.Threading.Tasks.Task.Yield();
        }
        var w=g.World;
        g.Hud.Update();
        Click("Explore/기록");
        g.Hud.Update();
        if (!g.Reviewing || g.World==w || !g.Clock.Paused || g.Clock.Tick!=72) throw new Exception("Open timeline");
        return $"{g.History.First}..{g.History.Last} at {g.World.Tick}";
    }

    public static string Marked()
    {
        var g=Game;
        Click("Timeline/Event 0");
        if (g.History.Marks[0].Kind!=Occurrence.Entry || g.Clock.Tick!=g.History.Marks[0].Tick-15) throw new Exception($"Not before entry: {g.Clock.Tick}");
        Click("Timeline/Next");
        bool beforeBed=false;
        foreach (var mark in g.History.Marks)
            if (mark.Kind==Occurrence.BedHit && g.Clock.Tick==mark.Tick-15) beforeBed=true;
        if (!beforeBed) throw new Exception("Not before bed");
        g.Hud.Update();
        var slide=Find("Timeline/Seek").GetComponent<Slider>();
        slide.value=72;
        Click("Time/Step");
        if (g.World.Tick!=73 || g.Clock.Tick!=73 || !g.Clock.Paused) throw new Exception("Frame advance");
        return "entry -> bed -> step 73";
    }

    public static string Frames()
    {
        var g=Game;
        Click("Timeline/프레임 출력");
        Find("Frames/In").GetComponent<Slider>().value=57;
        Find("Frames/Out").GetComponent<Slider>().value=94;
        if (g.Clock.Tick!=73 || !g.Hud.Modal) throw new Exception("Trim controls");
        return "0.95..1.56s";
    }

    public static async System.Threading.Tasks.Task<string> Export()
    {
        var g=Game;
        Click("Frames/PNG 저장");
        if (!g.Export.Active) throw new Exception("No export "+g.Export.Message);
        while (g.Export.Active) await System.Threading.Tasks.Task.Yield();
        if (g.Export.Written!=19 || g.Export.Saved==null || g.Clock.Tick!=73 || !g.Clock.Paused)
            throw new Exception("Output failure "+g.Export.Message+" count "+g.Export.Written);
        return g.Export.Saved;
    }

    public static async System.Threading.Tasks.Task<string> CancelExport()
    {
        var g=Game;
        var x=g.Export;
        if (x.Begin(-2,52,60,1280) || x.Active || string.IsNullOrEmpty(x.Message))
            throw new Exception("Accepted invalid range");
        if (x.Begin(55,80,30,1280,false,System.IO.Path.GetFullPath("Tools/CheckHud.cs")) || x.Active || string.IsNullOrEmpty(x.Message))
            throw new Exception("Path failure");
        string fail=x.Message;
        if (!x.Begin(31,190,60,1280)) throw new Exception(x.Message);
        while (x.Written<2 && x.Active) await System.Threading.Tasks.Task.Yield();
        Click("Rendering/Progress/출력 중지   Esc");
        if (x.Active || x.Saved!=null || x.Written>=x.Count || g.Clock.Tick!=73 || !g.Clock.Paused)
            throw new Exception("Failed to cancel");
        return fail+" | "+x.Message+" | tick "+g.Clock.Tick;
    }

    // Run after the reactivated toolbar has been drawn in the new player loop.
    public static string ForkEdit()
    {
        Click("Tools/Dig");
        Game.Hud.Update();
        if (Game.Input.Current!=Tool.Dig) throw new Exception("Edit tools unavailable");
        return "edited";
    }

    public static string Fork()
    {
        var g=Game;
        var report=GameObject.Find("Observation/Result");
        if (report) Click("Result/Close");
        Click("Timeline/여기서 분기");
        g.Hud.Update();
        if (g.Reviewing || !g.InBranch || g.Clock.Tick!=60) throw new Exception("Fork");
        return $"fork {g.World.Tick}";
    }

    public static string Source()
    {
        var g=Game;
        Click("Branch/분기 종료 · 원본");
        g.Hud.Update();
        if (g.InBranch || g.Reviewing || g.Clock.Tick!=252 || g.World.ReadOnly) throw new Exception("Return");
        return $"origin {g.World.Tick}";
    }
}
