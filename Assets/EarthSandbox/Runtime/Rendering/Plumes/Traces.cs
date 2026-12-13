using System;
using static EarthSandbox.ParticleBatch;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    /// <summary>
    /// Rebuild light fragments from the contact record in simulation time. A single fixed-size
    /// vertex buffer holds spray, airborne material, and torn sheets. No particle owns a body.
    /// </summary>
    sealed partial class Traces : IDisposable
    {
        const MeshUpdateFlags Fast = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices |
            MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        ParticleBatch batch;
        readonly Mesh mesh;
        readonly Material material;
        readonly GameObject go;
        readonly Camera camera;
        Vector3 eye=>batch.eye;
        Vector3 right=>batch.right;
        Vector3 up=>batch.up;
        Vector3 forward=>batch.forward;
        bool submerged=>batch.submerged;
        public int Quads=>batch.Quads;
        public int ActiveHits=>batch.ActiveHits;
        public bool Limited=>batch.Limited;
        public int Sprays=>batch.Sprays;
        public int SiltClouds=>batch.SiltClouds;

        public Traces(Camera camera)
        {
            this.camera=camera;
            batch.Allocate();
            AllocateFire();
            mesh=new Mesh { name="Spray and suspended particles" };
            mesh.MarkDynamic();
            mesh.SetVertexBufferParams(Capacity*4,
                new VertexAttributeDescriptor(VertexAttribute.Position,VertexAttributeFormat.Float32,3),
                new VertexAttributeDescriptor(VertexAttribute.Color,VertexAttributeFormat.UNorm8,4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0,VertexAttributeFormat.Float32,4));
            var index=new ushort[Capacity*6];
            for (int j=0;j<Capacity;j++)
            {
                int k=j*4,i=j*6;
                index[i]=(ushort)k;
                index[i+1]=(ushort)(k+1);
                index[i+2]=(ushort)(k+2);
                index[i+3]=(ushort)k;
                index[i+4]=(ushort)(k+2);
                index[i+5]=(ushort)(k+3);
            }
            mesh.SetIndexBufferParams(index.Length,IndexFormat.UInt16);
            mesh.SetIndexBufferData(index,0,0,index.Length,Fast);
            mesh.subMeshCount=1;
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(520,440,520));
            material=EnvironmentView.Make("EarthParticles");
            go=Landscape.Attach(null,mesh,material,false);
            go.SetActive(false);
        }

        public void Dispose()
        {
            batch.Dispose();
            DisposeFire();
            Object.Destroy(go);
            Object.Destroy(material);
            Object.Destroy(mesh);
        }

        public void Render(Experiment world,bool underwater,bool prime)
        {
            batch.Begin(camera.transform,underwater);
            if (!submerged)
            {
                var strikes=world.Entry.Strikes;
                for (int i=strikes.Count-1;i>=0 && Quads<Capacity/3;i--)
                {
                    var e=strikes[i];
                    if (e.Time>world.ScreenTime) continue;
                    float d=Vector3.Distance(e.At,eye);
                    if (d>400+28*e.Radius) continue;
                    var r=new Random(unchecked((uint)(e.Sequence*937+3791))|1u);
                    batch.Ejecta(e,world.Weather.Drift(e),world.ScreenTime-e.Time,Mathf.Clamp01((50+23*e.Radius)/(d+.3f)),ref r);
                }
            }
            world.Costs?.Mark(Stage.Ejecta);
            Burning(world);
            world.Costs?.Mark(Stage.Fire);
            if (!Limited) batch.Contacts(world);
            world.Costs?.Mark(Stage.PlumeHits);
            batch.Drainage(world);
            if (!Limited) batch.Whitewater(world);
            if (submerged) batch.Motes(world.ScreenTime);
            else batch.Drips(world);
            world.Costs?.Mark(Stage.Foam);
            int drawn=prime ? Mathf.Max(1,Quads) : Quads;
            bool visible=drawn>0;
            if (go.activeSelf!=visible) go.SetActive(visible);
            if (!visible) return;
            mesh.SetVertexBufferData(batch.Buffer,0,0,drawn*4,0,Fast);
            var section=new SubMeshDescriptor(0,drawn*6) { vertexCount=drawn*4, bounds=mesh.bounds };
            mesh.SetSubMesh(0,section,Fast);
        }
    }
}
