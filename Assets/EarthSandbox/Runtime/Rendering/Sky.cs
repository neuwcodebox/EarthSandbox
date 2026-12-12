using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = Unity.Mathematics.Random;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    /// <summary>A shared cloud field drives sunlight, the sky and water. Time only advances with the experiment.</summary>
    sealed class Sky : IDisposable
    {
        const int Resolution = 512;
        readonly Material dome, rain;
        readonly Mesh drops;
        readonly Texture2D noiseMap, winds, waves;
        readonly GameObject sky, shower;
        Weather last;
        long version;

        public Sky(ShapeLibrary library, Camera camera)
        {
            dome = EnvironmentView.Make("EarthSky");
            rain = EnvironmentView.Make("EarthRain");
            drops = MakeRain();
            sky = Landscape.Attach(camera.transform, library.For(PieceKind.Beam,0).Mesh, dome, false);
            sky.transform.localScale = Vector3.one * 18300;
            shower = Landscape.Attach(camera.transform, drops, rain, false);
            shower.SetActive(false);

            noiseMap = new Texture2D(Resolution,Resolution,TextureFormat.RGBA32,true,true)
            {
                name="Fractus", wrapMode=TextureWrapMode.Repeat, filterMode=FilterMode.Trilinear
            };
            new CloudTexture { Data = noiseMap.GetPixelData<Color32>(0) }.Schedule(Resolution*Resolution,256).Complete();
            noiseMap.Apply(true,true);
            Shader.SetGlobalTexture("_ESFractus",noiseMap);
            winds = FlowMap("Local gusts and rain");
            waves = FlowMap("Wind over water");
        }

        static Texture2D FlowMap(string label) =>
            new Texture2D(Weather.N,Weather.N,TextureFormat.RGBAFloat,false,true)
            {
                name=label, wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear
            };

        public void Update(Weather air, Vector3 eye)
        {
            if (air != last || air.Revision != version)
            {
                version = air.Revision;
                last = air;
                winds.SetPixelData(air.Air,0);
                waves.SetPixelData(air.WaterWind,0);
                winds.Apply(false);
                waves.Apply(false);
                Shader.SetGlobalTexture("_ESWind",winds);
                Shader.SetGlobalTexture("_ESWaveWind",waves);
            }
            var state = air.State;
            float overcast = state.Overcast;
            float rainAtEye = air.At(eye).w;
            Shader.SetGlobalVector("_ESCloud",new Vector4(state.Advection.x,state.Advection.y,overcast,state.Rain));
            Shader.SetGlobalVector("_ESShower",new Vector4(state.Cloud.x,state.Cloud.y,
                state.ShowerRadius, state.ShowerTime > 0 ? state.Shower * min(1,state.ShowerTime) : 0));
            Shader.SetGlobalVector("_ESSky",new Vector4(state.Humidity,rainAtEye,state.Background.x,state.Background.y));
            bool show = state.Rain>.005f || state.ShowerTime>0;
            if (show != shower.activeSelf) shower.SetActive(show);
        }

        [BurstCompile(CompileSynchronously = true)]
        struct CloudTexture : IJobParallelFor
        {
            [WriteOnly] public NativeArray<Color32> Data;
            public void Execute(int i)
            {
                float2 p = new float2(i%Resolution,i/Resolution)/Resolution;
                float f = 0, scale = 4, w = .5f;
                float first = noise.pnoise(p*4,4);
                float ridge = 0;
                for (int k=0; k<7; ++k)
                {
                    float x = noise.pnoise(p*scale+float2(.287f,3.085f),scale);
                    f += w*x;
                    ridge += w*(1-abs(x));
                    w *= .57f;
                    scale *= 2;
                }
                Data[i] = new Color32((byte)(saturate(f*.75f+.5f)*255),(byte)(saturate(first*.5f+.5f)*255),
                    (byte)(saturate(ridge-.14f)*255),255);
            }
        }

        static Mesh MakeRain()
        {
            const int count=14200;
            var vertices = new Vector3[count*4];
            var uv = new Vector2[count*4];
            var triangles = new int[count*6];
            var rng = Random.CreateFromIndex(799);
            for (int i=0; i<count; i++)
            {
                Vector3 seed = rng.NextFloat3();
                int k = i*4;
                for (int j=0; j<4; j++)
                {
                    vertices[k+j] = seed;
                    uv[k+j] = new Vector2((j & 1)-.5f,(j>>1)-.5f);
                }
                int t=i*6;
                triangles[t]=k; triangles[t+1]=k+1; triangles[t+2]=k+2;
                triangles[t+3]=k+2; triangles[t+4]=k+1; triangles[t+5]=k+3;
            }
            var mesh = new Mesh { name="Falling rain", vertices=vertices, uv=uv, triangles=triangles };
            mesh.bounds = new Bounds(Vector3.zero,Vector3.one*105);
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void Dispose()
        {
            Object.Destroy(shower);
            Object.Destroy(sky);
            Object.Destroy(dome);
            Object.Destroy(rain);
            Object.Destroy(drops);
            Object.Destroy(noiseMap);
            Object.Destroy(winds);
            Object.Destroy(waves);
        }
    }
}
