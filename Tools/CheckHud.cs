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
        if (hits.Count==0 || hits[0].gameObject!=obj) throw new Exception($"Hit {(hits.Count==0 ? "nothing" : hits[0].gameObject.name)} instead of {path}");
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
