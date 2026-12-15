using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using static Unity.Mathematics.math;
using Object = UnityEngine.Object;

namespace EarthSandbox
{
    /// <summary>Tiled triangle surfaces. A collider is recooked only when its triangles change.</summary>
    public sealed class Landscape : IDisposable
    {
        // Only pieces exchange heat in a sphere. Skip the much denser bed
        // collider meshes during those searches, keeping them visible to rays.
        internal const int BedLayer=8;
        const int Tiles = Basin.Span/32, Detail = (Basin.GroundSide - 1) / Tiles;
        // Recooking wakes bodies touching the whole collider. Keep its footprint
        // small while retaining larger draw batches and the same triangle lattice.
        const int Contacts = Basin.Span/8, Extent = (Basin.GroundSide - 1) / Contacts;
        const int RimSteps = 128, RimSamples = Basin.Span;
        readonly Mesh[] meshes = new Mesh[Tiles * Tiles + 4];
        readonly MeshCollider[] colliders = new MeshCollider[Contacts * Contacts];
        readonly Mesh[] physical = new Mesh[Contacts * Contacts];
        readonly bool[] dirtyContact = new bool[Contacts * Contacts];
        readonly int[] faces = Triangles(Extent, Extent);
        internal GroundChanges Changes=GroundChanges.Allocate();
        readonly Basin basin;
        NativeArray<float> surface;
        readonly bool[] dirty = new bool[Tiles * Tiles];
        readonly int[][] levels = { Triangles(Detail,Detail), TileTriangles(Detail,2), TileTriangles(Detail,4) };
        readonly byte[] level = new byte[Tiles*Tiles];
        readonly Vector3[] centres = new Vector3[Tiles*Tiles];
        readonly float[] curvature = new float[Tiles*Tiles];
        const MeshColliderCookingOptions Cooking=MeshColliderCookingOptions.UseFastMidphase;
        readonly int[] updates=new int[Contacts*Contacts];
        int pending;
        JobHandle preparing;
        NativeArray<float3> points;
        NativeArray<EntityId> changed;
        NativeArray<LandVertex> scratch;
        NativeArray<float3> limits;
        const int TileBatch=24,VerticesPerTile=(Detail+1)*(Detail+1);
        NativeArray<int> drawing;

