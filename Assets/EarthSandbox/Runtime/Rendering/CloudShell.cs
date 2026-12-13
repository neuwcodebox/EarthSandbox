using System;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace EarthSandbox
{
    // Rasterize the back of a small enclosing box. The shader recovers both
    // visible segments of the curved shell and clips them at the scene depth.
    internal sealed class CloudShell : IDisposable
    {
        readonly Mesh bounds;
        readonly Material material;
        RenderParams settings;
        static readonly int SourceId=Shader.PropertyToID("_ESMistOrigin");
        static readonly int StateId=Shader.PropertyToID("_ESMistPhase");

        public CloudShell(Camera camera)
        {
            material=EnvironmentView.Make("EarthMist");
            settings=new RenderParams(material) {
                camera=camera,matProps=new MaterialPropertyBlock(),
                shadowCastingMode=ShadowCastingMode.Off,receiveShadows=false,
                lightProbeUsage=LightProbeUsage.Off,motionVectorMode=MotionVectorGenerationMode.ForceNoMotion
            };
            var corners=new Vector3[8];
            for (int i=0;i<corners.Length;i++)
                corners[i]=new Vector3((i&1)*2-1,(i&2)-1,(i>>2)*2-1);
            bounds=new Mesh { name="Condensing air", vertices=corners,
                triangles=new [] { 0,2,1, 1,2,3, 4,5,6, 5,7,6, 0,4,2, 2,4,6,
                                   1,3,5, 3,7,5, 0,1,4, 4,1,5, 2,6,3, 6,7,3 } };
            bounds.UploadMeshData(true);
        }

        void Render(Vector3 centre,float radius,Vector4 state)
        {
            settings.matProps.SetVector(SourceId,new Vector4(centre.x,centre.y,centre.z,radius));
            settings.matProps.SetVector(StateId,state);
            Graphics.RenderMesh(settings,bounds,0,
                Matrix4x4.TRS(centre,Quaternion.identity,Vector3.one*(radius*1.015f)));
        }

        public void Draw(Experiment w,bool prime)
        {
            var fronts=w.Waves.Mist.Clouds;
            if (prime)
            {
                var eye=settings.camera.transform;
                Render(eye.position+eye.forward*5,.004f,default);
            }
            float now=w.ScreenTime;
            for (int i=0;i<fronts.Count;i++)
            {
                var a=fronts[i];
                if (!a.Observe(now,out float radius,out float density,out float progress)) continue;
                float age=now-a.Birth;
                Vector3 centre=a.Centre+a.Drift*(.27f*age);
                Render(centre,radius,new Vector4(density,progress,a.Moisture,age));
            }
        }

        public void Dispose()
        {
            Object.Destroy(material);
            Object.Destroy(bounds);
        }
    }
}
