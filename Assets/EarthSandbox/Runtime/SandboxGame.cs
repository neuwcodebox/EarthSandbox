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

        int generation;
        Action<long> simulate;
        bool quitting;
        double previousFrame;

        void Start()
        {
            Eye = new Observer(GetComponent<Camera>());
            Restart();
        }

        public void Restart()
        {
            var next = new Experiment(++generation);
            World?.Dispose();
            World = next;
            simulate = World.Step;
            Clock.Reset();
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
                if (k.spaceKey.wasPressedThisFrame) Clock.Pause(!Clock.Paused);
                if (k.periodKey.wasPressedThisFrame) Clock.SingleStep(simulate);
            }
            Clock.Advance(elapsed, simulate);
        }

        void OnApplicationQuit() => quitting = true;
        void OnDestroy()
        {
            if (!quitting) World?.Dispose();
        }
    }
}