        [StructLayout(LayoutKind.Sequential)]
        struct LandVertex
        {
            public float3 Position, Normal;
            public float2 Detail;
        }
        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position),
            new VertexAttributeDescriptor(VertexAttribute.Normal),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2)
        };

        public Landscape(Experiment world, Material ground)
        {
            basin = world.Basin;
            surface = new NativeArray<float>(basin.Ground,Allocator.Persistent);
            changed = new NativeArray<EntityId>(colliders.Length,Allocator.Persistent);
            scratch = new NativeArray<LandVertex>(VerticesPerTile*TileBatch, Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            limits = new NativeArray<float3>(TileBatch,Allocator.Persistent);
            drawing = new NativeArray<int>(TileBatch,Allocator.Persistent);
            points = new NativeArray<float3>((Extent + 1) * (Extent + 1), Allocator.Persistent);
            for (int t = 0; t < dirty.Length; t++)
            {
                Mesh mesh = meshes[t] = new Mesh { name = "Land" };
                mesh.SetVertexBufferParams(VerticesPerTile, Layout);
                dirty[t]=true;
            }
            Rebuild(true);
            for (int t=0;t<dirty.Length;t++) Attach(world.Root.transform,meshes[t],ground);
            for (int t = 0; t < colliders.Length; t++)
            {
                Mesh mesh = physical[t] = new Mesh { name = "Bed" };
                RebuildContact(t, true);
                // Each grid point has a unique XZ and every face projects to exactly
                // 0.125 m². This mesh needs neither welding nor triangle cleaning.
                // Add the collider first to avoid cooking twice on creation.
                var tile = new GameObject(mesh.name) { layer=BedLayer };
                tile.transform.SetParent(world.Root.transform, false);
                var collider = colliders[t] = tile.AddComponent<MeshCollider>();
                collider.cookingOptions = Cooking;
                QueueBake(t,t);
            }
            pending=colliders.Length;
            PrepareMeshes();
            Commit();
            MakeHorizon(world.Root.transform, ground);
        }

        public static GameObject Attach(Transform parent, Mesh mesh, Material material, bool shadows = true)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            AddSurface(go, mesh, material, shadows);
            return go;
        }

        static void AddSurface(GameObject go, Mesh mesh, Material material, bool shadows)
        {
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = shadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            r.motionVectorGenerationMode = MotionVectorGenerationMode.ForceNoMotion;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        public static int[] Triangles(int nx, int nz)
        {
            int[] faces = new int[nx * nz * 6];
            for (int j = 0, f = 0; j < nz; ++j)
            for (int i = 0; i < nx; ++i)
            {
                int a = j * (nx + 1) + i;
                faces[f++] = a; faces[f++] = a + nx + 1; faces[f++] = a + 1;
                faces[f++] = a + 1; faces[f++] = a + nx + 1; faces[f++] = a + nx + 2;
            }
            return faces;
        }

        // Coarser interiors still meet every half-metre vertex on the boundary.
        // A fan on the outer row joins that edge to the regular inner grid, even
        // at a corner shared by tiles drawn at three different resolutions.
        public static int[] TileTriangles(int width,int step)
        {
            if (step<2 || (step&1)!=0 || width<step || width%step!=0)
                throw new ArgumentOutOfRangeException(nameof(step));
            int row=width+1;
            var indices=new List<int>();
            void Face(int a,int b,int c)
            {
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
            }
            void Side(int centre,int a,int delta,bool boundary)
            {
                int stride=boundary ? 1 : step;
                for (int j=0;j<step;j+=stride) Face(centre,a+j*delta,a+(j+stride)*delta);
            }
            for (int z=0;z<width;z+=step)
            for (int x=0;x<width;x+=step)
            {
                int a=x+z*row,b=a+step*row,c=b+step,d=a+step;
                if (x>0 && z>0 && x+step<width && z+step<width)
                {
                    Face(a,b,d);
                    Face(d,b,c);
                    continue;
                }
                int mid=(a+c)/2;
                Side(mid,a,row,x==0);
                Side(mid,b,1,z+step==width);
                Side(mid,c,-row,x+step==width);
                Side(mid,d,-1,z==0);
            }
            return indices.ToArray();
        }

        void MarkTiles()
        {
            for (int i=0;i<Changes.Active.Length;i++)
            {
                int patch=Changes.Active[i];
                ulong mask=Changes.Points[patch];
                int x0=patch%GroundChanges.Side*8,z0=patch/GroundChanges.Side*8;
                int x1=min(x0+7,Basin.GroundSide-1),z1=min(z0+7,Basin.GroundSide-1);
                // Only points on the seam require both collision meshes. Include
                // one extra vertex for normals when updating the display mesh.
                const ulong column=0x0101010101010101UL;
                if ((mask&column)==0) x0++;
                if ((mask&255UL)==0) z0++;
                for (int z=max(0,z0-2)/Detail;z<=min(Tiles-1,(z1+1)/Detail);z++)
                for (int x=max(0,x0-2)/Detail;x<=min(Tiles-1,(x1+1)/Detail);x++)
                    dirty[z*Tiles+x]=true;
                for (int z=max(0,z0-1)/Extent;z<=min(Contacts-1,z1/Extent);z++)
                for (int x=max(0,x0-1)/Extent;x<=min(Contacts-1,x1/Extent);x++)
                {
                    int tile=z*Contacts+x;
                    if (dirtyContact[tile]) continue;
                    dirtyContact[tile]=true;
                    updates[pending++]=tile;
                }
            }
        }

        // Each tile occurs once in this list. Access components and publish the
        // matching geometry on the main thread only after all workers have joined.
        struct Cook : IJobParallelFor
        {
            [ReadOnly] public NativeArray<EntityId> Meshes;
            public void Execute(int index) => Physics.BakeMesh(Meshes[index], false, Cooking);
        }

        void QueueBake(int index, int tile)
        {
            updates[index]=tile;
            changed[index]=physical[tile].GetEntityId();
        }

        // Cook geometry on workers while we update supports and displacements.
        // No component or terrain query uses a mesh being baked. The new shape
        // is assigned on the main thread before simulating this same step.
        // A tick without a rigid solve may be immediately followed by
        // another edit of the same tiles. Keep the union of the two sets.
        // Ground samples and root support still update on each tick.
        bool deferred;
        internal void Prepare(bool deferContact)
        {
            if (Changes.Active.Length>0)
                new GroundChanges.Publish { Ground=basin.Ground,Surface=surface,Changes=Changes }.Run();
            MarkTiles();
            deferred=deferContact && pending>0;
            if (!deferred && pending>0) BakeContacts();
        }

        void BakeContacts()
        {
            deferred=false;
            for (int index=0;index<pending;index++)
            {
                int tile=updates[index];
                RebuildContact(tile, false);
                changed[index]=physical[tile].GetEntityId();
                dirtyContact[tile]=false;
            }
            PrepareMeshes();
            // Small local cuts finish before releasing their resting load.
            // There is little work to overlap in a quiet scene.
            if (pending<=12) Commit();
        }

        void PrepareMeshes()
        {
            if (pending<2) return;
            preparing=new Cook { Meshes=changed }.Schedule(pending,1);
            if (pending>12) JobHandle.ScheduleBatchedJobs();
        }

        internal void Commit()
        {
            if (pending==0) return;
            if (pending>1) preparing.Complete();
            for (int i=0;i<pending;i++)
            {
                int tile=updates[i];
                colliders[tile].sharedMesh=physical[tile];
            }
            pending=0;
        }

        // A frame can advance several physics steps. Only the last shape is drawn.
        public void Upload(Vector3 eye,float focalPixels)
        {
            // A paused frame or a pick must see the displayed bed even
            // when this frame ended between two rigid solves.
            if (deferred)
            {
                BakeContacts();
                Commit();
            }
            Rebuild(false);
            for (int i = 0; i < dirty.Length; ++i)
            {
                // Approximate midpoint error from the largest second difference.
                // Zoom, a nearby cut or a cliff restores the dense surface. Give
                // transitions a band so camera shake cannot toggle a whole tile.
                float range=(centres[i]-eye).sqrMagnitude;
                float fine=max(.13f,curvature[i]*.5f)*focalPixels*(level[i]==0 ? 1.08f : 1);
                float medium=max(.32f,curvature[i]*2)*focalPixels*(level[i]<2 ? 1.08f : 1);
                byte next=range<fine*fine ? (byte)0 : range<medium*medium ? (byte)1 : (byte)2;
                if (level[i]==next) continue;
                level[i]=next;
                meshes[i].SetIndices(levels[next],MeshTopology.Triangles,0,false);
            }
        }

        void RebuildContact(int t, bool first)
        {
            new BuildContact
            {
                X = t % Contacts * Extent, Z = t / Contacts * Extent,
                Heights = surface, Points = points
            }.Run();

            var mesh = physical[t];
            mesh.SetVertices(points);
            if (first) mesh.triangles = faces;
        }

        [BurstCompile(CompileSynchronously = true)]
        struct BuildContact : IJob
        {
            public int X, Z;
            [ReadOnly] public NativeArray<float> Heights;
            [WriteOnly] public NativeArray<float3> Points;
            public void Execute()
            {
                for (int z = Z, k = 0; z <= Z + Extent; ++z)
                for (int x = X; x <= X + Extent; ++x, ++k)
                    Points[k] = new float3(x * Basin.Interval - Basin.Radius,
                        Heights[x + z * Basin.GroundSide], z * Basin.Interval - Basin.Radius);
            }
        }

        internal int TriangleCount
        {
            get
            {
                int count=0;
                for (int i=0;i<level.Length;i++) count+=levels[level[i]].Length/3;
                return count;
            }
        }

        // Each worker owns one slice of a bounded staging buffer. Reuse the
        // same buffer even when the whole valley changes in one update.
        void Rebuild(bool first)
        {
            var job=new UpdateTile { Drawing=drawing,Heights=surface,Initial=basin.Original,Vertices=scratch,Limits=limits };
            int next=0;
            while (next<dirty.Length)
            {
                int count=0;
                for (;next<dirty.Length && count<TileBatch;next++)
                {
                    if (!dirty[next]) continue;
                    dirty[next]=false;
                    drawing[count++]=next;
                }
                if (count==0) break;
                if (count<4) job.Run(count);
                else job.Schedule(count,1).Complete();
                for (int slot=0;slot<count;slot++)
                {
                    int t=drawing[slot];
                    var mesh=meshes[t];
                    mesh.SetVertexBufferData(scratch,slot*VerticesPerTile,0,VerticesPerTile,0,MeshUpdateFlags.DontRecalculateBounds);
                    if (first) mesh.SetIndices(levels[0],MeshTopology.Triangles,0,false);
                    var extent=limits[slot];
                    curvature[t]=extent.z;
                    const float width=Detail*Basin.Interval;
                    centres[t]=new Vector3((t%Tiles+.5f)*width-Basin.Radius,(extent.x+extent.y)*.5f,
                        (t/Tiles+.5f)*width-Basin.Radius);
                    mesh.bounds=new Bounds(centres[t],new Vector3(width+.2f,extent.y-extent.x+.2f,width+.2f));
                }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct UpdateTile : IJobParallelFor
        {
            [ReadOnly] public NativeArray<int> Drawing;
            [ReadOnly] public NativeArray<float> Heights, Initial;
            [WriteOnly,NativeDisableParallelForRestriction] public NativeArray<LandVertex> Vertices;
            [WriteOnly] public NativeArray<float3> Limits;
            public void Execute(int slot)
            {
                const int n = Basin.GroundSide;
                int tile=Drawing[slot],X=tile%Tiles*Detail,Z=tile/Tiles*Detail;
                float low=float.MaxValue,high=float.MinValue,rough=0;
                for (int z = Z, k = slot*VerticesPerTile; z <= Z + Detail; ++z)
                for (int x = X; x <= X + Detail; ++x, ++k)
                {
                    int i = x + z * n;
                    float h = Heights[i];
                    float l = Heights[x > 0 ? i - 1 : i], r = Heights[x < n - 1 ? i + 1 : i];
                    float b = Heights[z > 0 ? i - n : i], f = Heights[z < n - 1 ? i + n : i];
                    float bowl = l + r + b + f - 4 * h;
                    low=min(low,h);
                    high=max(high,h);
                    rough=max(rough,max(abs(l+r-2*h),abs(b+f-2*h)));
                    Vertices[k] = new LandVertex
                    {
                        Position = new float3(x * Basin.Interval - Basin.Radius, h, z * Basin.Interval - Basin.Radius),
                        Normal = normalize(new float3(l - r, Basin.Interval * 2, b - f)),
                        Detail = new float2(Initial[i], clamp(1 - .45f * bowl, .38f, 1))
                    };
                }
                Limits[slot]=new float3(low,high,rough);
            }
        }

        void MakeHorizon(Transform root, Material mat)
        {
            int[] faces = Triangles(RimSamples, RimSteps);
            using var data = new NativeArray<LandVertex>((RimSamples + 1) * (RimSteps + 1), Allocator.TempJob);
            for (int side = 0; side < 4; ++side)
            {
                new Horizon { Model = basin.Shape, Side = side, Vertices = data }.Schedule(data.Length, 256).Complete();
                // Each side now exceeds 65535 vertices. Truncated indices
                // stretched thin bands between the distant ranges.
                var mesh = new Mesh { name = "Watershed rim", indexFormat=IndexFormat.UInt32 };
                mesh.SetVertexBufferParams(data.Length, Layout);
                mesh.SetVertexBufferData(data, 0, 0, data.Length);
                mesh.triangles = faces;
                mesh.RecalculateBounds();
                Attach(root, mesh, mat, false);
                meshes[dirty.Length + side] = mesh;
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Horizon : IJobParallelFor
        {
            public Geography Model;
            public int Side;
            [WriteOnly] public NativeArray<LandVertex> Vertices;
            public void Execute(int i)
            {
                int x = i % (RimSamples + 1), z = i / (RimSamples + 1);
                float f = max(0, z - 1f) / (RimSteps - 1);
                float radius = Basin.Radius + f * (122 + f * f * 5100);
                float u = (x * (2f / RimSamples) - 1) * radius;
                float2 p = Side == 0 ? new float2(u, radius) : Side == 1 ? new float2(radius, -u)
                    : Side == 2 ? new float2(-u, -radius) : new float2(-radius, u);
                float h = Model.Elevation(p);
                float delta = .5f + f * f * 8;
                float3 normal = normalize(new float3(h - Model.Elevation(p + new float2(delta, 0)), delta,
                    h - Model.Elevation(p + new float2(0, delta))));
                Vertices[i] = new LandVertex
                {
                    Position = new float3(p.x, h - (z == 0 ? 8 : 0), p.y),
                    Normal = normal, Detail = new float2(h, 1)
                };
            }
        }

        public void Dispose()
        {
            preparing.Complete();
            Changes.Dispose();
            if (surface.IsCreated) surface.Dispose();
            if (changed.IsCreated) changed.Dispose();
            if (points.IsCreated) points.Dispose();
            foreach (Mesh mesh in physical) if (mesh) Object.Destroy(mesh);
            if (scratch.IsCreated) scratch.Dispose();
            if (limits.IsCreated) limits.Dispose();
            if (drawing.IsCreated) drawing.Dispose();
            foreach (Mesh mesh in meshes) if (mesh) Object.Destroy(mesh);
        }
    }
}
