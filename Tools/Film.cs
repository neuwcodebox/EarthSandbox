using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

// Run after an ordinary intervention. State is frozen except for the requested simulation steps.
// The same HDRP render request as standalone tests avoids dependence on the docked Game view size.
public static class Film
{
    public static async Task<string> Run(string name,string ticks,int width)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new ArgumentException("Use a file stem");
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        g.Clock.Pause(true);
        g.Hud.SetVisible(false);
        int height=width*9/16;
        var lens=g.Eye.Lens;
        var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        target.Create();
        var request=new RenderPipeline.StandardRequest { destination=target };
        var copy=new Texture2D(width,height,TextureFormat.RGB24,false);
        var log=new StringBuilder();
        bool enabled=lens.enabled;
        try
        {
            lens.enabled=false;
            lens.aspect=(float)width/height;
            foreach (var time in ticks.Split(','))
            {
                int targetTick=int.Parse(time);
                if (targetTick<w.Tick) throw new ArgumentException("Use ascending ticks");
                while (w.Tick<targetTick)
                {
                    g.AdvanceOne();
                    if (w.Tick%45==0 && w.Tick<targetTick) await Task.Yield();
                }
                int frame=Time.frameCount;
                do { await Task.Yield(); } while (Time.frameCount<=frame);
                if (g.World!=w) throw new Exception("World changed");
                RenderPipeline.SubmitRenderRequest(lens,request);
                var previous=RenderTexture.active;
                try
                {
                    RenderTexture.active=target;
                    copy.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    File.WriteAllBytes("Artifacts/"+name+time+".png",copy.EncodeToPNG());
                }
                finally { RenderTexture.active=previous; }
                log.AppendLine($"{w.Tick} t={w.Seconds:F3} bodies={w.Dynamics.Awake} hits={w.Events.Count} quads={g.View.Quads} sprays={g.View.Sprays} mud={g.View.SiltClouds}");
            }
            log.AppendLine($"position={g.Eye.Position} submerged={g.View.Submerged}");
            for (int j=w.Events.First;j<Math.Min(w.Events.Count,w.Events.First+12);j++)
            {
                var e=w.Events[j];
                log.AppendLine($"{e.Kind} t={e.Time:F3} #{e.Source} p={e.At:F2} speed={e.Motion.magnitude:F3} radius={e.Radius:F3} depth={e.Depth:F2}");
            }
            File.WriteAllText("Artifacts/"+name+".txt",log.ToString());
            return log.ToString();
        }
        finally
        {
            lens.ResetAspect();
            lens.enabled=enabled;
            target.Release();
            Object.Destroy(target);
            Object.Destroy(copy);
        }
    }
}
