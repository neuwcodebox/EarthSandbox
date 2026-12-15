using System;
using System.Text;
using System.IO;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

// Repeat ordinary tool inputs on geometry produced by earlier inputs.
// Call Film.Run between these checkpoints for the actual contact sequence.
public static class CheckReuse
{
    static SandboxGame Game=>Object.FindAnyObjectByType<SandboxGame>();

    static Experiment Start(int seed)
    {
        var game=Game;
        var options=WorldOptions.Default;
        options.Seed=seed;
        game.Generate(options);
        game.Clock.Pause(true);
        return game.World;
    }

    static void Submit(Experiment w,Intervention input)
    {
        if (!w.Actions.Submit(input)) throw new Exception("Refused "+input.Tool);
    }

    // Find a clear patch without depending on either the initial camera or a particular seed.
    static Vector3 Clearing(Experiment w,out float slope)
    {
        var b=w.Basin;
        Vector3 best=default;
        slope=float.MaxValue;
        var around=new Collider[64];
        for (int z=-73;z<=112;z+=4)
        for (int x=-135;x<=135;x+=4)
        {
            var p=new Vector3(x,b.Height(x,z),z);
            if (p.y-b.Shape.Stage(z)<4 || p.y>42) continue;
            float uneven=0;
            for (int j=-2;j<=2;j++)
            for (int i=-2;i<=2;i++)
                uneven=Mathf.Max(uneven,Mathf.Abs(b.Height(x+.5f*i,z+.5f*j)-p.y));
            if (uneven>=slope) continue;
            int count=w.Physics.OverlapSphere(p,5,around,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            bool clear=count<around.Length;
            for (int i=0;i<count;i++) clear&=w.Pieces.Find(around[i])==null;
            if (!clear) continue;
            slope=uneven;
            best=p;
        }
        if (slope==float.MaxValue) throw new Exception("No clearing");
        return best;
    }

    public static string Dig(int seed)
    {
        var w=Start(seed);
        var best=Clearing(w,out float slope);
        Game.Eye.SetView(best+new Vector3(2.2f,3,-4.2f),best-Vector3.up*.95f,56);
        Submit(w,new Intervention(Tool.Dig,best,3.6f,1.76f));
        return $"seed {seed} ground {best:F4}, variation {slope:F4} m";
    }

    public static string Mirror(int seed,int view,int kind)
    {
        var w=Start(seed);
        var p=w.Basin.Lake;
        var eye=p+new Vector3(0,7.31f,-12);
        var target=p+Vector3.right*3.7f;
        if (view==1) { eye=p+new Vector3(0,1.7f,-9); target=p+Vector3.up*1.9f; }
        if (view==2) { eye=p+new Vector3(-6.1f,3.62f,-5.7f); target=p+Vector3.up*1.13f; }
        if (view==3) { eye=p+new Vector3(.34f,12,-2); target=p; }
        Game.Eye.SetView(eye,target,52);
        if (kind!=0)
            Submit(w,new Intervention(kind==2 ? Tool.Stone : Tool.Log,p+Vector3.up*5.72f,kind==2 ? .57f : 1.8f)
                { Rotation=Quaternion.Euler(0,0,74) });
        return $"eye={eye:F4} aim={target:F4} kind={kind}";
    }

    public static string Divide()
    {
        var w=Game.World;
        var p=w.Actions.LastPlacement;
        Submit(w,new Intervention(Tool.Cut,p.Position,.66f){Target=p.Id});
        return $"tick={w.Tick} split={p.Id} p={p.Position:F4}";
    }

    public static string Firewood(int seed,int mode)
    {
        var w=Start(seed);
        var at=Clearing(w,out _);
        var eye=at+new Vector3(1.3f,.89f,-2.2f);
        Game.Eye.SetView(eye,at+Vector3.up*.43f,46);
        Submit(w,new Intervention(Tool.Log,at+Vector3.up*.42f,.81f)
            {Rotation=Quaternion.Euler(0,12,90)});
        if (mode==1) Submit(w,new Intervention(Tool.Rain,at,29,1){Duration=4});
        return $"ground={at:F4} camera={eye:F3}";
    }

    public static string Ignite()
    {
        var w=Game.World;
        var p=w.Actions.LastPlacement;
        var aim=p.Collider.ClosestPoint(p.Position+Vector3.up*.57f);
        Submit(w,new Intervention(Tool.Heat,aim,.23f,1){Target=p.Id,Duration=3.5f});
        return Residue();
    }

    public static string Douse()
    {
        var w=Game.World;
        var p=w.Actions.LastPlacement;
        Submit(w,new Intervention(Tool.Rain,p.Position,29,1){Duration=7});
        return Residue();
    }

    public static string Residue()
    {
        var w=Game.World;
        var p=w.Actions.LastPlacement;
        return $"tick {w.Tick} #{p.Id} {p.Position:F4} {p.Temperature:F2}K wet={p.Moisture:F3} " +
            $"burn={p.Heat.Flame:F3} char={p.Char:F4} fuel={p.Fuel:F5} neighbours={w.Thermal.Burning}/{w.Thermal.LitPieces}";
    }

    // Free logs have no supports to split. Observe fuel exhaustion separately
    // from the attached members that fail and fall into the water.
    public static async Task<string> Burn(int seed,int mode,int ticks)
    {
        var game=Game;
        var setup=Firewood(seed,mode);
        var w=game.World;
        var csv=new StringBuilder();
        csv.AppendLine("tick,kelvin,wet,flame,char,fuel,ground,other,submerged,smoke");
        int start=0,end=0;
        float peak=0,final=0,carbon=0;
        for (int i=1;i<=ticks;i++)
        {
            if (i==241) Ignite();
            if (mode==2 && i==481) Douse();
            game.AdvanceOne();
            var p=w.Actions.LastPlacement;
            if (p==null || p.Removed) throw new Exception("Missing firewood at "+i);
            if (i==240) setup+="; "+Residue();
            if (!float.IsFinite(p.Temperature+p.Moisture+p.Heat.Flame+p.Char+p.Fuel) ||
                p.Char+1e-6f<carbon || p.Fuel<0) throw new Exception(Residue());
            if (p.Heat.Burning && start==0) start=i;
            if (start>0 && !p.Heat.Burning && end==0) { end=i; final=p.Temperature; }
            peak=Mathf.Max(peak,p.Temperature);
            carbon=p.Char;
            if (i%4==0)
                csv.AppendLine(FormattableString.Invariant($"{i},{p.Temperature:F4},{p.Moisture:F5},{p.Heat.Flame:F4},{p.Char:F5},{p.Fuel:F6},{w.Thermal.Burning},{w.Thermal.LitPieces},{p.Submerged:F5},{w.Thermal.SmokeCount}"));
            if (i%60==0) await Task.Yield();
        }
        string path=Path.Combine("Artifacts",$"Firewood{seed}_{mode}.csv");
        File.WriteAllText(path,csv.ToString());
        return $"{setup}\n{path} first={start} out={end} peak={peak:F2} K outAt={final:F2} K {Residue()}";
    }

    public static string Drop()
    {
        var w=Game.World;
        var b=w.Basin;
        Vector3 p=default;
        for (int j=w.Events.First;j<w.Events.Count;j++)
            if (w.Events[j].Kind==Occurrence.Excavate) { p=w.Events[j].At; break; }
        float depth=p.y-b.Height(p.x,p.z);
        if (depth<.5f) throw new Exception("Missing cut");
        int rays=0,holes=0;
        float max=0;
        for (int j=-20;j<=20;j++)
        for (int i=-20;i<=20;i++)
        {
            Vector3 from=p+new Vector3(.2f*i,4,.2f*j);
            if (!w.Physics.Raycast(from,Vector3.down,out RaycastHit hit,10)) { holes++; continue; }
            if (w.Pieces.Find(hit.collider)!=null) continue;
            max=Mathf.Max(max,Mathf.Abs(hit.point.y-b.Height(from.x,from.z)));
            rays++;
        }
        if (holes!=0 || max>.001f || rays<1500)
            throw new Exception($"rays {rays} missed {holes} error {max:F6} m");
        Submit(w,new Intervention(Tool.Stone,p+Vector3.up*.72f,.312f)
            { Variant=6,Rotation=Quaternion.Euler(0,29,14) });
        return $"depth {depth:F4}, terrain rays {rays}, holes {holes}, max error {max:F7} m";
    }

    public static string Rest()
    {
        var w=Game.World;
        var b=w.Basin;
        var p=w.Actions.LastPlacement;
        if (p==null || p.Removed) throw new Exception("Stone gone");
        float gap=float.PositiveInfinity,oldGap=gap;
        foreach (var v in p.Shape.Hull)
        {
            var pt=p.Node.TransformPoint(v);
            gap=Mathf.Min(gap,pt.y-b.Height(pt.x,pt.z));
            oldGap=Mathf.Min(oldGap,pt.y-w.Terrain.Profile(pt.x,pt.z).Top);
        }
        return $"t={w.Tick} #{p.Id} {p.Position:F4}, speed {p.Body.linearVelocity.magnitude:F5} m/s, gap {gap:F5}, to original {oldGap:F4}, sleeping {p.Body.IsSleeping()}";
    }

    public static string Pier(int seed)
    {
        var w=Start(seed);
        Examples.Begin(Game,Example.Pier);
        return $"seed {seed}, pier {w.Basin.Pier:F4}";
    }

    public static string Float(int seed)
    {
        var w=Start(seed);
        Vector3 at=w.Basin.Lake;
        Game.Eye.SetView(at+new Vector3(-.86f,.46f,-4.29f),at+Vector3.up*.78f,39);
        Submit(w,new Intervention(Tool.Log,at+Vector3.up*.53f,1.47f)
            {Rotation=Quaternion.Euler(0,12,90)});
        return $"pond {at:F3}";
    }

    public static string Haul(float lift,float shift)
    {
        var w=Game.World;
        var log=w.Actions.LastPlacement;
        Vector3 aim=log.Position+log.Node.up*shift;
        Submit(w,new Intervention(Tool.Hand,aim,.51f,1)
            {Target=log.Id,Direction=aim+Vector3.up*lift,Duration=.24f});
        return $"#{log.Id} {log.Position:F4}, speed {log.Body.linearVelocity.magnitude:F4} m/s, {log.Submerged/log.Volume:P1}";
    }

    public static string Crossings()
    {
        var w=Game.World;
        var text=new StringBuilder();
        for (int k=w.Events.First;k<w.Events.Count;k++)
        {
            var e=w.Events[k];
            if (e.Kind!=Occurrence.Exit && e.Kind!=Occurrence.Entry) continue;
            text.Append($"#{e.Source} {e.Kind} at {e.Tick} {e.At:F3} v={e.Motion:F3} half={e.Axis:F3} r={e.Radius:F3} ");
        }
        return text.ToString();
    }

    public static string Weigh()
    {
        var w=Game.World;
        Piece board=null;
        float best=float.MaxValue;
        Vector3 top=default;
        foreach (var p in w.Pieces.All)
        {
            if (p.Kind!=PieceKind.Board || !p.Mobile || p.Size.x<1) continue;
            if (!w.Physics.Raycast(p.Position+Vector3.up*3,Vector3.down,out RaycastHit hit,4)) continue;
            if (w.Pieces.Find(hit.collider)!=p) continue;
            float tilt=1-Mathf.Abs(p.Node.up.y);
            float cost=tilt*12+p.Body.linearVelocity.magnitude+.2f*p.Body.angularVelocity.magnitude;
            if (cost>=best) continue;
            board=p;
            best=cost;
            top=hit.point;
        }
        if (board==null) throw new Exception("No exposed free plank");
        Game.Eye.SetView(top+new Vector3(.77f,2,-.79f),top,45);
        Submit(w,new Intervention(Tool.Stone,top+Vector3.up*.32f,.105f)
            { Variant=6,Rotation=Quaternion.Euler(0,21,0) });
        return $"at {w.Tick} timber #{board.Id} surface {top:F3} moved {(board.Origin-board.Position).magnitude:F3} m up {board.Node.up.y:F3} speed {board.Body.linearVelocity.magnitude:F3}";
    }

    public static string Balance()
    {
        var w=Game.World;
        var stone=w.Actions.LastPlacement;
        if (stone==null || stone.Removed) throw new Exception("Load missing");
        var s=new StringBuilder();
        var contacts=new RaycastHit[15];
        Vector3 p=stone.Position;
        int n=w.Physics.Raycast(p,Vector3.down,contacts,.33f);
        for (int i=0;i<n;i++)
        {
            var board=w.Pieces.Find(contacts[i].collider);
            if (board==null || board==stone || !board.Mobile) continue;
            float gap=float.MaxValue;
            foreach (var v in stone.Shape.Hull)
            {
                var point=stone.Node.TransformPoint(v);
                gap=Mathf.Min(gap,Vector3.Distance(point,board.Collider.ClosestPoint(point)));
            }
            s.Append($" on {board.Kind} #{board.Id} gap {gap:F4} relative speed {(stone.Body.linearVelocity-board.Body.GetPointVelocity(p)).magnitude:F3} m/s");
        }
        return $"at {w.Tick} stone #{stone.Id} {p:F3}, speed {stone.Body.linearVelocity.magnitude:F3}, submerged {stone.Submerged/stone.Volume:P1}"+s;
    }

    public static string Tug(int id) => Pull(id,2.8f);
    public static string Lift(int id) => Pull(id,.7f);

    static string Pull(int id,float lift)
    {
        var g=Game;
        var w=g.World;
        var board=w.Pieces[id];
        if (board==null || !board.Mobile || board.Removed) throw new Exception("Not a detached member");
        var tool=g.Input;
        tool.Select(Tool.Hand);
        var eye=g.Eye.Position;
        var aim=board.Position;
        bool grabbed=false;
        for (int i=-4;i<=4 && !grabbed;i++)
        {
            var point=aim+board.Node.right*(i*.094f*board.Size.x);
            var ray=new Ray(eye,point-eye);
            if (tool.Trace(ray).Part!=board) continue;
            tool.Handle(ray,false,true,false);
            var pull=new Ray(eye,point+Vector3.up*lift-eye);
            tool.Handle(pull,false,false,false);
            for (int tick=0;tick<15;tick++) g.AdvanceOne();
            tool.Handle(pull,false,false,true);
            grabbed=true;
        }
        if (!grabbed || w.Actions.Pending!=0) throw new Exception("Hand did not reach the board");
        return $"tug #{id} from {board.Position:F4}, {board.Body.linearVelocity.magnitude:F4} m/s";
    }

    public static string After(int id)
    {
        var w=Game.World;
        var p=w.Pieces[id];
        var result=new StringBuilder();
        if (!p.Removed) result.Append($"timber #{id} {p.Position:F4}, {p.Body.linearVelocity.magnitude:F3} m/s");
        else
        {
            result.Append($"#{id} split");
            foreach (var q in w.Pieces.All)
                if (q.ParentId==id && q.Mobile)
                    result.Append($", #{q.Id} {q.Position:F3} {q.Mass:F3} kg {q.Body.linearVelocity.magnitude:F3} m/s");
        }
        return result+$", hand actions {w.Actions.Active}. "+Balance();
    }
}
