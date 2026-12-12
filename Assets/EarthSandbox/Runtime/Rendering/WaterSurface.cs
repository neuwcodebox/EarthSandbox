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

        public WaterSurface(Experiment world, EnvironmentView view)
        {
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
            Landscape.Attach(world.Root.transform,view.Liquid,view.Lake,false);
            Landscape.Attach(world.Root.transform,view.Ocean,view.Lake,false);
            Upload(world.Tick);
        }

        // Both generations in a replay sample their own water field on these
        // immutable meshes. Allocate them once for the lifetime of the view.
        internal static Mesh Inland()
        {
            const int width=Basin.GroundSide;
            var points=new Vector3[width*width];
            for (int i=0;i<points.Length;i++)
                points[i]=new Vector3(i%width*Basin.Interval-Basin.Radius,0,i/width*Basin.Interval-Basin.Radius);
            return Grid("Liquid",points,width-1,width-1);
        }

        internal static Mesh Offshore()
        {
            // The three sides share a continuous strip. The first row matches
            // every half-metre edge vertex. Only distant rings are sparse.
            const int steps=144,side=512,front=Basin.GroundSide-1,row=2*side+front+1;
            var points=new Vector3[row*(steps+1)];
            for (int z=0;z<=steps;z++)
            {
                float t=z/(float)steps;
                float r=Basin.Radius+1.1f*z+300*t*t*t+4550*pow(t,12);
                for (int x=0;x<row;x++)
                {
                    if (x<side) points[z*row+x]=new Vector3(-r,-1,lerp(64,-r,x/(float)side));
                    else if (x<=side+front) points[z*row+x]=new Vector3((x-side-front/2)*(2*r/front),-1,-r);
                    else points[z*row+x]=new Vector3(r,-1,lerp(-r,64,(x-side-front)/(float)side));
                }
            }
            return Grid("Offshore swell",points,row-1,steps);
        }

        static Mesh Grid(string name,Vector3[] points,int x,int z)
        {
            var mesh=new Mesh { indexFormat=IndexFormat.UInt32,name=name,vertices=points };
            mesh.triangles=Landscape.Triangles(x,z);
            var bounds=mesh.bounds;
            bounds.Expand(new Vector3(0,500,0));
            mesh.bounds=bounds;
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void Upload(long tick)
        {
            if (version == tick)
            {
                // A frozen world can become visible again after another
                // generation bound its own textures at the same physical time.
                Shader.SetGlobalTexture("_ESOptics",foam);
                Shader.SetGlobalTexture("_ESWater",field);
                return;
            }
            version = tick;
            new Pack
            {
                Bed = water.Bed, Cells = water.Cells, Output = field.GetRawTextureData<float4>(),
                Froth = aeration.Foam, Deposit = sediment.LayerDepth, Bank = bank,
                Optics = foam.GetRawTextureData<Color32>()
            }.Schedule(water.Cells.Length, 512).Complete();
            field.Apply(false, false);
            foam.Apply(false, false);
            Shader.SetGlobalTexture("_ESOptics",foam);
            Shader.SetGlobalTexture("_ESWater", field);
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
                const float film = .029f;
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
                    if (Bed[i] + .043f < stage) continue;
                    level += stage;
                    ++count;
                }
                Output[i] = new float4(count == 0 ? Bed[i] - 1.4f : level / count, count == 0 ? -1 : 0, 0, 0);
            }
        }

        public void Dispose()
        {
            Object.Destroy(field);
            Object.Destroy(foam);
        }
    }
}
