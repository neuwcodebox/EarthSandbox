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
        readonly Material dome, rain, shaft;
        readonly Mesh drops;
        readonly Texture2D noiseMap, winds, waves;
        readonly Texture3D billows;
        readonly GameObject sky, shower, curtain;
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
            shaft=EnvironmentView.Make("EarthCurtain");
            curtain=Landscape.Attach(null,library.For(PieceKind.Beam,0).Mesh,shaft,false);
            curtain.SetActive(false);

            noiseMap = new Texture2D(Resolution,Resolution,TextureFormat.RGBA32,true,true)
            {
                name="Fractus", wrapMode=TextureWrapMode.Repeat, filterMode=FilterMode.Trilinear
            };
            new CloudTexture { Data = noiseMap.GetPixelData<Color32>(0) }.Schedule(Resolution*Resolution,256).Complete();
            noiseMap.Apply(true,true);
            Shader.SetGlobalTexture("_ESFractus",noiseMap);
            billows=MakeBillows();
            Shader.SetGlobalTexture("_ESBillows",billows);
            winds = FlowMap("Local gusts and rain");
            waves = FlowMap("Wind over water");
        }

        static Texture2D FlowMap(string label) =>
            new Texture2D(Weather.N,Weather.N,TextureFormat.RGBAFloat,false,true)
            {
                name=label, wrapMode=TextureWrapMode.Clamp, filterMode=FilterMode.Bilinear
            };

        public void Update(Weather air, Vector3 eye, bool prime)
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
            float deck=state.ShowerGround+77+.58f*state.ShowerRadius;
            float strength=state.ShowerTime>0 ? saturate(state.Shower*min(1,state.ShowerTime)) : 0;
            float rainAtEye=state.Rain*(1-smoothstep(270,613,eye.y));
            if (strength>0)
            {
                // This mesh only bounds the rays to integrate. The opaque depth
                // clips the visible shaft against the opposite slope and forest.
                float span=state.ShowerRadius*4.5f+2*state.Fall.magnitude+18;
                float height=deck+222;
                curtain.transform.position=new Vector3(state.Cloud.x,height*.5f-26,state.Cloud.y);
                curtain.transform.localScale=new Vector3(span,height,span);
                var local=new Vector2(eye.x,eye.z)-state.Cloud;
                float descent=saturate((deck-eye.y)/(deck-state.ShowerGround));
                float d=(local-state.Fall*descent).magnitude/state.ShowerRadius;
                float inside=(1-smoothstep(.47f,1,d))*smoothstep(0,.36f,descent);
                rainAtEye=max(rainAtEye,strength*inside*.48f);
            }
            else if (prime) curtain.transform.position=eye+sky.transform.forward*24;
            bool visible=prime || strength>0;
            if (visible!=curtain.activeSelf) curtain.SetActive(visible);
            Shader.SetGlobalVector("_ESCloud",new Vector4(state.Advection.x,state.Advection.y,overcast,state.Rain));
            Shader.SetGlobalVector("_ESShower",new Vector4(state.Cloud.x,state.Cloud.y,
                state.ShowerRadius,strength));
            Shader.SetGlobalVector("_ESFall",new Vector4(state.Fall.x,state.Fall.y,state.ShowerGround,deck));
            Shader.SetGlobalVector("_ESSky",new Vector4(state.Humidity,rainAtEye,state.Background.x,state.Background.y));
            bool show = prime || state.Rain>.005f || state.ShowerTime>0;
            if (show) air.Roofs.Present(eye);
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

        // A small, periodic distribution of puffs. The sky reuses this volume at
        // different frequencies. Only its sampling coordinates change with wind.
        const int Size=96;
        static Texture3D MakeBillows()
        {
            var texture=new Texture3D(Size,Size,Size,
                UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_UNorm,
                UnityEngine.Experimental.Rendering.TextureCreationFlags.MipChain)
            {
                name="Cloud billows",wrapMode=TextureWrapMode.Repeat,filterMode=FilterMode.Bilinear
            };
            new VolumeTexture { Data=texture.GetPixelData<Color32>(0) }.Schedule(Size*Size*Size,256).Complete();
            texture.Apply(true,true);
            return texture;
        }

        [BurstCompile(CompileSynchronously=true)]
        struct VolumeTexture : IJobParallelFor
        {
            [WriteOnly] public NativeArray<Color32> Data;

            // Cell centres are periodic. Use the real offset to the neighbouring
            // cell but only wrap the hash, so distances also agree at tile edges.
            static float Billow(float3 p,int cells)
            {
                p*=cells;
                var index=(int3)floor(p);
                var f=p-index;
                float best=1;
                for (int z=-1;z<=1;z++)
                for (int y=-1;y<=1;y++)
                for (int x=-1;x<=1;x++)
                {
                    var shift=new int3(x,y,z);
                    // Adjacent integer coordinates differ by a constant in
                    // math.hash. Mix the bits before extracting three offsets.
                    uint seed=hash((index+shift)&(cells-1));
                    seed=(seed^(seed>>16))*0x7feb352du;
                    seed=(seed^(seed>>15))*0x846ca68bu;
                    seed^=seed>>16;
                    var jitter=(float3)(new uint3(seed,seed>>10,seed>>20)&1023u)*(.94f/1023);
                    best=min(best,lengthsq(f-shift-(jitter+.03f)));
                }
                return saturate(1.18f-sqrt(best)*1.33f);
            }

            static byte Encode(float value) => (byte)(saturate(value)*255+.5f);

            public void Execute(int i)
            {
                var p=(new float3(i%Size,i/Size%Size,i/(Size*Size))+.5f)/Size;
                float broad=noise.pnoise(p*4,4);
                float fine=noise.pnoise(p*8+.317f,8);
                float a=Billow(p,4),b=Billow(p,8),c=Billow(p,16);
                float bulk=.5f+.398f*broad+.112f*fine+.35f*(a-.5f);
                Data[i]=new Color32(Encode(bulk),Encode(.69f*b+.31f*c),Encode(c),Encode(.5f+.59f*fine));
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
            Object.Destroy(curtain);
            Object.Destroy(shaft);
            Object.Destroy(shower);
            Object.Destroy(sky);
            Object.Destroy(dome);
            Object.Destroy(rain);
            Object.Destroy(drops);
            Object.Destroy(noiseMap);
            Object.Destroy(billows);
            Object.Destroy(winds);
            Object.Destroy(waves);
        }
    }
}
