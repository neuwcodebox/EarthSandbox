using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EarthSandbox
{
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed class SandboxGame : MonoBehaviour
    {
        public SimulationClock Clock { get; } = new SimulationClock();
        public Experiment World { get; private set; }
        public Observer Eye { get; private set; }
        public Manipulator Input { get; private set; }
        public Soundscape Sounds { get; private set; }
        public Hud Hud { get; private set; }

        public EnvironmentView View { get; private set; }
        public WorldOptions Options { get; private set; } = WorldOptions.Default;
        int generation;
        Action<long> simulate;
        bool quitting;
        double previousFrame;

        void Start()
        {
            if (!Application.isEditor)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = 120;
                // A regular launch explores a new world. Scripted comparisons use a repeatable seed.
                if (Array.IndexOf(Environment.GetCommandLineArgs(),"-earth-verify")<0)
                {
                    var start=Options;
                    start.Seed=Guid.NewGuid().GetHashCode();
                    Options=start;
                }
            }
            Eye = new Observer(GetComponent<Camera>());
            View = new EnvironmentView(Eye.Lens);
            Input = new Manipulator(this);
            Sounds = Soundscape.Create(transform);
            Restart();
            Hud = new Hud(this);
            PlayerCheck.Begin(this);
        }

        public void Restart()
        {
            Generate(Options);
        }

        public void Generate(WorldOptions options)
        {
            var next = new Experiment(++generation, options, View);
            // Dismiss the old world's UI before accepting input for the new one.
            // A reset can run after Update, even while the HUD is hidden.
            Hud?.Close();
            Options = options;
            Hud?.ShowMeters(false);
            Input.Reset();
            Sounds.Field.Reset();
            World?.Dispose();
            World = next;
            simulate = Progress;
            Clock.Reset();
            Eye.Visit(World,Lookout.Overview);
            View.Present(World, Eye.Position);
            previousFrame = Time.realtimeSinceStartupAsDouble;
        }

        public void Plant(float density)
        {
            Input.Cancel();
            World.Forest.SetCover(density);
            var options=Options;
            options.TreeCover=World.Forest.Cover;
            Options=options;
            Physics.SyncTransforms();
            previousFrame=Time.realtimeSinceStartupAsDouble;
        }

        public void AdvanceOne() => Clock.SingleStep(simulate);

        public void TogglePause() => Clock.Pause(!Clock.Paused);

        void Progress(long tick)
        {
            if (!Clock.Paused && Clock.Speed<1) World.Motion.Capture(World);
            else World.Motion.Reset();
            World.Step(tick);
            Eye.Constrain(World);
            Eye.Sense(World);
            World.Costs?.Mark(Stage.Camera);
        }

        void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (World.Costs!=null) World.Costs.UpdateStart=now;
            double elapsed = now - previousFrame;
            previousFrame = now;
            var k = Keyboard.current;
            bool modal = Hud.Keys(k);
            if (!modal) Eye.ReadInput(Mathf.Min(0.05f, (float)elapsed));
            if (k != null && !modal)
            {
                if (k.f11Key.wasPressedThisFrame) Eye.ToggleEntry();
                if (k.gKey.wasPressedThisFrame) Eye.SetMode(Eye.Mode == CameraMode.Walk ? CameraMode.Free : CameraMode.Walk);
                if (k.fKey.wasPressedThisFrame) Eye.SetMode(Eye.Mode == CameraMode.Fixed ? CameraMode.Free : CameraMode.Fixed);
                if (k.leftBracketKey.wasPressedThisFrame) Clock.Speed = Mathf.Max(1f/32,Clock.Speed*.5f);
                if (k.rightBracketKey.wasPressedThisFrame) Clock.Speed = Mathf.Min(4,Clock.Speed*2);
                if (k.backslashKey.wasPressedThisFrame) Clock.Speed = 1;
                if (k.rKey.wasPressedThisFrame) { Restart(); return; }
                if (k.nKey.wasPressedThisFrame)
                {
                    var next = Options;
                    next.Seed = unchecked(next.Seed + 1);
                    Generate(next);
                    return;
                }
                if (k.vKey.wasPressedThisFrame)
                {
                    if (World.Weather.State.TargetRain > 0) World.Weather.Set(new Vector2(2.7f,1.5f),.29f,0);
                    else World.Weather.Set(new Vector2(-12,5),.94f,.91f);
                }
                if (k.spaceKey.wasPressedThisFrame) TogglePause();
            }
            Eye.Present(World.Motion.Back);
            if (!modal) Input.Read(!Application.isFocused || Hud.PointerBlocked);
            else if (Input.Dragging) Input.Cancel();
            if (!modal && k!=null && k.periodKey.wasPressedThisFrame) AdvanceOne();
            World.Costs?.Begin();
            Clock.Advance(elapsed, simulate);
            // Paint before binding the slow-motion transform on the same renderer.
            World.Pieces.PaintChanges();
            World.Costs?.Mark(Stage.Materials);
            World.Motion.Show(World,Clock.DisplayBack);
            Eye.Constrain(World,true);
            Eye.Present(World.Motion.Back);
            Input.DrawGrip();
            World.Surface.Prepare(World.Tick,World.Motion.Back);
            World.Costs?.Mark(Stage.Surface);
            try
            {
                World.Forest.Draw(Eye.Lens,View.Layer>=6);
                World.Costs?.Mark(Stage.Trees);
            }
            finally { World.Surface.Commit(); }
            World.Costs?.Mark(Stage.Surface);
            Sounds.Field.Listen(World,Eye.Position,Eye.Lens.transform.right,Clock.Paused ? 0 : Clock.Speed,
                Eye.Rumble(World.Motion.Back));
            World.Costs?.Mark(Stage.Listener);
            View.Present(World, Eye.Position);
            World.Costs?.Mark(Stage.GroundCover);
            Hud.Update();
            World.Costs?.Mark(Stage.Hud);
        }

        internal Action VerifyFrame;
        void LateUpdate()
        {
            VerifyFrame?.Invoke();
        }

        void OnApplicationQuit() => quitting = true;
        void OnDestroy()
        {
            Sounds?.Field?.Reset();
            World?.Close(quitting);
            Hud?.Dispose();
            Input?.Dispose();
            View?.Dispose();
        }
    }
}
