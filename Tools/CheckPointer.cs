using System;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckPointer
{
    public static string Run()
    {
        var game=Object.FindAnyObjectByType<SandboxGame>();
        game.Restart();
        game.Clock.Pause(true);
        var w=game.World;
        var input=game.Input;
        var point=w.Basin.Lake;
        Ray From(Vector3 p) => new Ray(p+Vector3.up*98,Vector3.down);
        var ray=From(point);
        var outside=From(new Vector3(207,2,1));
        int initial=w.Pieces.Count;
        input.Select(Tool.Stone);
        input.Handle(ray,false,true,false);
        input.Handle(ray,true,false,true);
        input.Handle(ray,false,true,false);
        input.Cancel();
        input.Handle(ray,false,false,true);
        input.Handle(ray,false,true,false);
        input.Handle(outside,false,false,true);
        input.Handle(ray,true,true,false);
        input.Handle(ray,false,false,true);
        if (w.Actions.Pending!=0) throw new Exception("A cancelled gesture committed");
        input.Handle(ray,false,true,false);
        var expected=input.Proposed;
        if (!input.Hover.Water) throw new Exception("Missed free surface");
        input.Handle(ray,false,false,true);
        if (w.Actions.Pending!=1 || w.Pieces.Count!=initial) throw new Exception("Paused queue leaked");
        game.Clock.SingleStep(w.Step);
        var body=w.Pieces[initial];
        if (w.Actions.Pending!=0 || body==null || body.Kind!=PieceKind.Rock ||
            Vector3.Distance(body.Position,expected.Point)>.004f) throw new Exception("Placement differs from preview");
        game.Clock.SingleStep(w.Step);
        if (w.Pieces.Count!=initial+1) throw new Exception("Action applied twice");

        var p=w.Basin.Pier+new Vector3(-6,0,-6);
        input.Select(Tool.Dig);
        var cast=From(p);
        var before=w.Basin.Height(p.x,p.z);
        input.Handle(cast,false,true,false);
        if (!input.Hover.Valid) throw new Exception("Missed dry land");
        input.Handle(From(p+Vector3.right*4),false,false,false);
        input.Handle(cast,false,false,true);
        game.Clock.SingleStep(w.Step);
        var after=w.Basin.Height(p.x,p.z);
        var hit=input.Trace(cast);
        if (!hit.Valid || Mathf.Abs(after-hit.Point.y)>.002f || Mathf.Abs(before-after-input.Settings.Power)>.015f)
            throw new Exception($"Wrong revised height {before} -> {after} / {hit.Point.y}");
        var hits=new RaycastHit[24];
        int n=w.Physics.Raycast(cast.origin,cast.direction,hits,200);
        bool match=false;
        for (int j=0;j<n;j++)
            if (w.Pieces.Find(hits[j].collider)==null && Mathf.Abs(hits[j].point.y-after)<.002f) match=true;
        if (!match) throw new Exception("No real collider at the revised bed");
        return $"cancel clean, placed #{body.Id} at {expected.Point}, path {p} cut {before:F3}->{after:F3}, edited collider matches";
    }
    public static string Grip()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Restart();
        var w=g.World;
        var input=g.Input;
        g.Clock.Pause(true);
        var block=w.Pieces.Headstone;
        var click=new Ray(block.Position+12*Vector3.up,Vector3.down);
        input.Select(Tool.Hand);
        input.Handle(click,false,true,false);
        if (input.Hover.Part!=block) throw new Exception("Missed attached block");
        input.Handle(click,false,false,true);
        int taps=w.Actions.Pending;
        w.Actions.CancelPending();
        Examples.Begin(g,Example.Immersion);
        g.AdvanceOne();
        var log=w.Actions.LastPlacement;
        var aim=log.Position+log.Node.up*.86f;
        var start=new Ray(aim-Vector3.forward*7,Vector3.forward);
        var finish=new Ray(start.origin,Vector3.forward+Vector3.right*.3f);
        input.Select(Tool.Hand);
        input.Handle(start,false,true,false);
        if (input.Hover.Part!=log) throw new Exception("Missed log");
        var first=input.Proposed.Point;
        var grip=log.Node.InverseTransformPoint(first);
        for (int i=0;i<69;i++) g.AdvanceOne();
        var expected=log.Node.TransformPoint(grip);
        input.Handle(finish,false,false,false);
        float drift=Vector3.Distance(input.Proposed.Point,expected);
        var goal=input.Proposed.Direction;
        input.Handle(finish,false,false,true);
        if (w.Actions.Pending!=1) throw new Exception("Lost release");
        g.AdvanceOne();
        Intervention force=default;
        foreach (var record in g.History.Commands) force=record.Input;
        float error=Vector3.Distance(force.Point,expected);
        var at=new Ray(log.Position+Vector3.up*5,Vector3.down);
        input.Handle(at,false,true,false);
        if (input.Hover.Part!=log) throw new Exception("Missed rising log");
        w.Actions.Submit(new Intervention(Tool.Cut,log.Position,.5f) { Target=log.Id, Direction=log.Node.up });
        g.AdvanceOne();
        input.Handle(finish,false,false,true);
        string result=$"click={taps}, travel={Vector3.Distance(first,expected):F5}, preview={drift:F6}, command={error:F6}, split={log.Removed}, pending={w.Actions.Pending}";
        if (force.Tool!=Tool.Hand || force.Target!=log.Id || force.Direction!=goal || drift>.001f || error>.001f ||
            !log.Removed || w.Actions.Pending!=0 || input.Dragging || taps!=0) throw new Exception(result);
        return result;
    }
}
