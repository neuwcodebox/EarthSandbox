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
            if (mode.StartsWith("veil",StringComparison.Ordinal))
            {
                var setup=game.Options;
                setup.Climate=mode.StartsWith("veilWet",StringComparison.Ordinal) ? .89f : .09f;
                game.Generate(setup);
                game.Clock.Pause(true);
                yield return null;
            }
            if (mode.StartsWith("forestSlip",StringComparison.Ordinal) || mode.StartsWith("island",StringComparison.Ordinal))
            {
                var setup=game.Options;
                setup.Seed=mode.StartsWith("island",StringComparison.Ordinal) ? 1733 : 4283;
                game.Generate(setup);
                game.Clock.Pause(true);
            }
            var lens = game.Eye.Lens;
            var world = game.World;
            Note($"display={Screen.width}x{Screen.height} render={lens.scaledPixelWidth}x{lens.scaledPixelHeight} seed={game.Options.Seed} start={boot:F4}s first={Time.realtimeSinceStartupAsDouble:F4}s world={world.ConstructionMs:F2}ms trees={world.Forest.Trees.Count} pieces={world.Pieces.Count}");
            Note($"workers={Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount} logical={SystemInfo.processorCount}");
            double initial = world.Basin.Water.Volume();
            double at = world.Basin.SpringVolume + world.Basin.Water.BoundaryVolume + world.Weather.RainVolume;
            string scenario=mode;
            if (scenario.EndsWith("Hidden",StringComparison.Ordinal))
            {
                game.Hud.SetVisible(false);
                scenario=scenario.Substring(0,scenario.Length-6);
            }
            switch (scenario)
            {
                case "islandVent":
                case "ventDeep":
                case "ventShore": yield return Checked(SubmarineTrial(scenario)); break;
                case "rootFill": yield return Checked(RootFill()); break;
                case "cloudHigh":
                case "cloudLow":
                case "radiance":
                case "radianceMid": yield return Checked(RadianceTrial(scenario)); break;
                case "orbMax":
                case "giant": yield return Checked(ExtremeTrial(scenario=="giant")); break;
                case "eruption":
                case "eruptionLoad":
                case "island":
                case "profile":
                case "profileHigh":
                case "tsunami":
                case "slipFlat":
                case "vortexWide":
                case "vortexBank":
                case "slip":
                case "vortex":
                case "tsunamiLoad":
                case "slipLoad":
                case "vortexLoad": yield return Checked(DisasterTrial(scenario)); break;
                case "forestSlip": yield return Checked(ForestSlip()); break;
                case "seismic":
                case "aloft":
                case "buried":
                case "shock": yield return Checked(TremorTrial(scenario)); break;
                case "disasterUI":
                case "faultUI":
                case "blastUI":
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
                case "live":
                case "display":
                case "window":
                    yield return Interact();
                    break;
                case "blast":
                case "shallowWater":
                case "deepWater":
                case "submerged":
                case "blastLake":
                case "blastAir":
                case "blastEdge":
                    yield return Checked(BurstFrames(scenario)); break;
                case "orbLoad":
                case "burstLoad":
                case "burstTrain":
                    yield return Checked(BurstLoad(scenario=="burstTrain",scenario=="orbLoad")); break;
                case "waterViews": yield return Checked(WaterViews()); break;
                case "stoneLake":
                case "stoneLand": yield return Checked(DarkFlight(scenario=="stoneLake")); break;
                case "flood":
                case "fault":
                case "inferno": yield return Checked(Extreme(scenario)); break;
                case "runoff": yield return Checked(Runoff()); break;
                case "hotLake": yield return Checked(HotLake()); break;
                case "gale": yield return Checked(Gale()); break;
                case "atlas": yield return Checked(Atlas()); break;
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
                case "glow":
                case "roof":
                case "bark":
                    yield return HeatFrames(scenario); break;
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
                case "cascade":
                    yield return Cascade(); break;
                case "veilDry":
                case "veilWet":
                    yield return LargeEntry("maximum"); break;
                case "big":
                case "formerMax":
                case "maximum":
                case "bigLake":
                case "bigForest":
                    yield return LargeEntry(scenario); break;
                case "quake":
                    yield return Measure(240,780,()=>Examples.Begin(game,Example.Quake)); break;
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
            Note($"audioBlocks={game.Sounds.Blocks} direct={game.Sounds.Field.Direct} echoes={game.Sounds.Field.Echoes}");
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

        int TreeCheck()
        {
            int lost=0,remaining=0;
            float load=0;
            foreach (var tree in game.World.Forest.Trees)
            {
                if (tree.Fragment) continue;
                if (tree.Uprooted || tree.Removed || tree.Mobile) { lost++; continue; }
                remaining++;
                load=Mathf.Max(load,tree.WindLoad);
                Require((tree.Origin-tree.Position).sqrMagnitude<1e-6f,"Root pose drift");
            }
            Note($"trees standing={remaining} detached={lost} maxWindLoad={load:F5}");
            return lost;
        }

        IEnumerator ForestSlip()
        {
            var w=game.World;
            var target=w.Forest.Focal;
            var start=target.Position;
            var root=start-target.Basis*Vector3.up*(.5f*target.Size.y);
            var source=root-Vector3.right*4;
            var at=root+new Vector3(5,0,-13);
            at.y=w.Basin.Height(at.x,at.z)+2;
            game.Eye.SetView(at,start,60);
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            yield return Shot("Stand");
            Require(w.Actions.Submit(new Intervention(Tool.Quake,source,24,1.5f)
                { Direction=Vector3.right,Duration=.82f }),"Forest quake");
            for (int step=1;step<=240;step++)
            {
                game.AdvanceOne();
                if (step is 12 or 34 or 60 or 240) yield return Shot($"Step{step}");
                else if (step%30==0) yield return null;
            }
            Note($"forest base={root:F2} uplift={target.Position.y-start.y:F3} support={target.SupportedFraction:F3}");
            Require(TreeCheck()==0 && target.Position.y>start.y+1,"Supported trees should follow the bed");
        }

        IEnumerator TremorTrial(string scenario)
        {
            game.Clock.Pause(true);
            var w=game.World;
            var eye=game.Eye;
            var b=w.Basin;
            bool shock=scenario=="shock",high=scenario=="aloft",deep=scenario=="buried";
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            var at=b.Grove;
            at.y=b.Height(at.x,at.z);
            var from=at+(b.Lake-at).normalized*32;
            from.y=b.Height(from.x,from.z);
            var position=at+Vector3.up*(shock ? 119 : high ? 80 : 1.7f);
            eye.SetView(position,from+Vector3.up*2);
            var aim=eye.Pose.Forward;
            var test=from+Vector3.right*4;
            float bed=b.Height(test.x,test.z);
            var tip=test+Vector3.forward*15;
            float end=b.Height(tip.x,tip.z);
            var action=shock ? new Intervention(Tool.Blast,from,48,18) :
                new Intervention(Tool.Quake,from,24,1.5f) { Direction=Vector3.right,Duration=.82f,
                    NormalFault=deep,Burial=deep ? 24 : 0 };
            Require(w.Actions.Submit(action),"Submit");
            yield return Shot("Frame0");
            var bus=new AudioBus(game.Sounds.Library);
            var audio=new Hearing(bus) { Background=0 };
            var block=new float[2*48000/60];
            int audible=0;
            float loudest=0;
            audio.Listen(w,eye.Position,eye.Lens.transform.right,1);
            float angle=0,level=0,arrival=0,compression=0,shear=0;
            int movement=0,sound=0,p=0,s=0,lip=0,edge=0;
            for (int i=1;i<=270;i++)
            {
                game.AdvanceOne();
                float a=eye.Offset(0).magnitude,r=eye.Rumble(0);
                audio.Listen(w,eye.Position,eye.Lens.transform.right,1,r);
                bus.Render(block,2,48000);
                foreach (float sample in block) loudest=Mathf.Max(loudest,Mathf.Abs(sample));
                if (audible==0 && loudest>.001f) audible=i;
                float k=Mathf.Abs(w.Waves.Ground.Sample(at.x,at.z)),l=Mathf.Abs(w.Waves.Shear.Sample(at.x,at.z));
                if (p==0 && k>.003f) p=i;
                if (s==0 && l>.003f) s=i;
                if (movement==0 && a>.008f) movement=i;
                if (sound==0 && r>.001f) sound=i;
                if (lip==0 && Mathf.Abs(b.Height(test.x,test.z)-bed)>.0001f) lip=i;
                if (edge==0 && Mathf.Abs(b.Height(tip.x,tip.z)-end)>.0001f) edge=i;
                compression=Mathf.Max(k,compression);
                shear=Mathf.Max(l,shear);
                angle=Mathf.Max(a,angle);
                level=Mathf.Max(r,level);
                if (shock && arrival==0 && w.Entry.Strikes.Count>0)
                {
                    var e=w.Entry.Strikes[0];
                    arrival=e.Time+Travel.AirTime(e.At,eye.Position,w.Weather);
                }
                if (i==movement) Note($"motion time={w.Seconds:F4} predictedAir={arrival:F4} offset={eye.Offset(0):F3}");
                if (i is 6 or 10 or 14 or 19 or 24 or 40 or 90 || i==movement ||
                    shock && arrival>0 && (i==movement+2 || i==movement+6))
                {
                    yield return Shot($"Frame{i}");
                    Note($"step={i} offset={eye.Offset(0):F3} rumble={r:F4}");
                    Require((eye.Pose.Forward-aim).sqrMagnitude<1e-7f,"Camera drift");
                    if (i==movement && shock) Require(Mathf.Abs(w.Seconds-arrival)<.025f,"3D shock time");
                    if (i==movement && !shock)
                    {
                        eye.ShakeScale=0;
                        yield return null;
                        Require((eye.Lens.transform.forward-aim).sqrMagnitude<1e-7f && eye.Rumble(0)==r,"Shake toggle");
                        eye.ShakeScale=1;
                    }
                }
                else if (i%24==0) yield return null;
            }
            float delta=b.Height(test.x,test.z)-bed;
            Note($"peak tilt={angle:F4} rumble={level:F4} P={compression:F4}@{p} S={shear:F4}@{s} motion={movement} sound={sound} lip={lip} tip={edge} slip={delta:F3} residual={eye.Offset(0).magnitude:F6}");
            Note($"audio onset={audible} peak={loudest:F4}");
            if (!shock && !high)
            {
                Require(audible>0 && Mathf.Abs(audible-sound)<=1,"Audible output delayed");
                Require(TreeCheck()==0,"Rooted trees released by ordinary tremor");
            }
            Require(eye.Offset(0).magnitude<.015f && eye.Rumble(0)<.02f,"Motion settled");
            if (shock) Require(movement>0 && angle>.04f,"Air shock");
            else
            {
                Require(p>0 && s>p && edge>lip && lip>0,"Finite propagation");
                Require(deep ? delta<0 && delta>-.6f : delta>.8f,"Fault throw");
                if (high) Require(angle<.04f && level<.04f,"Aloft");
                else Require(movement>0 && sound>0 && Mathf.Abs(movement-sound)<=2 && angle>.06f,"Local response");
            }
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

        // Repeat the public generate, visit and rockfall paths for consecutive worlds.
        IEnumerator Gale()
        {
            game.Clock.Pause(true);
            var w=game.World;
            var tree=w.Forest.Focal;
            var bottom=tree.Position-tree.Node.up*(tree.Size.y*.5f);
            game.Eye.SetView(bottom+new Vector3(-7,19,-18),bottom+Vector3.up*4,62);
            Require(w.Actions.Submit(new Intervention(Tool.Wind,bottom,22,47)
                {Direction=Vector3.right,Duration=6}),"Wind accepted");
            int tall=0,fallen=0;
            foreach(int tick in new[] {45,120,180,240,360,540,720})
            {
                yield return Until(tick,12);
                tall=fallen=0;
                float spin=0;
                foreach(var p in w.Dynamics.Bodies)
                {
                    if(!p.Mobile || p.Kind!=PieceKind.Tree || p.Size.y<3) continue;
                    tall++;
                    if(Mathf.Abs(p.Node.up.y)<.5f) fallen++;
                    spin=Mathf.Max(spin,Mathf.Abs(Vector3.Dot(p.Node.up,p.Body.angularVelocity)));
                }
                Note($"gale tick={tick} mobile={tall} fallen={fallen} spin={spin:F3}");
                Require(spin<2*Mathf.PI,"Excessive axial spin");
                yield return Shot($"Gale{tick}");
            }
            Require(tall>0 && fallen>0,"Wind should leave fallen trees");
        }

        IEnumerator Atlas()
        {
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            for (int seed=1729;seed<1736;seed++)
            {
                var options=WorldOptions.Default;
                options.Seed=seed;
                if (game.Options.Seed!=seed) game.Generate(options);
                game.Clock.Pause(true);
                var w=game.World;
                var b=w.Basin;
                float high=0;
                int wet=0;
                for (int k=0;k<b.Water.Cells.Length;k++)
                {
                    if (b.Water.Cells[k].Depth>Basin.Film) wet++;
                    high=Mathf.Max(high,b.Water.Bed[k]);
                }
                var form=b.Shape.Form;
                game.Eye.Visit(w,Lookout.Overview);
                yield return null;
                yield return Shot($"Shore{seed}");
                game.Eye.SetView(new Vector3(0,161,-105),new Vector3(145,69,376),69);
                yield return Shot($"Horizon{seed}");
                game.Eye.SetView(new Vector3(0,661,-72),new Vector3(0,6,7),66);
                yield return Shot($"Land{seed}");
                game.Eye.Visit(w,Lookout.Below);
                yield return null;
                yield return new WaitForEndOfFrame();
                Require(game.View.Submerged,$"Submerged viewpoint {seed}");
                Require(w.Settlement.Plots.Length>0 && w.Forest.Focal!=null,$"Village and trees {seed}");
                Require(high<185,$"Land below editable ceiling {seed}");
                Examples.Begin(game,Example.Rockfall);
                var block=w.Pieces.Headstone;
                var start=block.Position;
                yield return Until(w.Tick+109);
                yield return Shot($"Rock{seed}");
                float moved=Vector3.Distance(block.Position,start);
                Note($"atlas seed={seed} form={form} lake={b.Lake:F1} radius={b.Shape.Radius} water={100f*wet/b.Water.Cells.Length:F2}% high={high:F1} trees={w.Forest.Trees.Count} plots={w.Settlement.Plots.Length} ms={w.ConstructionMs:F2} released={block.Support==Fixing.Free || block.Removed} movement={moved:F2}");
                Require(block.Removed || moved>.1f,$"Unseat {seed}");
            }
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

        // Alternate active worlds in one process. Compare the same quiet point on each lap.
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
                view.Visit(game.World,Lookout.Below);
                yield return null;
                Require(game.World==live && live.Tick==372 && live.Events.Count==count &&
                    volume==live.Basin.Water.Volume() && point==live.Pieces.Headstone.Position,"movement on pause");
                Examples.Begin(game,Example.Pier);
                for (int i=0;i<96;i++)
                {
                    game.AdvanceOne();
                    if (i%6==0) yield return null;
                }
                Require(live.Tick==468 && live.Events.Count>count,"No new contacts");
                game.Generate(root);
                game.Clock.Pause(true);
                live=null;
                // Unity removes old scenes and native objects asynchronously.
                while (UnityEngine.SceneManagement.SceneManager.sceneCount>baseline) yield return null;
                yield return new WaitForEndOfFrame();
                Require(game.World.Tick==0 && game.World.Pieces.Count==initial && game.World.Events.Count==0 &&
                    game.Sounds.Field.Pending==0,"stale state");
                int meshes=Resources.FindObjectsOfTypeAll<Mesh>().Length;
                int materials=Resources.FindObjectsOfTypeAll<Material>().Length;
                int textures=Resources.FindObjectsOfTypeAll<Texture2D>().Length;
                int objects=Resources.FindObjectsOfTypeAll<GameObject>().Length;
                Note($"cycle={round+1} seed={options.Seed} events={count} volume={volume:F4} head={point:F4} scenes={baseline} meshes={meshes} materials={materials} textures={textures} objects={objects} allocatedMiB={Profiler.GetTotalAllocatedMemoryLong()/1048576f:F1} managedMiB={GC.GetTotalMemory(false)/1048576f:F1}");
            }
            yield return Shot("Restarted");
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
            float size=scenario=="big" ? 8 : scenario=="formerMax" ? 16 : tool.Max;
            float speed=scenario=="maximum" ? tool.PowerMax : scenario=="formerMax" ? 26 : 13;
            bool capture=mode.StartsWith("veil",StringComparison.Ordinal) ||
                Array.IndexOf(Environment.GetCommandLineArgs(),"-earth-frames")>=0;
            game.Eye.SetView(p+(capture ? new Vector3(-66,113,-96) : new Vector3(-90,77,-91)),p+Vector3.up*11,58);
            var action=new Intervention(Tool.Entry,p,size,speed)
                { Direction=Flight.Direction(Vector3.right,tool.Tilt) };
            Note($"site={p:F3} radius={size} velocity={speed} tilt={tool.Tilt}");
            if (capture) yield return EntryFrames(action);
            else yield return Measure(180,speed>13 ? 1080 : 1380,()=>Require(w.Actions.Submit(action),"entry accepted"));
            var hit=w.Entry.Solid;
            Note($"primary={hit.Kind} at={hit.At:F3} impact={hit.Time:F5}s hits={w.Entry.Struck} wet={w.Entry.Crossed} cut={w.Entry.Excavated:F1}m3 returned={w.Entry.Rebuilt:F1}m3");
            Require(w.Entry.Struck>0 && hit.Kind==Arrival.Ground,"entry made contact");
        }

        // Two additional ordinary inputs reuse the basin while the first
        // impact is still shaking the water and heating nearby pieces.
        IEnumerator Cascade()
        {
            var w=game.World;
            var b=w.Basin;
            var entry=game.Input.For(Tool.Entry);
            var homes=w.Settlement.Plots;
            var p=homes.Length>0 ? homes[0] : b.Grove;
            p.y=b.Sample(p).Level;
            var stand=w.Forest.Focal?.Position ?? b.Grove;
            stand.y=b.Sample(stand).Level;

            void Submit(Vector3 site,float speed,Vector3 heading)
            {
                var action=new Intervention(Tool.Entry,site,entry.Max,speed)
                    { Direction=Flight.Direction(heading,entry.Tilt) };
                Require(w.Actions.Submit(action),"successive entries accepted");
            }

            var aim=(p+stand+b.Lake)/3+Vector3.up*9;
            float distance=Mathf.Max(1,(p-stand).magnitude/154);
            game.Eye.SetView(aim+new Vector3(-112,112,-137)*distance,aim,58);
            void Begin()
            {
                Submit(p,entry.PowerMax,Vector3.right);
                Submit(b.Lake,17,-Vector3.right);
                Submit(stand,13,Vector3.forward);
            }

            if (Array.IndexOf(Environment.GetCommandLineArgs(),"-earth-frames")<0)
                yield return Measure(180,2700,Begin);
            else
            {
                game.Clock.Pause(true);
                yield return Until(180);
                yield return Shot("Before");
                Begin();
                var eye=game.Eye.Position;
                foreach (int t in new[]{471,482,513,575,640,710,780,930,1100,1350,1680,2160,2520,2880})
                {
                    yield return Until(t);
                    var d=w.Dynamics;
                    int under=0,tilted=0,fast=0;
                    foreach (var part in d.Bodies)
                    {
                        if (!part.Mobile) continue;
                        var at=part.Body.worldCenterOfMass;
                        if (!float.IsFinite(at.sqrMagnitude)) throw new InvalidOperationException("Invalid debris");
                        if (Basin.Contains(at.x,at.z) && at.y<b.Height(at.x,at.z)-.27f)
                        {
                            if (under<6)
                            {
                                float depth=b.Height(at.x,at.z)-at.y;
                                float corner=d.Supports.Clearance(part,part.Position,part.Rotation);
                                Note($"buried {t} #{part.Id} {part.Kind} size={part.Size:F2} at={at:F3} depth={depth:F3} hull={corner:F3} sleep={part.Body.IsSleeping()} hit={part.ContactTime:F3} born={part.BrokenAt} tilt={part.Node.up.y:F3} pose={part.Position:F3} rigid={part.Body.position:F3}");
                            }
                            under++;
                        }
                        if (part.Kind==PieceKind.Tree && Mathf.Abs(part.Node.up.y)<.25f) tilted++;
                        if (part.Body.linearVelocity.sqrMagnitude>16) fast++;
                    }
                    Note($"chain {t} hits={w.Entry.Struck} awake={d.Awake} fast={fast} fallen={tilted} below={under} burn={w.Thermal.Burning}+{w.Thermal.LitPieces} smoke={w.Thermal.SmokeCount}");
                    yield return Shot($"Wide{t:0000}");
                    if (t>=780)
                    {
                        Vector3 focus=t==930 || t==1350 || t==2160 ? stand : p;
                        var target=focus;
                        target.y=b.Sample(target).Level+6;
                        var pos=target+new Vector3(-37,29,-26);
                        pos.y=Mathf.Max(pos.y,b.Height(pos.x,pos.z)+6);
                        game.Eye.SetView(pos,target,61);
                        yield return Shot($"Near{t:0000}");
                        game.Eye.SetView(eye,aim,58);
                    }
                }
            }
            Note($"primary={w.Entry.Struck} contacts wet={w.Entry.Crossed} cut={w.Entry.Excavated:F1}m3 returned={w.Entry.Rebuilt:F1}m3 fines={w.Entry.Fines:F4}m3");
            Require(w.Entry.Struck>=3 && w.Entry.Working==0,"three entries resolved");
        }

        IEnumerator EntryFrames(Intervention action)
        {
            var w=game.World;
            game.Clock.Pause(true);
            yield return Until(180);
            Require(w.Actions.Submit(action),"entry accepted");
            yield return Shot("Before");
            while (w.Entry.Struck==0 && w.Tick<60*120)
            {
                for (int i=0;i<6 && w.Entry.Struck==0;i++) game.AdvanceOne();
                yield return null;
            }
            long contact=w.Tick;
            var view=game.Eye.Position;
            if (w.Entry.Blooms.Count>0)
            {
                var bloom=w.Entry.Blooms[0];
                var anchor=game.Eye.Pose;
                var pos=bloom.At+new Vector3(0,-4500,12500);
                game.Eye.SetView(pos,bloom.At,43);
                yield return Shot("Breakup");
                game.Eye.Restore(anchor);
            }
            bool humidityTest=mode.StartsWith("veil",StringComparison.Ordinal);
            var frames=humidityTest ? new[] { 0,2,4,6,8,10,13,16,20,24,28,33,38,44,50,61,90,126 } :
                new[] { 0,1,3,7,15,30,55,90,150,240,360,540,780,1080 };
            float peak=0,contrast=0;
            foreach (int age in frames)
            {
                yield return Until(contact+age,4);
                contrast=0;
                float extent=0;
                int count=0;
                foreach (var front in w.Waves.Mist.Clouds)
                {
                    if (!front.Observe(w.ScreenTime,out float r,out float gain,out _)) continue;
                    count++;
                    contrast=Math.Max(contrast,gain);
                    extent=Math.Max(extent,r);
                }
                peak=Math.Max(contrast,peak);
                Note($"condensation age={age} humidity={game.Options.Climate:F2} count={count} radius={extent:F1} opacity={contrast:F3}");
                float air=0,ground=0;
                foreach (float value in w.Waves.Air.Value) air=Math.Max(air,Math.Abs(value));
                foreach (float value in w.Waves.Ground.Value) ground=Math.Max(ground,Math.Abs(value));
                int standing=0;
                foreach (var tree in w.Forest.Trees)
                    if (tree.Attached) standing++;
                HeatReport(age);
                Note($"age={age} air={air:F2} ground={ground:F3} standing={standing} events={w.Events.Count} bodies={w.Dynamics.Awake} land={w.Thermal.Burning} wood={w.Thermal.LitPieces} liquid={w.Thermal.Flowing:F2} smoke={w.Thermal.SmokeCount} sprites={game.View.Quads}");
                yield return Shot($"Wide{age:0000}");
                if (age is 150 or 540 && w.Entry.Blooms.Count>0)
                {
                    var bloom=w.Entry.Blooms[0];
                    var anchor=game.Eye.Pose;
                    game.Eye.SetView(bloom.At+new Vector3(0,-4500,12500),bloom.At,43);
                    yield return Shot($"Wake{age:0000}");
                    game.Eye.Restore(anchor);
                }
                if(age==15 || age==30 || age==150 || age==240 || age==540)
                {
                    game.View.Layer=age switch { 15 => 2, 30 => 3, 150 => 1, 240 => 7, _ => 6 };
                    yield return null;
                    yield return Shot($"Field{age:0000}");
                    game.View.Layer=0;
                }
                if (age is 15 or 55 or 150 or 360 or 780 or 1080 ||
                    humidityTest && age is 6 or 10 or 13 or 16 or 20 or 28 or 44)
                {
                    var p=action.Point;
                    var eye=p+new Vector3(12,33,-55);
                    eye.y=Math.Max(eye.y,w.Basin.Sample(eye).Level+3);
                    game.Eye.SetView(eye,p+Vector3.up*4,64);
                    yield return Shot($"Near{age:0000}");
                    game.Eye.SetView(view,p+Vector3.up*11,58);
                }
            }
            if (humidityTest)
            {
                bool humid=game.Options.Climate>.5f;
                Require((humid ? peak>.35f : peak==0) && contrast==0,"Transient cloud responds to humidity");
            }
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
            var load=Array.IndexOf(Environment.GetCommandLineArgs(),"-earth-load")>=0 ? new LoadSample() : null;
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
                smoke=Math.Max(smoke,heat.SmokeCount);
                row.AppendFormat(CultureInfo.InvariantCulture,"{0},{1:F4},{2},{3},{4},{5},{6},{7},{8},{9}",
                    game.World.Tick,dt,game.Clock.Limited?1:0,w.Dynamics.Awake,game.View.Quads,
                    heat.Burning+heat.LitPieces,w.Terrain.Revision,heat.Active,heat.SmokeCount,w.Events.Count);
                row.AppendFormat(CultureInfo.InvariantCulture,",{0},{1},{2:F4},{3:F4},{4:F4},{5:F4},{6:F4}",
                    Time.frameCount,collections-gc,probe,preCamera*1000,camera*1000,postCamera*1000,update*1000);
                gc=collections;
                costs.Append(row);
                load?.Sample(w);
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
            Note($"landTriangles={game.World.Land.TriangleCount}");
            Note($"timings={valid} cpu={main/valid:F3} render={draw/valid:F3} wait={wait/valid:F3} gpu={gpu/Math.Max(1,gpuValid):F3} ms gpuSamples={gpuValid} allocatedMiB={ram>>20}");
            if (load!=null) File.WriteAllText(Path.Combine(path,"load.csv"),load.ToString(),Encoding.UTF8);
            File.WriteAllText(Path.Combine(path,"frames.csv"),csv.ToString(),Encoding.UTF8);
        }
    }
}
