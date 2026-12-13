using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Profiling;
using UnityEngine.Rendering;

namespace EarthSandbox
{
    /// <summary>Opt-in Player validation. No frame captures run during timing samples.</summary>
    internal sealed partial class PlayerCheck
    {
        readonly SandboxGame game;
        readonly string mode, path;
        readonly StringBuilder log = new StringBuilder();
        readonly FrameTiming[] timings = new FrameTiming[1];
        readonly System.Diagnostics.Process process;
        int errors;
        double boot;
        RenderPipeline.StandardRequest request;
        RenderTexture buffer;
        int rendered;

        PlayerCheck(SandboxGame game, string mode, string path)
        {
            this.game = game;
            this.mode = mode;
            this.path = path;
            Directory.CreateDirectory(path);
            process = System.Diagnostics.Process.GetCurrentProcess();
        }

        public static void Begin(SandboxGame game)
        {
            if (Application.isEditor) return;
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args,"-earth-verify");
            if (i < 0 || i+1 >= args.Length) return;
            int folder = Array.IndexOf(args,"-earth-out");
            string output = folder>=0 && folder+1<args.Length ? args[folder+1] :
                Path.Combine(Application.persistentDataPath,"Check",DateTime.UtcNow.ToString("yyyyMMddHHmmss"));
            Application.runInBackground = true;
            var check = new PlayerCheck(game,args[i+1],output);
            if (Array.IndexOf(args,"-earth-window")>=0)
            {
                RenderPipelineManager.endCameraRendering+=check.Rendered;
                game.StartCoroutine(check.Run());
                return;
            }
            check.buffer = new RenderTexture(Screen.width,Screen.height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            check.buffer.Create();
            check.request = new RenderPipeline.StandardRequest { destination = check.buffer };
            game.Eye.Lens.enabled = false;
            game.VerifyFrame = check.Render;
            game.StartCoroutine(check.Run());
        }

        void BeginScene(ScriptableRenderContext context,Camera camera)
        {
            if (camera==game.Eye.Lens && game.World.Costs!=null)
                game.World.Costs.Rendering=Time.realtimeSinceStartupAsDouble;
        }

        void EndScene(ScriptableRenderContext context,Camera camera)
        {
            if (camera==game.Eye.Lens && game.World.Costs!=null)
                game.World.Costs.Rendered=Time.realtimeSinceStartupAsDouble;
        }

        void Rendered(ScriptableRenderContext context,Camera camera)
        {
            if (camera==game.Eye.Lens) rendered++;
        }

        void Render()
        {
            RenderPipeline.SubmitRenderRequest(game.Eye.Lens,request);
            rendered++;
        }

        void CountErrors(string message,string stack,LogType type)
        {
            if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception) errors++;
        }

        void Note(FormattableString message)
        {
            string line = message.ToString(CultureInfo.InvariantCulture);
            log.AppendLine(line);
            Debug.Log("EarthCheck "+line);
        }

