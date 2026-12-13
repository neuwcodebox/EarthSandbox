using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace EarthSandbox
{
    [DisallowMultipleComponent, RequireComponent(typeof(Camera))]
    public sealed partial class SandboxGame : MonoBehaviour
    {
        public SimulationClock Clock { get; private set; } = new SimulationClock();
        public Experiment World { get; private set; }
        public Observer Eye { get; private set; }
        public Manipulator Input { get; private set; }
        public Soundscape Sounds { get; private set; }
        public FrameExport Export { get; private set; }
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
            }
            Eye = new Observer(GetComponent<Camera>());
            View = new EnvironmentView(Eye.Lens);
            Input = new Manipulator(this);
            Sounds = Soundscape.Create(transform);
            Export = new FrameExport(this);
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
            Export?.Cancel();
            if (Reviewing) ReturnToLive();
            var next = new Experiment(++generation, options, View);
            // Dismiss the old world's UI before accepting input for the new one.
            // A reset can run after Update, even while the HUD is hidden.
            Hud?.Close();
            Options = options;
            Hud?.ShowMeters(false);
            Input.Reset();
            Sounds.Field.Reset();
            History?.Dispose();
            World?.Dispose();
            World = next;
            simulate = Progress;
            Clock.Reset();
            Eye.Visit(World,Lookout.Overview);
            StartHistory(options);
            View.Present(World, Eye.Position);
            previousFrame = Time.realtimeSinceStartupAsDouble;
        }

        public void Plant(float density)
        {
            if (Reviewing) return;
            Input.Cancel();
            World.Forest.SetCover(density);
            var options=Options;
            options.TreeCover=World.Forest.Cover;
            Options=options;
            Physics.SyncTransforms();
            previousFrame=Time.realtimeSinceStartupAsDouble;
        }

        public void AdvanceOne()
        {
            if (Reviewing && World.Tick>=History.Last) return;
            Clock.SingleStep(simulate);
            if (Reviewing && PlaybackError!=null) ReturnToLive();
        }

        void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if (World.Costs!=null) World.Costs.UpdateStart=now;
            double elapsed = now - previousFrame;
            previousFrame = now;
            var k = Keyboard.current;
            bool exporting=Export.Active;
            if (exporting)
            {
                if (k!=null && k.escapeKey.wasPressedThisFrame) Export.Cancel();
                else Export.Prepare();
            }
            bool modal = exporting || Hud.Keys(k);
            if (!modal && Hud.LockedToRecord && k!=null &&
                (k.wKey.isPressed || k.sKey.isPressed || k.aKey.isPressed || k.dKey.isPressed ||
                k.qKey.isPressed || k.eKey.isPressed || k.fKey.wasPressedThisFrame || k.gKey.wasPressedThisFrame ||
                k.f11Key.wasPressedThisFrame || Mouse.current?.rightButton.isPressed==true)) Hud.ReleaseLens();
            if (!modal && !Hud.LockedToRecord) Eye.ReadInput(Mathf.Min(0.05f, (float)elapsed));
            if (k != null && !modal)
            {
                for (int i=0; i<= (int)Lookout.Village; ++i)
                    if (k[(Key)((int)Key.F2+i)].wasPressedThisFrame) { Hud.ReleaseLens(); Eye.Visit(World,(Lookout)i); }
                if (k.f11Key.wasPressedThisFrame) Eye.ToggleEntry();
                if (k.gKey.wasPressedThisFrame) Eye.SetMode(Eye.Mode == CameraMode.Walk ? CameraMode.Free : CameraMode.Walk);
                if (k.fKey.wasPressedThisFrame) Eye.SetMode(Eye.Mode == CameraMode.Fixed ? CameraMode.Free : CameraMode.Fixed);
                if (k.leftBracketKey.wasPressedThisFrame) Clock.Speed = Mathf.Max(1f/32,Clock.Speed*.5f);
                if (k.rightBracketKey.wasPressedThisFrame) Clock.Speed = Mathf.Min(4,Clock.Speed*2);
                if (k.backslashKey.wasPressedThisFrame) Clock.Speed = 1;
                if (!Reviewing && k.rKey.wasPressedThisFrame) { Restart(); return; }
                if (!Reviewing && k.nKey.wasPressedThisFrame)
                {
                    var next = Options;
                    next.Seed = unchecked(next.Seed + 1);
                    Generate(next);
                    return;
                }
                if (!Reviewing && k.vKey.wasPressedThisFrame)
                {
                    if (World.Weather.State.TargetRain > 0) World.Weather.Set(new Vector2(2.7f,1.5f),.29f,0);
                    else World.Weather.Set(new Vector2(-12,5),.94f,.91f);
                }
                if (k.spaceKey.wasPressedThisFrame) TogglePause();
                if (k.periodKey.wasPressedThisFrame) AdvanceOne();
            }
            if (!modal) Input.Read(!Application.isFocused || Hud.PointerBlocked);
            else if (Input.Dragging) Input.Cancel();
            World.Costs?.Begin();
            Clock.Advance(elapsed, simulate);
            if (Reviewing && PlaybackError!=null) ReturnToLive();
            World.Motion.Show(World,Clock.DisplayBack);
            if (Hud.LockedToRecord) Eye.Restore(World.Motion.View(History.RecordedEye));
            Eye.Constrain(World,true);
            World.Surface.Upload(World.Tick,World.Motion.Back);
            World.Costs?.Mark(Stage.Surface);
            Sounds.Field.Listen(World,Eye.Position,Eye.Lens.transform.right,Clock.Paused ? 0 : Clock.Speed);
            World.Costs?.Mark(Stage.Listener);
            World.Forest.Draw(Eye.Lens);
            World.Costs?.Mark(Stage.Trees);
            View.Present(World, Eye.Position);
            World.Costs?.Mark(Stage.GroundCover);
            Hud.Update();
            World.Costs?.Mark(Stage.Hud);
        }

        internal Action VerifyFrame;
        void LateUpdate()
        {
            if (Export.Active) Export.WriteFrame();
            VerifyFrame?.Invoke();
        }

        void OnApplicationQuit() => quitting = true;
        void OnDestroy()
        {
            Sounds?.Field?.Reset();
            Export?.Dispose();
            EndHistory();
            World?.Close(quitting);
            Hud?.Dispose();
            Input?.Dispose();
            View?.Dispose();
        }
    }
}
