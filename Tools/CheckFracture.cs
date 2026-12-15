using System;
using UnityEngine;
using EarthSandbox;
using Object=UnityEngine.Object;

public static class CheckFracture
{
    static SandboxGame Start()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Restart();
        g.Clock.Pause(true);
        return g;
    }

    public static string Spin()
    {
        var g=Start();
        var w=g.World;
        var centre=w.Basin.Lake+Vector3.up*23;
        var p=w.Dynamics.Spawn(PieceKind.Log,centre,new Vector3(.41f,4,.41f),
            Quaternion.Euler(0,10,73),new Vector3(2,3,1),new Vector3(1,0,3));
        Physics.SyncTransforms();
        var cut=new Intervention(Tool.Cut,p.Node.TransformPoint(.31f,-.21f,0),.15f)
            {Target=p.Id,Direction=new Vector3(1,.31f,.03f)};
        var com=p.Node.TransformPoint(p.Shape.Centroid);
        Vector3 old=p.Body.linearVelocity,omega=p.Body.angularVelocity;
        w.Actions.Submit(cut);
        if (!p.Mobile) throw new Exception("Premature cut");
        w.Actions.Step(SimulationClock.StepSeconds);
        var a=w.Pieces[p.Id+1];
        var b=w.Pieces[p.Id+2];
        if (!p.Removed || !a.Mobile || !b.Mobile) throw new Exception("Did not replace original");
        float mass=a.Mass+b.Mass;
        Vector3 massCentre=(a.Body.worldCenterOfMass*a.Mass+b.Body.worldCenterOfMass*b.Mass)/mass;
        Vector3 velocity=(a.Body.linearVelocity*a.Mass+b.Body.linearVelocity*b.Mass)/mass;
        float v=(velocity-old).magnitude;
        float error=(massCentre-com).magnitude;
        foreach (var q in new[]{a,b})
        {
            var inherited=old+Vector3.Cross(omega,q.Body.worldCenterOfMass-com);
            if ((q.Body.linearVelocity-inherited).magnitude>.001f) throw new Exception("Lost angular term");
        }
        if (error>.001f || v>.001f || Mathf.Abs(mass-p.Mass)>.01f) throw new Exception($"Lost mass/COM {error}, {v}, {p.Mass} -> {mass}");
        return $"mass {p.Mass:F4} -> {a.Mass:F4}+{b.Mass:F4}, centre error {error:F7} m, velocity error {v:F7} m/s";
    }

    public static string Hand()
    {
        var g=Start();
        var w=g.World;
        Vector3 at=w.Basin.Lake+Vector3.up*2;
        var p=w.Dynamics.Spawn(PieceKind.Log,at,new Vector3(.38f,3,.38f),Quaternion.Euler(0,0,90));
        Physics.SyncTransforms();
        var controller=g.Input;
        controller.Select(Tool.Hand);
        var eye=at+Vector3.back*6;
        g.Eye.SetView(eye,at);
        controller.Handle(new Ray(eye,at-eye),false,true,false);
        var lift=new Ray(eye,at+Vector3.up*3-eye);
        controller.Handle(lift,false,false,false);
        for (int i=0;i<15;i++) g.AdvanceOne();
        float dy=p.Position.y-at.y;
        float rise=p.Body.linearVelocity.y;
        if (dy<.3f || rise<=0) throw new Exception($"No lift during drag {dy}");
        controller.Handle(lift,false,false,true);
        if (w.Actions.Active!=0 || w.Actions.Pending!=0) throw new Exception("Hand stuck after release");
        for (int i=0;i<90;i++) g.AdvanceOne();
        if (p.Body.linearVelocity.y>=rise) throw new Exception("No gravity after release");
        return $"hand 0.25s dy {dy:F3}m rise {rise:F3} m/s, 1.75s y {p.Position.y-at.y:F3} m";
    }

    // Compare consistent views across LOD thresholds without moving the
    // simulation. The two close positions point at the collar and the leader.
    public static string Stand(int view)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        var p=w.Forest.Focal;
        if (p==null || p.Removed) throw new Exception("No standing tree");
        var basePoint=p.Origin-p.Node.up*(p.Size.y*.5f);
        var apex=basePoint+p.Node.up*p.Size.y;
        if (view==0) g.Eye.AtFire(w,basePoint+p.Node.up*.62f,p);
        else if (view==1)
            g.Eye.SetView(basePoint+new Vector3(1.36f,1.01f,-2.14f),basePoint+Vector3.up*.81f,46);
        else if (view==2)
            g.Eye.SetView(apex+new Vector3(-3.1f,.7f,-4.4f),apex-Vector3.up*p.Size.y*.26f,54);
        else if (view==3) g.Eye.Visit(w,Lookout.Pines);
        else if (view==4) g.Eye.Visit(w,Lookout.Pier);
        else if (view==5) g.Eye.Visit(w,Lookout.Overview);
        else
        {
            float distance=(view>7 ? 159 : 58)+(view%2==0 ? -.005f : .005f);
            var along=new Vector3(-.83f,.56f,.23f).normalized;
            g.Eye.SetView(p.Position+along*distance,p.Position,view>7 ? 13 : 18);
        }
        return $"tree {p.Id} at {basePoint:F2} height {p.Size.y:F2} eye {g.Eye.Position:F3} distance {Vector3.Distance(p.Position,g.Eye.Position):F3}";
    }

    public static string Tree()
    {
        var g=Start();
        var w=g.World;
        var p=w.Forest.Focal;
        var bottom=p.Position-p.Node.up*(p.Size.y*.5f);
        var point=bottom+p.Node.up*1.34f;
        Vector3 eye=point+new Vector3(1.4f,.51f,-2.11f);
        g.Eye.SetView(eye,point,49);
        var input=g.Input;
        input.Select(Tool.Cut);
        var cast=new Ray(eye,point-eye);
        input.Handle(cast,false,true,false);
        input.Handle(cast,false,false,true);
        if (w.Actions.Pending!=1 || p.Removed) throw new Exception("Expected exactly one pending cut");
        int n=w.Pieces.Count;
        g.AdvanceOne();
        var stump=w.Pieces[n];
        var top=w.Pieces[n+1];
        if (!p.Removed || !stump.Attached || stump.Kind!=PieceKind.Stump || !top.Mobile)
            throw new Exception($"Bad stump {p.Id}, {stump?.ParentId} {stump?.Kind} {stump?.Support} {top?.Kind}");
        g.Input.Select(Tool.Inspect);
        return $"#{p.Id} {p.Size} anchored {stump.Size} free #{top.Id} {top.Size}, stump {stump.Position}, eye {eye}, lean {Vector3.Angle(Vector3.up,p.Node.up):F2}";
    }

    public static string Pier()
    {
        var g=Start();
        var w=g.World;
        var p=w.Pieces.PierEnd;
        var at=p.Position;
        var eye=at+new Vector3(-1.7f,3.9f,2.27f);
        g.Eye.SetView(eye,at,50);
        var input=g.Input;
        input.Select(Tool.Cut);
        input.Settings.Radius=.137f;
        var left=at-Vector3.right*1.41f+Vector3.forward*.23f;
        var right=at+Vector3.right*.18f+Vector3.forward*.23f;
        input.Handle(new Ray(eye,left-eye),false,true,false);
        input.Handle(new Ray(eye,right-eye),false,false,true);
        input.Select(Tool.Inspect);
        return $"stroke queued {w.Actions.Pending}, at {at}, initial parts {w.Pieces.Count}";
    }

    public static string Uproot()
    {
        var g=Start();
        var w=g.World;
        var p=w.Forest.Focal;
        var bottom=p.Position-p.Node.up*(p.Size.y*.5f);
        var point=bottom+p.Node.up*1.93f;
        Vector3 eye=point+new Vector3(2.1f,1.5f,-4.13f);
        g.Eye.SetView(eye,bottom+Vector3.up,48);
        var input=g.Input;
        input.Select(Tool.Hand);
        input.Settings.Power=2;
        for (int i=0;i<12 && input.Trace(new Ray(eye,point-eye)).Part!=p;i++)
            eye=point+Quaternion.Euler(0,30,0)*(eye-point);
        if (input.Trace(new Ray(eye,point-eye)).Part!=p) throw new Exception("No free line to this trunk");
        float before=w.Basin.Height(bottom.x,bottom.z);
        g.Eye.SetView(eye,bottom+Vector3.up,48);
        input.Handle(new Ray(eye,point-eye),false,true,false);
        var pull=new Ray(eye,point-eye+new Vector3(-1.8f,2.58f,0));
        input.Handle(pull,false,false,false);
        for (int i=0;i<23;i++) g.AdvanceOne();
        input.Handle(pull,false,false,true);
        if (!p.Mobile && !p.Removed) throw new Exception("Missing hand gesture");
        input.Select(Tool.Inspect);
        return $"pull tree #{p.Id} at {bottom}, before {before:F4}, eye {eye}";
    }

    public static string Gale() => Blow(-1);
    public static string Exposed() => Blow(1);

    static string Blow(float direction)
    {
        var g=Start();
        var w=g.World;
        var t=w.Forest.Focal;
        var bottom=t.Position-t.Node.up*(t.Size.y*.5f);
        g.Eye.Visit(w,Lookout.Pines);
        w.Actions.Submit(new Intervention(Tool.Wind,bottom,11,43){Direction=new Vector3(direction,0,0),Duration=4});
        return $"tree #{t.Id} at {bottom} speed {w.Weather.WindAt(t.Position).magnitude:F3}, eye {g.Eye.Position}";
    }

    public static string Roots()
    {
        var w=Object.FindAnyObjectByType<SandboxGame>().World;
        int snapped=0,uprooted=0,branches=0,stumps=0;
        string info="";
        foreach (var p in w.Pieces.All)
        {
            if (p.Kind==PieceKind.Tree && p.Removed) snapped++;
            if (p.Bough && !p.Removed) branches++;
            if (p.Kind==PieceKind.Stump && p.Attached) stumps++;
            if (p.Uprooted && !p.Removed)
            {
                uprooted++;
                var bottom=p.Origin-p.Basis*Vector3.up*(p.Size.y*.5f);
                var h=w.Basin.Height(bottom.x,bottom.z);
                if (uprooted<=2) info+=$" #{p.Id} at {p.Position} hole={bottom.y+.27f-h:F4} angle={Vector3.Angle(Vector3.up,p.Node.up):F2}";
            }
        }
        return $"{w.Seconds:F3}s snapped {snapped}, stumps {stumps}, uprooted {uprooted}, branches {branches}, {info}";
    }

    public static string Status()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        int cut=0;
        Piece last=null;
        foreach (var p in w.Pieces.All)
        {
            if (p.Removed) cut++;
            if (p.Mobile) last=p;
        }
        return $"{w.Seconds:F3}s, cut {cut}, pieces {w.Pieces.Count}, last free #{last?.Id} {last?.Kind} y {last?.Position.y} angle {(last==null ? 0 : Vector3.Angle(last.Node.up,Vector3.up)):F3}";
    }
}
