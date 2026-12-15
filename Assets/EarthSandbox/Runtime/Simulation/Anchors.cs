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
            public int Air,Ground;
            public bool Rooted;
        }

        // A rooted or fastened piece keeps its XZ reference until it detaches.
        // Index each footprint by the exact half-metre points it listens to.
        struct Footprint
        {
            public ulong Mask;
            public int Id,Next;
        }

        readonly PieceStore pieces;
        NativeList<Site> sites=new NativeList<Site>(8192,Allocator.Persistent);
        NativeList<int> selected=new NativeList<int>(1024,Allocator.Persistent);
        NativeList<Signal> affected=new NativeList<Signal>(1024,Allocator.Persistent);
        NativeArray<int> heads=new(GroundChanges.Side*GroundChanges.Side,Allocator.Persistent);
        NativeList<Footprint> footprints=new(65536,Allocator.Persistent);
        NativeList<ulong> touched=new(128,Allocator.Persistent);

        public Anchors(PieceStore parts) => pieces=parts;

        public void Dispose()
        {
            if (sites.IsCreated) sites.Dispose();
            if (selected.IsCreated) selected.Dispose();
            if (affected.IsCreated) affected.Dispose();
            if (heads.IsCreated) heads.Dispose();
            if (footprints.IsCreated) footprints.Dispose();
            if (touched.IsCreated) touched.Dispose();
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
                sites.Add(new Site { Position=p.Origin,Rooted=p.Support==Fixing.Rooted,
                    Air=waves.Air.Readout.Index(p.Origin),Ground=waves.Ground.Readout.Index(p.Origin) });
                var b=GroundChanges.Bounds(p.Origin,span);
                if (b.z<b.x || b.w<b.y) continue;
                for (int z=b.y>>3;z<=b.w>>3;z++)
                for (int x=b.x>>3;x<=b.z>>3;x++)
                {
                    int patch=x+z*GroundChanges.Side;
                    footprints.Add(new Footprint { Id=p.Id,Next=heads[patch],Mask=GroundChanges.Mask(b,x,z) });
                    heads[patch]=footprints.Length;
                }
            }
            touched.Resize((sites.Length+63)/64,NativeArrayOptions.ClearMemory);
        }

        [BurstCompile(CompileSynchronously=true)]
        struct AboveBed : IJob
        {
            [ReadOnly] public NativeArray<Site> Sites;
            [ReadOnly] public GroundChanges Changes;
            [ReadOnly] public NativeArray<int> Heads;
            [ReadOnly] public NativeArray<Footprint> Footprints;
            public NativeArray<ulong> Touched;
            public NativeList<int> Hits;
            public void Execute()
            {
                for (int i=0;i<Changes.Active.Length;i++)
                {
                    int patch=Changes.Active[i];
                    ulong mask=Changes.Points[patch];
                    for (int head=Heads[patch];head!=0;)
                    {
                        var f=Footprints[head-1];
                        if ((f.Mask&mask)!=0) Touched[f.Id>>6]|=1UL<<(f.Id&63);
                        head=f.Next;
                    }
                }
                // Several changed patches may touch one support. Publish each
                // site once, still in creation order, ignoring detached sites.
                for (int i=0;i<Touched.Length;i++)
                {
                    ulong word=Touched[i];
                    while (word!=0)
                    {
                        int id=64*i+tzcnt(word);
                        if (Sites[id].Air>=0) Hits.Add(id);
                        word&=word-1;
                    }
                    Touched[i]=0;
                }
            }
        }

        public NativeArray<int> Bed(Waves waves,GroundChanges changes)
        {
            Prepare(waves);
            new AboveBed { Sites=sites.AsArray(),Changes=changes,Heads=heads,Footprints=footprints.AsArray(),
                Touched=touched.AsArray(),Hits=selected }.Run();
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

        public void PrepareMotion(Experiment world)
        {
            Prepare(world.Waves);
            var moving=world.Dynamics.Bodies;
            for (int i=0;i<moving.Count;i++)
            {
                var p=moving[i];
                if (!p.Removed) sites[p.Id]=new Site { Air=Moving,Position=p.Position };
            }
        }

        public NativeArray<Signal> Wave(Experiment world)
        {
            var waves=world.Waves;
            affected.Clear();
            new Disturbed { Sites=sites.AsArray(),Air=waves.Air.Readout,Ground=waves.Ground.Readout,Shear=waves.Shear.Readout,
                Bed=world.Basin.Ground,Hits=affected }.Run();
            return affected.AsArray();
        }
    }
}
