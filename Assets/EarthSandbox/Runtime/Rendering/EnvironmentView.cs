using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.HighDefinition;
using Object = UnityEngine.Object;

namespace EarthSandbox
{
    public sealed class EnvironmentView : IDisposable
    {
        public readonly Material Land, Lake;
        internal readonly Mesh Liquid,NearWater,Ocean;
        public readonly ShapeLibrary Shapes;
        internal readonly Conifer Trees;
        readonly int firstFrame=Time.frameCount;
        readonly Sky sky;
        readonly Traces traces;
        readonly Fireball fireball;
        readonly CloudShell condensation;
        public Vector3 Illumination => fireball.Direction;
        public float Glow => fireball.Radiance;
        readonly Understory herbs;
        public bool ShowBoundary { get; set; } = true;
        public int Layer { get; set; }
        Texture2D movement,pressure;
        int pressureGeneration;
        long pressureTick=-1;
        int motionGeneration;
        long lastMotion=-1;
        public int Quads => traces.Quads;
        public int Sprays => traces.Sprays;
        public int SiltClouds => traces.SiltClouds;
        readonly Light sun;
        readonly Camera lens;
        readonly VolumeProfile volume;
        public bool Submerged { get; private set; }

        public EnvironmentView(Camera camera)
        {
            lens=camera;
            var data = camera.GetComponent<HDAdditionalCameraData>();
            data.antialiasing = HDAdditionalCameraData.AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            sun = Object.FindAnyObjectByType<Light>();
            sun.transform.rotation = Quaternion.Euler(32, -52, 0);
            sun.useColorTemperature = true;
            sun.colorTemperature = 5150;
            sun.intensity = 95000;
            sun.shadows = LightShadows.Soft;
            Shader.SetGlobalVector("_Sunward", -sun.transform.forward);

            volume = Object.FindAnyObjectByType<Volume>().profile;
            Get<VisualEnvironment>().skyType.Override(0);
            var exposure = Get<Exposure>();
            exposure.mode.Override(ExposureMode.Fixed);
            exposure.fixedExposure.Override(13.55f);
            Get<MotionBlur>().intensity.Override(0);
            var shadow = Get<HDShadowSettings>();
            shadow.maxShadowDistance.Override(285);
            Get<Tonemapping>().mode.Override(TonemappingMode.ACES);
            var bloom = Get<Bloom>();
            bloom.intensity.Override(.19f);
            bloom.threshold.Override(1.24f);
            var fog = Get<Fog>();
            fog.enabled.Override(false);
            fog.enableVolumetricFog.Override(false);
            fog.baseHeight.Override(15);
            fog.maximumHeight.Override(510);
            fog.meanFreePath.Override(640);
            var ao = Get<ScreenSpaceAmbientOcclusion>();
            ao.intensity.Override(.9f);
            ao.radius.Override(1.2f);

            Shapes = new ShapeLibrary();
            Trees = new Conifer();
            sky = new Sky(Shapes,camera);
            traces = new Traces(camera);
            fireball = new Fireball(camera,sun);
            condensation=new CloudShell(camera);
            herbs = new Understory(camera);
            Land = Make("EarthGround");
            Lake = Make("EarthWater");
            Liquid=WaterSurface.Inland();
            NearWater=WaterSurface.Near();
            Ocean=WaterSurface.Offshore();
            foreach (string key in new [] { "Meadow", "Strata", "Moss", "Scree", "Granite", "Timber", "Bark", "Litter" })
            {
                Shader.SetGlobalTexture("_ES" + key, Resources.Load<Texture2D>("Surface/" + key));
                Shader.SetGlobalTexture("_ES" + key + "N", Resources.Load<Texture2D>("Surface/" + key + "Normal"));
            }
        }

        T Get<T>() where T : VolumeComponent => volume.TryGet<T>(out var component) ? component : volume.Add<T>();

        public static Material Make(string name)
        {
            var shader = Resources.Load<Shader>("Shaders/" + name);
            if (!shader) throw new InvalidOperationException("Missing shader " + name);
            return new Material(shader) { name = name };
        }

