using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    public sealed class WaterSurface : IDisposable
    {
        readonly Texture2D field, foam;
        readonly Aeration aeration;
        readonly Sediment sediment;
        readonly NativeArray<byte> bank;
        readonly WaterGrid water;
        const int TileSpan=96,Tiles=Basin.Span/TileSpan;
        readonly MeshRenderer[] patches=new MeshRenderer[Tiles*Tiles];
        NativeArray<byte> wet=new(Tiles*Tiles,Allocator.Persistent);
        long version = -1;
        NativeArray<Column> before,blended;
        NativeArray<float> earlierBed,earlierFoam,blendedFoam;
        internal NativeArray<Column> DrawCells => lastBack>0 ? blended : water.Cells;
        internal NativeArray<float> DrawFoam => lastBack>0 ? blendedFoam : aeration.Foam;
        internal SurfaceSample Sample(Basin b,Vector3 point) =>
            Basin.ReadColumn(b.Ground,water.Bed,DrawCells,point);
        float lastBack;

        public WaterSurface(Experiment world, EnvironmentView view)
        {
            contacts = world.Events;
            water = world.Basin.Water;
            aeration = world.Aeration;
            sediment = world.Sediment;
            bank = world.Basin.BankWetness;
            foam = new Texture2D(Basin.Side,Basin.Side,TextureFormat.RGBA32,false,true)
            {
                name = "Surface foam and mineral load", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            field = new Texture2D(Basin.Side, Basin.Side, TextureFormat.RGBAFloat, false, true)
            {
                name = "Hydraulic surface", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            Shader.SetGlobalFloat("_ESFineRadius",FineRadius);
            for (int i=0;i<patches.Length;i++)
            {
                var tile=Landscape.Attach(world.Root.transform,view.Liquid,view.Lake,false);
                tile.transform.localPosition=new Vector3(i%Tiles*TileSpan-Basin.Radius,0,i/Tiles*TileSpan-Basin.Radius);
                patches[i]=tile.GetComponent<MeshRenderer>();
            }
            Landscape.Attach(world.Root.transform,view.NearWater,view.Lake,false);
            Landscape.Attach(world.Root.transform,view.Ocean,view.Lake,false);
            Upload(world.Tick);
        }

        // The metre grid shares one tile mesh. The vertex shader positions
        // the separate half-metre patch on whole cell centres.
        const int FineRadius=56;

        internal static Mesh Inland()
        {
            const int width=TileSpan+1;
            var points=new Vector3[width*width];
            for (int i=0;i<points.Length;i++)
                points[i]=new Vector3(i%width,0,i/width);
            return Grid("Liquid",points,Landscape.Triangles(TileSpan,TileSpan));
        }

        internal static Mesh Near()
        {
            const int side=4*FineRadius+1;
            var points=new Vector3[side*side];
            for (int z=0;z<side;z++)
            for (int x=0;x<side;x++)
            {
                // Collapse odd border vertices onto coarse endpoints to stitch
                // exactly even when a wave passes under the transition.
                int u=(z==0 || z==side-1) ? x&~1 : x;
                int v=(x==0 || x==side-1) ? z&~1 : z;
                points[x+z*side]=new Vector3(.5f*u-FineRadius,1,.5f*v-FineRadius);
            }
            var patch=Grid("Near water",points,Landscape.Triangles(side-1,side-1));
            patch.bounds=new Bounds(Vector3.zero,new Vector3(Basin.Span,500,Basin.Span));
            return patch;
        }

        internal static Mesh Offshore()
        {
            OffshoreGrid(out var points,out var indices);
            return Grid("Offshore swell",points,indices);
        }

        // Resolve the entire 24 m shoreline blend at one metre. Farther
        // offshore the shortest swell is about 36 m and fades out by 624 m.
        // Keep all radial samples for the long incoming wave train.
        internal static void OffshoreGrid(out Vector3[] points,out int[] indices)
        {
            const int steps=144;
            static float Radius(int z)
            {
                float t=z/(float)steps;
                return Basin.Radius+1.1f*z+300*t*t*t+4550*pow(t,12);
            }
            static int Side(float distance) => Basin.Span/
                (distance<25 ? 1 : distance<80 ? 2 : distance<360 ? 4 : distance<680 ? 8 : 16);

            int size=0,faces=0,previous=0;
            for (int z=0;z<=steps;z++)
            {
                int count=4*Side(Radius(z)-Basin.Radius);
                size+=count+1;
                if (z>0) faces+=previous+count;
                previous=count;
            }
            points=new Vector3[size];
            indices=new int[faces*3];
            int start=0,f=0;
            for (int z=0;z<=steps;z++)
            {
                float r=Radius(z);
                int side=Side(r-Basin.Radius),count=4*side;
                for (int x=0;x<count;x++)
                {
                    float u=2*r*(x%side)/side-r;
                    points[start+x]=(x/side) switch
                    {
                        0 => new Vector3(-r,-1,-u),
                        1 => new Vector3(u,-1,-r),
                        2 => new Vector3(r,-1,u),
                        _ => new Vector3(-u,-1,r)
                    };
                }
                points[start+count]=points[start];
                // Where the next ring has half the samples, three triangles
                // share its segment. No vertex is left hanging over an edge.
                if (z>0)
                {
                    int stride=previous/count;
                    for (int x=0;x<count;x++)
                    {
                        int a=start-previous-1+x*stride,b=start+x;
                        indices[f++]=a; indices[f++]=b; indices[f++]=a+1;
                        indices[f++]=a+1; indices[f++]=b; indices[f++]=b+1;
                        if (stride==2)
                        {
                            indices[f++]=a+1; indices[f++]=b+1; indices[f++]=a+2;
                        }
                    }
                }
                previous=count;
                start+=count+1;
            }
        }

        static Mesh Grid(string name,Vector3[] points,int[] indices)
        {
            var mesh=new Mesh { indexFormat=IndexFormat.UInt32,name=name,vertices=points };
            mesh.triangles=indices;
            var bounds=mesh.bounds;
            bounds.Expand(new Vector3(0,500,0));
            mesh.bounds=bounds;
            mesh.UploadMeshData(true);
            return mesh;
        }

        // Entry sheets and short waves share the same contact. The wave
        // grid continues to carry the main displacement.
        const int RippleLimit=6;
        readonly Signals contacts;
        readonly Vector4[] wakes=new Vector4[RippleLimit], sections=new Vector4[RippleLimit];

        void BindRipples(float seconds)
        {
            int count=0;
            for (int j=contacts.Count-1;j>=contacts.First;j--)
            {
                var e=contacts[j];
                float age=seconds-e.Time;
                if (age>3.2f) break;
                bool drain=e.Kind==Occurrence.Exit;
                if ((!drain && e.Kind!=Occurrence.Entry) || age<=0 || e.Depth<.04f) continue;
                var entry=new WaterEntry(e,age);
                // Resolve only the packet close to the entry. Larger wakes and
                // depth-dependent travel times come from the fluid solver.
                float size=clamp(entry.Radius,.09f,1.35f);
                float falloff=saturate((3.2f-age)*1.85f)/(1+age*age*1.63f);
                float force=saturate(entry.Kick*.134f)*saturate(entry.Radius*4.3f)
                    *falloff*(1-smoothstep(1.35f,3.7f,entry.Radius));
                if (drain) force*=.62f;
                if (force<.007f) continue;
                int slot=count;
                while (slot>0 && wakes[slot-1].w<force)
                {
                    if (slot<RippleLimit)
                    {
                        wakes[slot]=wakes[slot-1];
                        sections[slot]=sections[slot-1];
                    }
                    slot--;
                }
                if (slot>=RippleLimit) continue;
                count=min(count+1,RippleLimit);
                var p=entry.Centre;
                if (drain) p.y=e.At.y;
                wakes[slot]=new Vector4(p.x,p.z,age,force);
                sections[slot]=new Vector4(entry.Half.x,entry.Half.z,size,p.y);
            }
            Shader.SetGlobalInteger("_ESWakeCount",count);
            if (count==0) return;
            Shader.SetGlobalVectorArray("_ESWakes",wakes);
            Shader.SetGlobalVectorArray("_ESCuts",sections);
        }

        // Keep one prior time level only during slow motion.
        internal void SaveLevel()
        {
            if (!before.IsCreated)
            {
                before=Buffer<Column>();
                blended=Buffer<Column>();
                earlierBed=Buffer<float>();
                earlierFoam=Buffer<float>();
                blendedFoam=Buffer<float>();
            }
            before.CopyFrom(water.Cells);
            earlierBed.CopyFrom(water.Bed);
            earlierFoam.CopyFrom(aeration.Foam);
        }

        NativeArray<T> Buffer<T>() where T:struct =>
            new NativeArray<T>(water.Cells.Length,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);

        JobHandle packing;
        bool pending;

        public void Upload(long tick)
        {
            Prepare(tick,0);
            Commit();
        }

        internal void Prepare(long tick,float back)
        {
            BindRipples(tick*SimulationClock.StepSeconds-back*SimulationClock.StepSeconds);
            if (version == tick && lastBack==back)
            {
                // A frozen world can become visible again after another
                // generation bound its own textures at the same physical time.
                Shader.SetGlobalTexture("_ESOptics",foam);
                Shader.SetGlobalTexture("_ESWater",field);
                return;
            }
            version = tick;
            lastBack=back;
            JobHandle blend=default;
            if (back>0)
                blend=new Blend
                {
                    Before=before,Now=water.Cells,Output=blended,Back=back,
                    OldBed=earlierBed,Bed=water.Bed,OldFoam=earlierFoam,
                    Foam=aeration.Foam,Air=blendedFoam
                }.Schedule(water.Cells.Length,512);
            var occupied=new Occupied { Cells=DrawCells,Wet=wet }.Schedule(patches.Length,1,blend);
            var pack=new Pack
            {
                Bed=water.Bed,Cells=DrawCells,Output=field.GetRawTextureData<float4>(),
                Froth=DrawFoam,Deposit=sediment.LayerDepth,Bank=bank,
                Optics=foam.GetRawTextureData<Color32>()
            }.Schedule(water.Cells.Length,512,blend);
            packing=JobHandle.CombineDependencies(occupied,pack);
            pending=true;
            JobHandle.ScheduleBatchedJobs();
        }

        internal void Commit()
        {
            if (!pending) return;
            packing.Complete();
            pending=false;
            for (int i=0;i<patches.Length;i++)
            {
                bool draw=wet[i]!=0;
                if (patches[i].enabled!=draw) patches[i].enabled=draw;
            }
            field.Apply(false, false);
            foam.Apply(false, false);
            Shader.SetGlobalTexture("_ESOptics",foam);
            Shader.SetGlobalTexture("_ESWater", field);
        }

        // Include the shared edges and one extra cell: Pack extends the wet
        // surface by a vertex to meet the bank. A newly wet patch is visible
        // in the same frame, including during slow-motion interpolation.
        [BurstCompile(CompileSynchronously=true)]
        internal struct Occupied : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Column> Cells;
            [WriteOnly] public NativeArray<byte> Wet;
            public void Execute(int i)
            {
                int x=i%Tiles*TileSpan,z=i/Tiles*TileSpan;
                int right=min(Basin.Span,x+TileSpan+1),end=min(Basin.Span,z+TileSpan+1);
                for (int v=max(0,z-1);v<=end;v++)
                for (int u=max(0,x-1);u<=right;u++)
                    if (Cells[u+v*Basin.Side].Depth>Basin.Film)
                    {
                        Wet[i]=1;
                        return;
                    }
                Wet[i]=0;
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Blend : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Column> Before,Now;
            [ReadOnly] public NativeArray<float> OldBed,Bed,OldFoam,Foam;
            [WriteOnly] public NativeArray<Column> Output;
            [WriteOnly] public NativeArray<float> Air;
            public float Back;
            public void Execute(int i)
            {
                // Use the current bank at cuts. Small changes from immersed
                // solids are included in the interpolated free surface.
                var a=Before[i];
                var b=Now[i];
                float delta=OldBed[i]-Bed[i];
                float t=abs(delta)>.035f ? 0 : Back;
                Output[i]=new Column
                {
                    Depth=lerp(b.Depth,max(0,a.Depth+delta),t),
                    X=lerp(b.X,a.X,t), Z=lerp(b.Z,a.Z,t), Silt=lerp(b.Silt,a.Silt,t)
                };
                Air[i]=lerp(Foam[i],OldFoam[i],t);
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Pack : IJobParallelFor
        {
            [ReadOnly] public NativeArray<float> Bed;
            [ReadOnly] public NativeArray<Column> Cells;
            [WriteOnly] public NativeArray<float4> Output;
            [ReadOnly] public NativeArray<float> Froth, Deposit;
            [ReadOnly] public NativeArray<byte> Bank;
            [WriteOnly] public NativeArray<Color32> Optics;

            public void Execute(int i)
            {
                // Millimetric runoff belongs to the damp soil response. A separate free
                // surface at this spacing would bridge neighbouring hollows on a slope.
                const float film = Basin.Film;
                var c = Cells[i];
                float mineral = c.Silt>0 ? 1-exp(-338*c.Silt/max(.01f,c.Depth)) : 0;
                // Erosion and deposition are opposite signs of the same layer.
                float layer=Deposit[i];
                byte grade=(byte)(128+round(127*clamp(layer*(layer>0 ? 42 : 28),-1,1)));
                Optics[i]=new Color32((byte)(255*saturate(Froth[i])),(byte)(255*sqrt(mineral)),grade,Bank[i]);
                if (c.Depth > film)
                {
                    // Flux lives on faces. Interpolate it to the same point as depth.
                    float inv = .5f / max(.1f, c.Depth);
                    float u = c.X + (i % Basin.Side == 0 ? 0 : Cells[i-1].X);
                    float v = c.Z + (i < Basin.Side ? 0 : Cells[i-Basin.Side].Z);
                    Output[i] = new float4(Bed[i] + c.Depth, c.Depth, u * inv, v * inv);
                    return;
                }
                // Continue the last wetted height for one vertex so the real bank clips the sheet.
                float level = 0;
                int count = 0;
                int x = i % Basin.Side;
                for (int dz = -1; dz <= 1; ++dz)
                for (int dx = -1; dx <= 1; ++dx)
                {
                    int j = i + dx + dz * Basin.Side;
                    if (x + dx < 0 || x + dx >= Basin.Side || j < 0 || j >= Cells.Length || Cells[j].Depth <= film) continue;
                    float stage = Cells[j].Depth + Bed[j];
                    // A front advancing over lower ground tapers to the bed.
                    // Keep steep drops dry instead of stretching a sheet down a cliff.
                    float jump=stage-Bed[i];
                    if (jump>max(.32f,Cells[j].Depth)) continue;
                    level+=jump>Basin.ShoreTolerance ? Bed[i]-.018f : stage;
                    ++count;
                }
                Output[i] = new float4(count == 0 ? Bed[i] - 1.4f : level / count, count == 0 ? -1 : 0, 0, 0);
            }
        }

        public void Dispose()
        {
            if (pending) packing.Complete();
            if (wet.IsCreated) wet.Dispose();
            if (before.IsCreated) before.Dispose();
            if (blended.IsCreated) blended.Dispose();
            if (earlierBed.IsCreated) earlierBed.Dispose();
            if (earlierFoam.IsCreated) earlierFoam.Dispose();
            if (blendedFoam.IsCreated) blendedFoam.Dispose();
            Object.Destroy(field);
            Object.Destroy(foam);
        }
    }
}
