using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

// Compare the support polygon and the terrain surface independently of the
// camera. This also catches a later block cutting away its neighbour's base.
public static class CheckOutcrop
{
    static SandboxGame Game=>Object.FindAnyObjectByType<SandboxGame>();

    static Experiment World(int seed)
    {
        var g=Game;
        g.ReturnToLive();
        g.ReturnToOriginal();
        var options=WorldOptions.Default;
        options.Seed=seed;
        g.Generate(options);
        g.Clock.Pause(true);
        return g.World;
    }

    public static async Task<string> Seat()
    {
        var results=new StringBuilder();
        var points=new List<Vector2>();
        int total=0,failures=0;
        float deepest=0;
        int pairs=0;
        foreach (int seed in new[]{1729,4283,6021,0,-17,8256,939,41002,62,int.MaxValue,int.MinValue})
        {
            var w=World(seed);
            var b=w.Basin;
            int pass=0;
            foreach (var block in w.Pieces.All)
            {
                if (block.Kind!=PieceKind.Rock) continue;
                if (!(block.Collider is MeshCollider hull) || hull.sharedMesh!=block.Shape.Mesh)
                    throw new Exception("Physics hull changed");
                Vector3 pivot=block.Node.TransformPoint(block.Shape.Centroid);
                foreach (var other in w.Pieces.All)
                {
                    if (other.Id>=block.Id) break;
                    if (other.Kind!=PieceKind.Rock) continue;
                    if (Physics.ComputePenetration(hull,block.Position,block.Rotation,other.Collider,other.Position,
                        other.Rotation,out _,out float amount) && amount>.01f)
                    {
                        pairs++;
                        results.AppendLine($"{seed} #{block.Id} intersects #{other.Id} by {amount:F4}m");
                    }
                }
                float lower=float.MaxValue,upper=float.MinValue;
                points.Clear();
                foreach (var v in block.Shape.Foot)
                {
                    Vector3 foot=block.Node.TransformPoint(v);
                    float gap=foot.y-b.Height(foot.x,foot.z);
                    if (gap<=.045f) points.Add(new Vector2(foot.x-pivot.x,foot.z-pivot.z));
                    lower=Mathf.Min(lower,gap);
                    upper=Mathf.Max(upper,gap);
                }
                deepest=Mathf.Max(deepest,-lower);
                bool supports=Supports.Straddles(points,.042f);
                if (supports) pass++;
                else failures++;
                total++;
                if (!supports || seed==1729 || seed==4283)
                    results.AppendLine($"{seed} #{block.Id} v{block.Variant} {points.Count}/{block.Shape.Foot.Length} stable={supports} gap={lower:F4}..{upper:F4} pos={block.Origin:F2} size={block.Size:F2}");
            }
            results.AppendLine($"{seed} stable={pass}");
            await Task.Yield();
        }
        results.AppendLine($"tested={total} unstable={failures} pairs={pairs} deepest={deepest:F5}m");
        if (failures>0 || pairs>0 || deepest>.001f) throw new Exception(results.ToString());
        return results.ToString();
    }

    public static async Task<string> Unseat()
    {
        var g=Game;
        var results=new StringBuilder();
        foreach (int seed in new[]{1729,4283,6021,-17,939,41002})
        {
            var w=World(seed);
            var block=w.Pieces.Headstone;
            var p=block.Origin-Vector3.up*block.Size.y*.5f;
            w.Actions.Submit(new Intervention(Tool.Dig,p+Vector3.right*1.58f,1.14f,.75f));
            for (int k=0;k<30;k++) g.AdvanceOne();
            bool stable=block.Attached;
            float fraction=block.SupportedFraction;
            Examples.Begin(g,Example.Rockfall);
            float angle=0,fall=0;
            int entered=0,bed=0;
            for (int k=0;k<440;k++)
            {
                int start=w.Events.Count;
                g.AdvanceOne();
                for (;start<w.Events.Count;start++)
                {
                    var e=w.Events[start];
                    if (e.Source!=block.Id) continue;
                    if (e.Kind==Occurrence.Entry && entered==0) entered=(int)e.Tick;
                    if (e.Kind==Occurrence.BedHit && bed==0) bed=(int)e.Tick;
                }
                if (k==60) angle=Quaternion.Angle(block.Rotation,block.Basis);
                if (!block.Removed) fall=Mathf.Max(fall,block.Origin.y-block.Position.y);
                if (k%45==0) await Task.Yield();
            }
            results.AppendLine($"{seed}: minor stable={stable} area={fraction:P1} after dig angle1s={angle:F1} drop={fall:F3}m enter={entered} bed={bed} removed={block.Removed}");
        }
        return results.ToString();
    }

    public static string View(int seed,int angle,bool release)
    {
        var w=World(seed);
        var g=Game;
        var rock=w.Pieces.Headstone;
        var p=rock.Position;
        if (release) Examples.Begin(g,Example.Rockfall);
        if (angle==0) g.Eye.SetView(p+new Vector3(37,6,12),p+new Vector3(10,-6,1),49);
        if (angle==1) g.Eye.SetView(p+new Vector3(19,1,10),p+new Vector3(1,0,0),44);
        if (angle==2) g.Eye.SetView(p+new Vector3(13,4,-12),p+new Vector3(0,-1.4f,0),53);
        if (angle==3) g.Eye.SetView(p+new Vector3(20,-5,4),p+new Vector3(8,-3,0),54);
        return $"{seed} #{rock.Id} {p:F3} eye={g.Eye.Position:F2}";
    }
}