        public void Present(Experiment world, Vector3 eye)
        {
            Shader.SetGlobalVector("_ESDomain",new Vector4(Basin.Radius,Basin.Span,
                Basin.Span+world.Waves.Air.Spacing,Basin.Span+Weather.Interval));
            Shader.SetGlobalFloat("_ESBack",world.Motion.Back);
            var water = Swell.Observe(world,eye);
            Submerged = water.HasSurface && eye.y < water.Level;
            // Prime the actual HDRP vertex layouts, blend states and targets
            // during startup. Empty quads never cover a pixel.
            bool prime=Time.frameCount==firstFrame;
            sky.Update(world.Weather,eye,prime);
            long start=world.Costs?.Sample()??0;
            world.Land.Upload(eye,lens.pixelHeight*.5f/Mathf.Tan(lens.fieldOfView*Mathf.Deg2Rad*.5f));
            world.Costs?.Add(Stage.TerrainUpload,start);
            start=world.Costs?.Sample()??0;
            world.Thermal.Upload();
            world.Costs?.Add(Stage.ThermalUpload,start);
            bool active=world.Waves.Active;
            Shader.SetGlobalVector("_ESLayers",new Vector4(Layer,ShowBoundary ? 1 : 0,world.Weather.State.AirK-273.15f,0));
            if (Layer==2 && active && (pressureTick!=world.Tick || pressureGeneration!=world.Generation))
            {
                var air=world.Waves.Air;
                if (!pressure) pressure=new Texture2D(air.N,air.N,TextureFormat.RFloat,false,true)
                    { name="Surface air pressure", wrapMode=TextureWrapMode.Clamp };
                pressure.SetPixelData(air.Value,0);
                pressure.Apply(false,false);
                Shader.SetGlobalTexture("_ESPressure",pressure);
                pressureTick=world.Tick;
                pressureGeneration=world.Generation;
            }
            Shader.SetGlobalFloat("_ESShaking",active ? 1 : 0);
            if (active && (lastMotion!=world.Tick || motionGeneration!=world.Generation))
            {
                var waves=world.Waves;
                if (!movement)
                    movement=new Texture2D(waves.Air.N,waves.Air.N,TextureFormat.RGBAFloat,false,true)
                        { name="Transient ground and air motion", wrapMode=TextureWrapMode.Clamp };
                movement.SetPixelData(waves.Motion,0);
                movement.Apply(false,false);
                Shader.SetGlobalTexture("_ESMotion",movement);
                lastMotion=world.Tick;
                motionGeneration=world.Generation;
            }
            world.Costs?.Mark(Stage.Atmosphere);
            fireball.Draw(world,prime);
            if (!Submerged) condensation.Draw(world,prime);
            world.Costs?.Mark(Stage.Bolide);
            traces.Render(world,Submerged,prime);
            world.Costs?.Mark(Stage.Particles);
            var wind = world.Weather.State.Background / 12;
            Shader.SetGlobalVector("_ESView", new Vector4(world.ScreenTime, Submerged ? 1 : 0, wind.x, wind.y));
            Shader.SetGlobalTexture("_ESTrails",world.Settlement.Trails);
            var shape=world.Basin.Shape;
            Shader.SetGlobalVector("_ESBasin",new Vector4(shape.Level,shape.Mouth,shape.Outlet-5,0));
            var swell=world.VisibleSea;
            void Front(Surge s,string ray,string shape,string pulse)
            {
                Shader.SetGlobalVector(ray,new Vector4(s.Entry.x,s.Entry.y,s.Direction.x,s.Direction.y));
                Shader.SetGlobalVector(shape,new Vector4(s.Height,s.Radius,s.Travel,s.Speed*s.Period));
                Shader.SetGlobalFloat(pulse,s.Count);
            }
            Front(swell.A,"_ESRayA","_ESShapeA","_ESPulsesA");
            Front(swell.B,"_ESRayB","_ESShapeB","_ESPulsesB");
            Shader.SetGlobalVector("_ESSeaH",swell.Amplitude);
            Shader.SetGlobalVector("_ESSeaT",swell.Phase);
            Shader.SetGlobalVector("_ESSeaX",swell.Across);
            Shader.SetGlobalVector("_ESSeaZ",swell.Along);
            var options=shape.Options;
            Shader.SetGlobalVector("_ESSeason",new Vector4(options.Season,world.Forest.Cover,options.Climate,(int)shape.Form));
            if (Layer<6) herbs.Draw(world,eye);
            Shader.SetGlobalFloat("_ESImmersion",Submerged ? water.Level-eye.y : 0);
        }

        public void Dispose()
        {
            if (movement) Object.Destroy(movement);
            if (pressure) Object.Destroy(pressure);
            herbs.Dispose();
            fireball.Dispose();
            condensation.Dispose();
            traces.Dispose();
            sky.Dispose();
            Trees.Dispose();
            Shapes.Dispose();
            Object.Destroy(Land);
            Object.Destroy(Lake);
            Object.Destroy(Liquid);
            Object.Destroy(NearWater);
            Object.Destroy(Ocean);
        }
    }
}
