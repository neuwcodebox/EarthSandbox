using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace EarthSandbox
{
    /// <summary>A generation owns its local PhysX world. The default scene is never advanced by us.</summary>
    public sealed class Experiment : IDisposable
    {
        public readonly int Generation;
        public readonly double ConstructionMs;
        public readonly GameObject Root;
        public readonly PhysicsScene Physics;
        public readonly Basin Basin;
        public readonly PieceStore Pieces;
        public readonly ShapeLibrary Shapes;
        public readonly Forest Forest;
        public readonly Settlement Settlement;
        public readonly Weather Weather;
        public readonly Thermal Thermal;
        public readonly Actions Actions;
        public readonly Waves Waves;
        public readonly Entry Entry;
        internal readonly Bursts Bursts=new Bursts();
        public readonly Instruments Gauges=new Instruments();
        public readonly Dynamics Dynamics;
        public readonly Fracture Fracture;
        public readonly Earthworks Terrain;
        public readonly Signals Events;
        public readonly Landscape Land;
        public readonly WaterSurface Surface;
        public readonly Aeration Aeration;
        public readonly Sediment Sediment;
        readonly Scene scene;
        bool disposed;
        internal FrameCosts Costs;
        public long Tick { get; internal set; }
        public float Seconds => Tick * SimulationClock.StepSeconds;
        internal readonly DisplayMotion Motion=new();
        internal float ScreenTime => Seconds-Motion.Back*SimulationClock.StepSeconds;

        public Experiment(int generation, WorldOptions options, EnvironmentView view)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Generation = generation;
            scene = SceneManager.CreateScene($"Basin {generation}", new CreateSceneParameters(LocalPhysicsMode.Physics3D));
            Physics = scene.GetPhysicsScene();
            Root = new GameObject("Watershed");
            SceneManager.MoveGameObjectToScene(Root, scene);
            try
            {
                Basin = new Basin(options);
                Weather = new Weather(Basin);
                Shapes = view.Shapes;
                Pieces = new PieceStore(this, Shapes);
                ShoreBuilder.Build(Basin, Pieces);
                Settlement = new Settlement(this);
                Forest = new Forest(this, view);
                Events = new Signals(Basin,Weather);
                Land = new Landscape(this, view.Land);
                Aeration = new Aeration(Basin);
                Terrain = new Earthworks(Basin,Land);
                Sediment = new Sediment(Basin,Terrain);
                Surface = new WaterSurface(this, view);
                Fracture = new Fracture(this);
                Weather.Roofs.Refresh(Pieces);
                Dynamics = new Dynamics(this);
                Thermal = new Thermal(this);
                Actions = new Actions(this);
                Waves = new Waves(this);
                Entry = new Entry(this);
                UnityEngine.Physics.SyncTransforms();
                ConstructionMs = watch.Elapsed.TotalMilliseconds;
            }
            catch { Dispose(); throw; }
        }

        public readonly SeaEvents Sea=new SeaEvents();
        public readonly Landslide Slides=new Landslide();
        Swell Offshore(float time) => Sea.Apply(Swell.Offshore(Weather.State.Background,Basin.Shape.Phase,time,SeaAngle),time);
        internal Swell VisibleSea => Offshore(ScreenTime);
        public Swell Incoming => Offshore(Seconds);
        float SeaAngle => Basin.Shape.ThroughRiver ? 0 : Basin.Shape.Phase.y;
        Swell? pendingFlow;

        public void Step(long tick)
        {
            const float dt = SimulationClock.StepSeconds;
            Tick = Events.Tick = tick;
            int start=Events.Count;
            Actions.Step(dt);
            Costs?.Mark(Stage.Input);
            Weather.Step(tick,dt);
            Costs?.Mark(Stage.Weather);
            Bursts.Step(this);
            Entry.Step();
            Costs?.Mark(Stage.Entry);
            Thermal.Step(tick);
            Costs?.Mark(Stage.Heat);
            Slides.Step(this);
            Sediment.Step(tick);
            Costs?.Mark(Stage.Erosion);
            // Publish root pits with all other changes before the medium is
            // sampled. A tree detached by this wave leaves its pit next tick.
            Dynamics.Trees.Step();
            Costs?.Mark(Stage.Roots);
            Waves.Step(dt);
            Costs?.Mark(Stage.Waves);
            float contactStep=Dynamics.Before(dt);
            Costs?.Mark(Stage.Colliders);
            // In a debris shower the previous displaced bed is already known.
            // Advance surface flow and solid motion from that same state. The
            // contact callback records hits only. Publish the new displacement
            // after both solves, before entry, aeration and gauge readings.
            bool together=contactStep>0 && Dynamics.Load>=Dynamics.BatchAt;
            // With many active bodies the displacement already remains fixed
            // between contact solves. Advance the same interval in the water
            // solver. It still substeps for depth, and long waves keep 60 Hz.
            var incoming=Incoming;
            float flowStep=dt;
            if (pendingFlow.HasValue)
            {
                // A wave launched this tick must not act on the previous one.
                if (incoming.LongHead>0) Basin.Flow(dt,pendingFlow.Value);
                else
                {
                    flowStep=2*dt;
                    incoming=Offshore(Seconds-.5f*dt);
                }
                pendingFlow=null;
            }
            if (Dynamics.WaitingForContact && incoming.LongHead==0) pendingFlow=incoming;
            if (together)
            {
                var flow=Basin.ScheduleFlow(flowStep,incoming);
                Unity.Jobs.JobHandle.ScheduleBatchedJobs();
                try { Physics.Simulate(contactStep); }
                finally { Basin.Water.Finish(flow); }
            }
            else if (contactStep>0) Physics.Simulate(contactStep);
            Costs?.Mark(Stage.PhysX);
            if (contactStep>0) Dynamics.After(contactStep);
            Weather.Roofs.Refresh(Pieces);
            Costs?.Mark(Stage.Contacts);
            if (!together && !pendingFlow.HasValue) Basin.Flow(flowStep,incoming);
            Aeration.Step(tick,Events,start);
            Gauges.Capture(this);
            Costs?.Mark(Stage.Flow);
        }

        public void Dispose() => Close(false);

        public void Close(bool quitting)
        {
            if (disposed) return;
            disposed = true;
            if (Root) Root.SetActive(false);
            Entry?.Dispose();
            Waves?.Dispose();
            Thermal?.Dispose();
            Dynamics?.Dispose();
            Pieces?.Dispose();
            Settlement?.Dispose();
            Surface?.Dispose();
            Aeration?.Dispose();
            Sediment?.Dispose();
            Land?.Dispose();
            Weather?.Dispose();
            Basin?.Dispose();
            if (!quitting && scene.isLoaded && Application.isPlaying) SceneManager.UnloadSceneAsync(scene);
        }
    }
}
