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
        }

        readonly PieceStore pieces;
        NativeList<Site> sites=new NativeList<Site>(8192,Allocator.Persistent);
        NativeList<int> selected=new NativeList<int>(1024,Allocator.Persistent);

        public Anchors(PieceStore parts) => pieces=parts;

        public void Dispose()
        {
            if (sites.IsCreated) sites.Dispose();
            if (selected.IsCreated) selected.Dispose();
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
                sites.Add(new Site { Position=p.Origin,Radius=span,
                    Air=waves.Air.Index(p.Origin),Ground=waves.Ground.Index(p.Origin) });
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

        [BurstCompile(CompileSynchronously=true)]
        struct Disturbed : IJob
        {
            [ReadOnly] public NativeArray<Site> Sites;
            [ReadOnly] public NativeArray<float> Air,Ground;
            public NativeList<int> Hits;
            public void Execute()
            {
                for (int i=0;i<Sites.Length;i++)
                {
                    Site s=Sites[i];
                    if (s.Air==Absent) continue;
                    if (s.Air==Moving || abs(Air[s.Air])>=Waves.MinPressure || abs(Ground[s.Ground])>=Waves.MinShock)
                        Hits.Add(i);
                }
            }
        }

        public NativeArray<int> Wave(Waves waves)
        {
            Prepare(waves);
            new Disturbed { Sites=sites.AsArray(),Air=waves.Air.Value,Ground=waves.Ground.Value,Hits=selected }.Run();
            return selected.AsArray();
        }
    }
}
