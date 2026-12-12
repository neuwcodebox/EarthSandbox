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
}
