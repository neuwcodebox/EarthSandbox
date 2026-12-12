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

        public EnvironmentView View { get; private set; }
        public WorldOptions Options { get; private set; } = WorldOptions.Default;
        int generation;
        Action<long> simulate;
        bool quitting;
        double previousFrame;

        void Start()
        {
            Eye = new Observer(GetComponent<Camera>());
            View = new EnvironmentView(Eye.Lens);
            Restart();
        }

        public void Restart()
        {
            Generate(Options);
        }

        public void Generate(WorldOptions options)
        {
            var next = new Experiment(++generation, options, View);
            Options = options;
            World?.Dispose();
            World = next;
            simulate = World.Step;
            Clock.Reset();
            Eye.SetView(World.Basin.Lake + new Vector3(22, 15, -50), World.Basin.Lake + new Vector3(-24, 9, 3));
            View.Present(World, Eye.Position);
            previousFrame = Time.realtimeSinceStartupAsDouble;
        }

        void Update()
        {
            double now = Time.realtimeSinceStartupAsDouble;
            double elapsed = now - previousFrame;
            previousFrame = now;
            Eye.ReadInput(Mathf.Min(0.05f, (float)elapsed));
            var k = Keyboard.current;
            if (k != null)
            {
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
                if (k.spaceKey.wasPressedThisFrame) Clock.Pause(!Clock.Paused);
                if (k.periodKey.wasPressedThisFrame) Clock.SingleStep(simulate);
            }
            Clock.Advance(elapsed, simulate);
            World.Surface.Upload(World.Tick);
            World.Forest.Draw(Eye.Lens);
            View.Present(World, Eye.Position);
        }

        void OnApplicationQuit() => quitting = true;
        void OnDestroy()
        {
            World?.Close(quitting);
            View?.Dispose();
        }
    }
}
