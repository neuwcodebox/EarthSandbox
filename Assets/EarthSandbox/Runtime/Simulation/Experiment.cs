using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EarthSandbox
{
    /// <summary>A generation owns its local PhysX world. The default scene is never advanced by us.</summary>
    public sealed class Experiment : IDisposable
    {
        public readonly int Generation;
        public readonly GameObject Root;
        public readonly PhysicsScene Physics;
        readonly Scene scene;
        bool disposed;
        public long Tick { get; private set; }
        public float Seconds => Tick * SimulationClock.StepSeconds;

        public Experiment(int generation)
        {
            Generation = generation;
            scene = SceneManager.CreateScene($"Basin {generation}", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            Physics = scene.GetPhysicsScene();
            Root = new GameObject("Watershed");
            SceneManager.MoveGameObjectToScene(Root, scene);
        }

        public void Step(long tick)
        {
            Physics.Simulate(SimulationClock.StepSeconds);
            Tick = tick;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (Root) Root.SetActive(false);
            if (scene.isLoaded && Application.isPlaying) SceneManager.UnloadSceneAsync(scene);
        }
    }
}
