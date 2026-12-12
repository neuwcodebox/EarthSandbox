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
        readonly Mesh lake, ocean;
        readonly Texture2D field, foam;
        readonly Aeration aeration;
        readonly Sediment sediment;
        readonly NativeArray<byte> bank;
        readonly WaterGrid water;
        long version = -1;

        public WaterSurface(Experiment world, Material material)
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
            lake = Grid(2 * Basin.Span, .5f, Vector3.zero, "Liquid");
            ocean = Grid(128, 76, new Vector3(0, -1, -4800), "Offshore swell");
            Landscape.Attach(world.Root.transform, lake, material, false);
            Landscape.Attach(world.Root.transform, ocean, material, false);
            Upload(world.Tick);
        }

        static Mesh Grid(int count, float step, Vector3 center, string name)
        {
            var m = new Mesh { indexFormat = IndexFormat.UInt32, name = name };
            var points = new Vector3[(count + 1) * (count + 1)];
            for (int i = 0; i < points.Length; ++i)
                points[i] = center + step * new Vector3(i % (count + 1) - count / 2, 0, i / (count + 1) - count / 2);
            m.vertices = points;
            m.triangles = Landscape.Triangles(count, count);
            m.bounds = new Bounds(center, new Vector3(count * step, 500, count * step));
            return m;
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
            Object.Destroy(lake);
            Object.Destroy(ocean);
            Object.Destroy(field);
            Object.Destroy(foam);
        }
    }
}
