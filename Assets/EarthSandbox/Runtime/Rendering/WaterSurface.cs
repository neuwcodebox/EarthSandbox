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
            Landscape.Attach(world.Root.transform,view.Liquid,view.Lake,false);
            Landscape.Attach(world.Root.transform,view.Ocean,view.Lake,false);
            Upload(world.Tick);
        }

        // A single immutable mesh: metre grid plus a smaller half-metre
        // patch. The vertex shader positions the patch on whole cell centres.
        const int FineRadius=56;

        internal static Mesh Inland()
        {
            const int width=Basin.Side, side=4*FineRadius+1, start=width*width;
            var points=new Vector3[start+side*side];
            for (int i=0;i<start;i++)
                points[i]=new Vector3(i%width-Basin.Radius,0,i/width-Basin.Radius);
            for (int z=0;z<side;z++)
            for (int x=0;x<side;x++)
            {
                // Collapse odd border vertices onto coarse endpoints to stitch
                // exactly even when a wave passes under the transition.
                int u=(z==0 || z==side-1) ? x&~1 : x;
                int v=(x==0 || x==side-1) ? z&~1 : z;
                points[start+x+z*side]=new Vector3(.5f*u-FineRadius,1,.5f*v-FineRadius);
            }
            var indices=Landscape.Triangles(width-1,width-1);
            var detail=Landscape.Triangles(side-1,side-1);
            int offset=indices.Length;
            Array.Resize(ref indices,offset+detail.Length);
            for(int i=0;i<detail.Length;i++) indices[offset+i]=start+detail[i];
            return Grid("Liquid",points,indices);
        }

        internal static Mesh Offshore()
        {
            // Match all four sides. The last vertex closes the ring so
            // channels cut by the north, west or east edge continue offshore.
            const int steps=144,front=Basin.Span,row=4*front+1;
            var points=new Vector3[row*(steps+1)];
            for (int z=0;z<=steps;z++)
            {
                float t=z/(float)steps;
                float r=Basin.Radius+1.1f*z+300*t*t*t+4550*pow(t,12);
                for (int x=0;x<row;x++)
                {
                    float u=2*r*(x%front)/(float)front-r;
                    points[z*row+x]=(x/front) switch
                    {
                        0 => new Vector3(-r,-1,-u),
                        1 => new Vector3(u,-1,-r),
                        2 => new Vector3(r,-1,u),
                        _ => new Vector3(x==row-1 ? -r : -u,-1,r)
                    };
                }
            }
            return Grid("Offshore swell",points,Landscape.Triangles(row-1,steps));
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
            packing=new Pack
            {
                Bed=water.Bed,Cells=DrawCells,Output=field.GetRawTextureData<float4>(),
                Froth=DrawFoam,Deposit=sediment.LayerDepth,Bank=bank,
                Optics=foam.GetRawTextureData<Color32>()
            }.Schedule(water.Cells.Length,512,blend);
            pending=true;
            JobHandle.ScheduleBatchedJobs();
        }

        internal void Commit()
        {
            if (!pending) return;
            packing.Complete();
            pending=false;
            field.Apply(false, false);
            foam.Apply(false, false);
            Shader.SetGlobalTexture("_ESOptics",foam);
            Shader.SetGlobalTexture("_ESWater", field);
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
