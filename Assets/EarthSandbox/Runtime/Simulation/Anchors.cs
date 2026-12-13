using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    // Anchored pieces can share a compact index for both the wave lattice
    // and the ground supports. Slot order is the original order of creation.
    internal sealed class Anchors : IDisposable
    {
        struct Site
        {
            public Vector3 Position;
            public float Radius;
            public int Air,Ground;
            public bool Rooted;
        }

        readonly PieceStore pieces;
        NativeList<Site> sites=new NativeList<Site>(8192,Allocator.Persistent);
        NativeList<int> selected=new NativeList<int>(1024,Allocator.Persistent);
        NativeList<Signal> affected=new NativeList<Signal>(1024,Allocator.Persistent);

        public Anchors(PieceStore parts) => pieces=parts;

        public void Dispose()
        {
            if (sites.IsCreated) sites.Dispose();
            if (selected.IsCreated) selected.Dispose();
            if (affected.IsCreated) affected.Dispose();
        }

        const int Moving=-1,Absent=-2;

        public void Detach(Piece p)
        {
            if (p.Id<sites.Length) sites[p.Id]=new Site { Air=p.Removed ? Absent : Moving };
        }

        void Prepare(Waves waves)
        {
            selected.Clear();
            while (sites.Length<pieces.Count)
            {
                var p=pieces[sites.Length];
                // A thinned tree may be shown again at its original footing.
                if (p.Support==Fixing.Free)
                {
                    sites.Add(new Site { Air=p.Removed ? Absent : Moving });
                    continue;
                }
                float span=max(p.Size.x,p.Size.z)*.77f+1.2f;
                if (p.Kind==PieceKind.Tree) span+=1.6f;
                sites.Add(new Site { Position=p.Origin,Radius=span,Rooted=p.Support==Fixing.Rooted,
                    Air=waves.Air.Readout.Index(p.Origin),Ground=waves.Ground.Readout.Index(p.Origin) });
            }
        }

        [BurstCompile(CompileSynchronously=true)]
        struct AboveBed : IJob
        {
            [ReadOnly] public NativeArray<Site> Sites;
            [ReadOnly] public GroundChanges Changes;
            public NativeList<int> Hits;
            public void Execute()
            {
                for (int i=0;i<Sites.Length;i++)
                {
                    Site s=Sites[i];
                    if (s.Air>=0 && Changes.Near(s.Position,s.Radius)) Hits.Add(i);
                }
            }
        }

        public NativeArray<int> Bed(Waves waves,GroundChanges changes)
        {
            Prepare(waves);
            new AboveBed { Sites=sites.AsArray(),Changes=changes,Hits=selected }.Run();
            return selected.AsArray();
        }

        internal struct Signal
        {
            public int Id;
            public float Pressure,Wave,Shear,Height;
            public Vector2 Gradient,Push;
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Disturbed : IJob
        {
            [ReadOnly] public NativeArray<Site> Sites;
            [ReadOnly] public WaveField.Samples Air,Ground,Shear;
            [ReadOnly] public NativeArray<float> Bed;
            public NativeList<Signal> Hits;
            public void Execute()
            {
                for (int i=0;i<Sites.Length;i++)
                {
                    Site s=Sites[i];
                    if (s.Air==Absent) continue;
                    var p=s.Position;
                    if (!Basin.Contains(p.x,p.z)) continue;
                    int a=s.Air==Moving ? Air.Index(p) : s.Air;
                    int g=s.Air==Moving ? Ground.Index(p) : s.Ground;
                    float pressure=Air.Value[a],wave=Ground.Value[g],shear=Shear.Value[g];
                    // Rooted stems bend with their substrate in the shader.
                    // Bed support is checked independently by AboveBed.
                    if (s.Rooted && abs(pressure)<Waves.RootPressure) continue;
                    var transverse=Shear.Gradient(g);
                    if (abs(pressure)<Waves.MinPressure && abs(wave)+abs(shear)<Waves.MinShock && transverse.sqrMagnitude<.002f) continue;
                    Hits.Add(new Signal { Id=i,Pressure=pressure,Wave=wave,Shear=shear,
                        Height=s.Air==Moving ? p.y-Basin.TerrainAt(Bed,p.x,p.z) : 0,
                        Gradient=Ground.Gradient(g)+new Vector2(transverse.y,-transverse.x),Push=Air.Gradient(a) });
                }
            }
        }

        public NativeArray<Signal> Wave(Experiment world)
        {
            var waves=world.Waves;
            Prepare(waves);
            var moving=world.Dynamics.Bodies;
            for (int i=0;i<moving.Count;i++)
            {
                var p=moving[i];
                if (!p.Removed) sites[p.Id]=new Site { Air=Moving,Position=p.Position };
            }
            affected.Clear();
            new Disturbed { Sites=sites.AsArray(),Air=waves.Air.Readout,Ground=waves.Ground.Readout,Shear=waves.Shear.Readout,
                Bed=world.Basin.Ground,Hits=affected }.Run();
            return affected.AsArray();
        }
    }
}