        IEnumerator Run()
        {
            Application.logMessageReceived += CountErrors;
            boot = Time.realtimeSinceStartupAsDouble;
            if (mode is "works" or "away" or "pose" or "focus" or "grip" or "slow") game.Clock.Pause(true);
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                Debug.LogError("EarthCheck requires a graphics device");
                Application.Quit(2);
                yield break;
            }
            yield return null;
            Note($"unity={Application.unityVersion} development={Debug.isDebugBuild} mode={mode} pid={process.Id} graphics={SystemInfo.graphicsDeviceType} gpu={SystemInfo.graphicsDeviceName} driver={SystemInfo.graphicsDeviceVersion}");
            Note($"cpu={SystemInfo.processorType} ramMB={SystemInfo.systemMemorySize} vramMB={SystemInfo.graphicsMemorySize} quality={QualitySettings.names[QualitySettings.GetQualityLevel()]} vsync={QualitySettings.vSyncCount} cap={Application.targetFrameRate}");
            var lens = game.Eye.Lens;
            var world = game.World;
            Note($"display={Screen.width}x{Screen.height} render={lens.scaledPixelWidth}x{lens.scaledPixelHeight} seed={game.Options.Seed} start={boot:F4}s first={Time.realtimeSinceStartupAsDouble:F4}s world={world.ConstructionMs:F2}ms trees={world.Forest.Trees.Count} pieces={world.Pieces.Count}");
            double initial = world.Basin.Water.Volume();
            double at = world.Basin.SpringVolume + world.Basin.Water.BoundaryVolume + world.Weather.RainVolume;
            string scenario=mode;
            if (scenario.EndsWith("Hidden",StringComparison.Ordinal))
            {
                game.Hud.SetVisible(false);
                scenario=scenario.Substring(0,scenario.Length-6);
            }
            if (scenario.EndsWith("Bare",StringComparison.Ordinal))
            {
                game.SetRecording(false);
                scenario=scenario.Substring(0,scenario.Length-4);
            }
            switch (scenario)
            {
                case "basin":
                case "works":
                case "away":
                case "pose":
                case "focus":
                case "grip":
                case "slow":
                case "cycles":
                case "climate":
                case "rapid":
                case "archive":
                case "display":
                case "window":
                    yield return Interact();
                    break;
                case "tour": yield return Tour(); break;
                case "storm":
                    yield return Measure(240,1080,()=>Examples.Begin(game,Example.Storm)); break;
                case "weather":
                    world.Weather.Set(new Vector2(-12,5),.94f,.91f);
                    yield return Measure(360,1080); break;
                case "quiet": yield return Measure(240,1200); break;
                case "sky":
                    var lake=world.Basin.Lake;
                    game.Eye.SetView(lake+new Vector3(0,43,-2),lake+new Vector3(23,124,124),65);
                    yield return Measure(240,900); break;
                case "coast":
                    var b=world.Basin;
                    float x=81,z=-Basin.Radius+1;
                    while (z<b.Mouth.z+45 && b.Height(x,z)<0) z+=.125f;
                    var shore=new Vector3(x,0,z);
                    game.Eye.SetView(shore+new Vector3(2,2.7f,3.3f),shore+new Vector3(-8,.4f,-8),50);
                    world.Weather.Set(new Vector2(-12,5),.39f,0);
                    yield return Measure(720,1200); break;
                case "pines":
                    game.Eye.Visit(world,Lookout.Pines);
                    yield return Measure(240,900); break;
                case "rock":
                    game.Eye.Visit(world,Lookout.Cliff);
                    yield return Measure(240,960,()=>Examples.Begin(game,Example.Rockfall)); break;
                case "wildfire":
                    game.Eye.Visit(world,Lookout.Pines);
                    yield return Measure(240,1440,()=>Examples.Begin(game,Example.Wildfire)); break;
                case "cabin":
                    game.Eye.Visit(world,Lookout.Village);
                    yield return Measure(240,1440,()=>
                    {
                        world.Weather.Set(new Vector2(9,5),1,1);
                        world.Actions.Submit(new Intervention(Tool.Dig,world.Settlement.Footing.Origin,1.93f,3.73f));
                    });
                    break;
                case "melt":
                    var rock=world.Pieces.Headstone;
                    game.Eye.Visit(world,Lookout.Cliff);
                    yield return Measure(180,720,()=>
                    {
                        var point=rock.Position+Vector3.up*rock.Size.y*.5f;
                        world.Actions.Submit(new Intervention(Tool.Heat,point,2.14f,3.61f)
                            { Target=rock.Id,Duration=4.8f });
                    });
                    break;
                case "entry":
                    yield return Measure(240,1140,()=>Examples.Begin(game,Example.Entry)); break;
                case "big":
                case "maximum":
                case "bigLake":
                case "bigForest":
                    yield return LargeEntry(scenario); break;
                case "quake":
                    yield return Measure(240,780,()=>Examples.Begin(game,Example.Quake)); break;
                case "replay":
                    yield return Review();
                    break;
                case "mixed":
                    yield return Measure(240,1200,()=>
                    {
                        Examples.Begin(game,Example.Rockfall);
                        Examples.Begin(game,Example.Pier);
                        Examples.Begin(game,Example.Flood);
                        Examples.Begin(game,Example.Storm);
                        game.Eye.Visit(world,Lookout.Overview);
                    });
                    break;
                default:
                    Debug.LogError("Unrecognised EarthCheck mode: "+mode);
                    break;
            }
            if (world == game.World)
            {
                double added = world.Basin.SpringVolume + world.Basin.Water.BoundaryVolume + world.Weather.RainVolume - at;
                added+=world.Actions.WaterAdded;
                double stored=world.Thermal.HeldWater;
                Note($"water={world.Basin.Water.Volume():F4} input={added:F4} phase={stored:F4} residual={world.Basin.Water.Volume()+stored-initial-added:F4} m3");
                Note($"events={world.Events.Count} terrain={world.Terrain.Revision} active={world.Dynamics.Awake} pieces={world.Pieces.Count}");
            }
            Note($"history={game.Recording} range={game.History.First}..{game.History.Last} retainedMiB={game.History.Bytes/1048576f:F2} audioBlocks={game.Sounds.Blocks} direct={game.Sounds.Field.Direct} echoes={game.Sounds.Field.Echoes}");
            if (game.History.Error!=null) Debug.LogError(game.History.Error);
            game.VerifyFrame = null;
            if (buffer)
            {
                buffer.Release();
                UnityEngine.Object.Destroy(buffer);
                Note($"requests={rendered} mode=HDRP.StandardRequest");
            }
            else
            {
                RenderPipelineManager.endCameraRendering-=Rendered;
                Note($"requests={rendered} mode=Window");
            }
            if (rendered==0) Debug.LogError("Player did not render");
            Application.logMessageReceived -= CountErrors;
            Note($"errors={errors} end={Time.realtimeSinceStartupAsDouble:F4}");
            File.WriteAllText(Path.Combine(path,"report.txt"),log.ToString(),Encoding.UTF8);
            process.Dispose();
            Application.Quit(errors==0 ? 0 : 2);
        }

        IEnumerator Shot(string name)
        {
            yield return null;
            yield return new WaitForEndOfFrame();
            if (!buffer)
            {
                if (rendered==0)
                {
                    Debug.LogError("No native frames");
                    yield break;
                }
                var screen=ScreenCapture.CaptureScreenshotAsTexture();
                if (!screen) { Debug.LogError("No framebuffer available"); yield break; }
                File.WriteAllBytes(Path.Combine(path,name+".png"),screen.EncodeToPNG());
                Note($"shot={name} tick={game.World.Tick} eye={game.Eye.Position} submerged={game.View.Submerged} frames={rendered} screen={screen.width}x{screen.height}");
                UnityEngine.Object.Destroy(screen);
                yield return null;
                yield break;
            }
            var previous = RenderTexture.active;
            var texture = new Texture2D(buffer.width,buffer.height,TextureFormat.RGB24,false);
            try
            {
                RenderTexture.active = buffer;
                texture.ReadPixels(new Rect(0,0,buffer.width,buffer.height),0,0,false);
                File.WriteAllBytes(Path.Combine(path,name+".png"),texture.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous;
                UnityEngine.Object.Destroy(texture);
            }
            Note($"shot={name} tick={game.World.Tick} eye={game.Eye.Position} submerged={game.View.Submerged}");
        }

        IEnumerator Tour()
        {
            game.Clock.Pause(true);
            foreach (Lookout point in Enum.GetValues(typeof(Lookout)))
            {
                game.Eye.Visit(game.World,point);
                yield return Shot(point.ToString());
                if (point==Lookout.Below && !game.View.Submerged) Debug.LogError("Submerged viewpoint missed the water");
            }
            game.Eye.Visit(game.World,Lookout.Pier);
            game.World.Weather.Set(new Vector2(-12,5),.94f,.91f);
            long target = game.World.Tick+360;
            game.Clock.Pause(false);
            while (game.World.Tick<target) yield return null;
            game.Clock.Pause(true);
            yield return Shot("Storm");
        }

        // Keep one process alive as the user moves between generation,
        // replay and branches. Report the same quiescent point on each lap.
        IEnumerator Cycles()
        {
            var view=game.Eye;
            var root=game.Options;
            var initial=game.World.Pieces.Count;
            var baseline=UnityEngine.SceneManagement.SceneManager.sceneCount;
            for (int round=0;round<8;round++)
            {
                var options=root;
                if (round%2==1) options.Seed=4283;
                game.Generate(options);
                game.Clock.Pause(true);
                var live=game.World;
                Examples.Begin(game,Example.Rockfall);
                Examples.Begin(game,Example.Storm);
                Examples.Begin(game,Example.Immersion);
                while (live.Tick<372)
                {
                    for (int i=0;i<4;i++) game.AdvanceOne();
                    yield return null;
                }
                int count=live.Events.Count;
                double volume=live.Basin.Water.Volume();
                var point=live.Pieces.Headstone.Position;
                Require(game.Review() && game.Seek(75),"initial review");
                view.Visit(game.World,Lookout.Below);
                yield return null;
                Require(game.Seek(216) && game.Branch(),"replay and branch");
                Examples.Begin(game,Example.Pier);
                for (int i=0;i<96;i++)
                {
                    game.AdvanceOne();
                    if (i%6==0) yield return null;
                }
                Require(game.Review() && game.Seek(260),"child review");
                yield return null;
                game.ReturnToOriginal();
                Require(game.World==live && live.Tick==372 && live.Events.Count==count &&
                    volume==live.Basin.Water.Volume() && point==live.Pieces.Headstone.Position,"restore");
                game.Generate(root);
                game.Clock.Pause(true);
                live=null;
                // Unity removes old scenes and native objects asynchronously.
                while (UnityEngine.SceneManagement.SceneManager.sceneCount>baseline) yield return null;
                yield return new WaitForEndOfFrame();
                Require(game.World.Tick==0 && game.World.Pieces.Count==initial && game.World.Events.Count==0 &&
                    !game.Reviewing && !game.InBranch && game.History.First==0 && game.History.Last==0 &&
                    game.Sounds.Field.Pending==0,"stale state");
                int meshes=Resources.FindObjectsOfTypeAll<Mesh>().Length;
                int materials=Resources.FindObjectsOfTypeAll<Material>().Length;
                int textures=Resources.FindObjectsOfTypeAll<Texture2D>().Length;
                int objects=Resources.FindObjectsOfTypeAll<GameObject>().Length;
                Note($"cycle={round+1} seed={options.Seed} events={count} volume={volume:F4} head={point:F4} scenes={baseline} meshes={meshes} materials={materials} textures={textures} objects={objects} allocatedMiB={Profiler.GetTotalAllocatedMemoryLong()/1048576f:F1} managedMiB={GC.GetTotalMemory(false)/1048576f:F1}");
            }
            yield return Shot("Restarted");
        }

        IEnumerator Review()
        {
            var original=game.World;
            while (original.Tick<180) yield return null;
            Examples.Begin(game,Example.Rockfall);
            long start=original.Tick;
            while (original.Tick<start+660) yield return null;
            game.Clock.Pause(true);
            long last=original.Tick;
            var head=original.Pieces.Headstone.Position;
            double volume=original.Basin.Water.Volume();
            double time=Time.realtimeSinceStartupAsDouble;
            if (!game.Review() || !game.Seek(start))
            {
                Debug.LogError("Player review failed");
                yield break;
            }
            Note($"reviewOpenMs={(Time.realtimeSinceStartupAsDouble-time)*1000:F1} first={game.History.First} last={last}");
            game.Eye.Visit(game.World,Lookout.Below);
            game.Clock.Speed=1;
            game.Clock.Pause(false);
            yield return Measure(0,624);
            game.Clock.Pause(true);
            if (!game.Seek(start+174) || !game.Branch())
            {
                Debug.LogError("Player branch failed");
                yield break;
            }
            var site=game.World.Basin.Pier+Vector3.right*33;
            float level=game.World.Basin.Height(site.x,site.z);
            game.World.Actions.Submit(new Intervention(Tool.Dig,site,3,1.5f));
            game.AdvanceOne();
            float cut=level-game.World.Basin.Height(site.x,site.z);
            var point=game.BranchPoint;
            game.ReturnToOriginal();
            if (cut<1 || game.World!=original || game.Clock.Tick!=last ||
                original.Pieces.Headstone.Position!=head || volume!=original.Basin.Water.Volume())
                Debug.LogError("Original changed after branch");
            Note($"branch={point} depth={cut:F3}m restored={game.Clock.Tick} at={head:F3}");
        }

        // The default example is a small body above deep water. Measure dry ground,
        // dense construction and forest separately, including the active aftermath.
        IEnumerator LargeEntry(string scenario)
        {
            var w=game.World;
            var b=w.Basin;
            var p=scenario switch
            {
                "bigLake" => b.Lake,
                "bigForest" => w.Forest.Focal?.Position ?? b.Grove,
                _ => w.Settlement.Plots.Length>0 ? w.Settlement.Plots[0] : b.Grove
            };
            p.y=b.Sample(p).Level;
            var tool=game.Input.For(Tool.Entry);
            float size=scenario=="big" ? 8 : tool.Max;
            float speed=scenario=="maximum" ? tool.PowerMax : 13;
            game.Eye.SetView(p+new Vector3(-90,77,-91),p+Vector3.up*11,58);
            var action=new Intervention(Tool.Entry,p,size,speed)
                { Direction=Flight.Direction(Vector3.right,tool.Tilt) };
            Note($"site={p:F3} radius={size} velocity={speed} tilt={tool.Tilt}");
            yield return Measure(180,speed>13 ? 1080 : 1380,()=>Require(w.Actions.Submit(action),"entry accepted"));
            var hit=w.Entry.Solid;
            Note($"primary={hit.Kind} at={hit.At:F3} impact={hit.Time:F5}s hits={w.Entry.Struck} wet={w.Entry.Crossed} cut={w.Entry.Excavated:F1}m3 returned={w.Entry.Rebuilt:F1}m3");
            Require(w.Entry.Struck>0 && hit.Kind==Arrival.Ground,"entry made contact");
        }

        IEnumerator Measure(int warmup, int ticks, Action begin=null)
        {
            while (game.World.Tick < warmup)
            {
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
            }

            var durations = new List<double>(4096);
            var csv = new StringBuilder(615000);
            var costs=game.World.Costs=new FrameCosts();
            // Coroutine samples span the previous render and this frame's
            // Update. Keep these intervals separate from the driver counters,
            // which may describe an earlier frame and occasionally report 0.
            RenderPipelineManager.beginCameraRendering+=BeginScene;
            RenderPipelineManager.endCameraRendering+=EndScene;
            csv.Append("tick,ms,limited,awake,quads,burning,revision,hot,smoke,events,frame,collections,probe,preCamera,camera,postCamera,update");
            costs.Header(csv);
            csv.AppendLine(",main,render,wait,gpu,cpuFrameTime,frameStartTimestamp,counterFrame");
            int before = rendered;
            begin?.Invoke();
            long start = game.World.Tick;
            double time = Time.realtimeSinceStartupAsDouble, previous = time;
            long ram = 0;
            int limited = 0, valid = 0, gpuValid = 0;
            int gc=GC.CollectionCount(0);
            double probe=0;
            int awake=0,quads=0,burning=0,smoke=0;
            double main = 0, draw = 0, gpu = 0, wait = 0;
            const int lag=4;
            var pending=new StringBuilder[lag];
            var due=new int[lag];
            int head=0;
            ulong lastStamp=0;
            for (int i=0;i<lag;i++) pending[i]=new StringBuilder(540);

            void FinishSample()
            {
                var row=pending[head];
                if (row.Length==0) return;
                FrameTiming ft=default;
                if (due[head]!=Time.frameCount) Debug.LogError("Timing sequence interrupted");
                if (FrameTimingManager.GetLatestTimings(1,timings)>0 &&
                    (timings[0].frameStartTimestamp==0 || timings[0].frameStartTimestamp>lastStamp))
                {
                    ft=timings[0];
                    lastStamp=ft.frameStartTimestamp;
                    main+=ft.cpuMainThreadFrameTime;
                    draw+=ft.cpuRenderThreadFrameTime;
                    wait+=ft.cpuMainThreadPresentWaitTime;
                    valid++;
                    if (ft.gpuFrameTime>0)
                    {
                        gpu+=ft.gpuFrameTime;
                        gpuValid++;
                    }
                }
                csv.Append(row).AppendFormat(CultureInfo.InvariantCulture,",{0:F4},{1:F4},{2:F4},{3:F4},{4:F4},{5},{6}",
                    ft.cpuMainThreadFrameTime,ft.cpuRenderThreadFrameTime,ft.cpuMainThreadPresentWaitTime,
                    ft.gpuFrameTime,ft.cpuFrameTime,ft.frameStartTimestamp,Time.frameCount).AppendLine();
                row.Clear();
            }

            while (game.World.Tick-start < ticks)
            {
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                double dt = (now-previous)*1000;
                double preCamera=costs.Rendering-previous;
                double camera=costs.Rendered-costs.Rendering;
                double postCamera=costs.UpdateStart-costs.Rendered;
                double update=now-costs.UpdateStart;
                previous = now;
                int collections=GC.CollectionCount(0);
                durations.Add(dt);
                if (game.Clock.Limited) limited++;
                FinishSample();
                var row=pending[head];
                due[head]=Time.frameCount+lag;
                head=(head+1)%lag;
                var w=game.World;
                awake=Math.Max(awake,w.Dynamics.Awake);
                quads=Math.Max(quads,game.View.Quads);
                var heat=w.Thermal;
                burning=Math.Max(burning,heat.Burning+heat.LitPieces);
                smoke=Math.Max(smoke,heat.Smoke.Count);
                row.AppendFormat(CultureInfo.InvariantCulture,"{0},{1:F4},{2},{3},{4},{5},{6},{7},{8},{9}",
                    game.World.Tick,dt,game.Clock.Limited?1:0,w.Dynamics.Awake,game.View.Quads,
                    heat.Burning+heat.LitPieces,w.Terrain.Revision,heat.Active,heat.Smoke.Count,w.Events.Count);
                row.AppendFormat(CultureInfo.InvariantCulture,",{0},{1},{2:F4},{3:F4},{4:F4},{5:F4},{6:F4}",
                    Time.frameCount,collections-gc,probe,preCamera*1000,camera*1000,postCamera*1000,update*1000);
                gc=collections;
                costs.Append(row);
                if (durations.Count%48==1)
                {
                    ram = Math.Max(ram,Profiler.GetTotalAllocatedMemoryLong());
                }
                probe=(Time.realtimeSinceStartupAsDouble-now)*1000;
            }
            RenderPipelineManager.beginCameraRendering-=BeginScene;
            RenderPipelineManager.endCameraRendering-=EndScene;
            game.World.Costs=null;
            double wall = previous-time;
            int count = durations.Count;
            if (rendered-before < count-1) Debug.LogError("Missing renders in player sample");
            // Recover the delayed hardware timestamps for the last four
            // sampled frames without advancing the scenario or its clock.
            game.Clock.Pause(true);
            for (int i=0;i<lag;i++)
            {
                FrameTimingManager.CaptureFrameTimings();
                yield return null;
                FinishSample();
                head=(head+1)%lag;
            }
            durations.Sort();
            int p99 = Mathf.Clamp(Mathf.CeilToInt(.99f*count)-1,0,count-1);
            Note($"tick={start}..{game.World.Tick} samples={count} seconds={wall:F4} fps={count/wall:F2} p99={durations[p99]:F3}ms max={durations[count-1]:F3}ms speed={(game.World.Tick-start)/(60*wall):F5} limited={limited}");
            Note($"peakAwake={awake} peakQuads={quads} peakFire={burning} peakSmoke={smoke}");
            Note($"timings={valid} cpu={main/valid:F3} render={draw/valid:F3} wait={wait/valid:F3} gpu={gpu/Math.Max(1,gpuValid):F3} ms gpuSamples={gpuValid} allocatedMiB={ram>>20}");
            File.WriteAllText(Path.Combine(path,"frames.csv"),csv.ToString(),Encoding.UTF8);
        }
    }
}
