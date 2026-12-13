using System;
using System.Runtime.InteropServices;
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
        enum Medium { Droplet, Bubble, Spray, Dust, Silt, Chip, Sheet, Cavity, Smoke, Ember, Fire, Steam, Trail, Shard, Spark }
        const int Capacity=14500;
        const float Gravity=9.81f;
        const MeshUpdateFlags Fast = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices |
            MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontResetBoneBounds;

        [StructLayout(LayoutKind.Sequential)]
        struct Vertex
        {
            public Vector3 Position;
            public Color32 Tint;
            public Vector4 Data;

            public Vertex(Vector3 p, Color32 colour, float u,float v,Medium medium,float variation)
            {
                Position=p;
                Tint=colour;
                Data=new Vector4(u,v,(float)medium,variation);
            }
        }

        readonly Vertex[] buffer=new Vertex[Capacity*4];
        readonly Mesh mesh;
        readonly Material material;
        readonly GameObject go;
        readonly Camera camera;
        Vector3 eye,right,up,forward;
        bool submerged;
        public int Quads { get; private set; }
        public int ActiveHits { get; private set; }
        public bool Limited => Quads>=Capacity;
        public int Sprays { get; private set; }
        public int SiltClouds { get; private set; }

        public Traces(Camera camera)
        {
            this.camera=camera;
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
            Object.Destroy(go);
            Object.Destroy(material);
            Object.Destroy(mesh);
        }

        public void Render(Experiment world,bool underwater,bool prime)
        {
            Quads=ActiveHits=Sprays=SiltClouds=0;
            var pose=camera.transform;
            eye=pose.position;
            right=pose.right;
            up=pose.up;
            forward=pose.forward;
            submerged=underwater;
            if (!submerged)
            {
                var strikes=world.Entry.Strikes;
                for (int i=strikes.Count-1;i>=0 && Quads<Capacity/3;i--)
                {
                    var e=strikes[i];
                    float d=Vector3.Distance(e.At,eye);
                    if (d>400+28*e.Radius) continue;
                    var r=new Random(unchecked((uint)(e.Sequence*937+3791))|1u);
                    Ejecta(e,world.Weather.Drift(e),world.Seconds-e.Time,Mathf.Clamp01((50+23*e.Radius)/(d+.3f)),ref r);
                }
            }
            Burning(world);
            var log=world.Events;
            float now=world.Seconds;
            for (int j=log.Count-1;j>=log.First && !Limited;j--)
            {
                var e=log[j];
                float age=now-e.Time;
                if (age>9.1f) break;
                if (age<0 || e.Energy<.5f) continue;
                var relative=e.At-eye;
                float d=relative.magnitude;
                if (d>165+128*e.Radius || Vector3.Dot(forward,relative)<-24-6*e.Radius) continue;

                float detail=Mathf.Clamp01((20+42*e.Radius)/(d+.3f));
                var r=new Random(unchecked((uint)(e.Sequence*937+e.Source*29+3791))|1u);
                int before=Quads;
                switch (e.Kind)
                {
                    case Occurrence.Entry:
                        if (!submerged && age<4.6f)
                        {
                            Splash(e,age,detail,ref r);
                            if (Quads>before) Sprays++;
                        }
                        else if (submerged && age<7)
                            Entrained(e,age,detail,ref r);
                        break;
                    case Occurrence.Wash:
                        if (age<2.6f)
                        {
                            Wash(e,age,detail,ref r);
                            if (!submerged && Quads>before) Sprays++;
                        }
                        break;
                    case Occurrence.Exit:
                        if (!submerged && age<1.3f) Drips(e,age,detail,ref r);
                        break;
                    case Occurrence.BedHit:
                        if (submerged && age<9)
                        {
                            Impact(e,Vector3.zero,age,detail,true,ref r);
                            if (Quads>before) SiltClouds++;
                        }
                        break;
                    case Occurrence.Break:
                    case Occurrence.Rattle:
                    case Occurrence.Excavate:
                    case Occurrence.Raise:
                    case Occurrence.Contact:
                        bool wet=e.Depth>.055f && e.At.y<e.Surface-.035f;
                        if (!wet && !submerged && (e.Kind==Occurrence.Contact || e.Kind==Occurrence.Break))
                        {
                            Piece p=world.Pieces[e.Source],q=world.Pieces[e.Target];
                            bool terrain=q==null && e.Kind==Occurrence.Contact;
                            if (!terrain || p?.Kind==PieceKind.Glass || p?.Kind==PieceKind.Metal)
                            {
                                Piece surface=q?.Wood==true || q?.Kind==PieceKind.Metal || q?.Kind==PieceKind.Glass ? q : p;
                                if (surface!=null && (surface.Wood || surface.Kind==PieceKind.Glass || surface.Kind==PieceKind.Metal))
                                {
                                    if (age<1.45f) Splinters(e,surface,age,detail,ref r);
                                    break;
                                }
                            }
                        }
                        if (wet==submerged && age<(wet?8:4.8f) && (wet || e.Wetness<.98f || e.Kind==Occurrence.Break))
                            Impact(e,wet ? Vector3.zero : world.Weather.Drift(e),age,detail,wet,ref r);
                        break;
                }
                if (before!=Quads) ActiveHits++;
            }
            if (!Limited) Whitewater(world);
            if (submerged) Motes(now);
            else Drips(world);
            int drawn=prime ? Mathf.Max(1,Quads) : Quads;
            bool visible=drawn>0;
            if (go.activeSelf!=visible) go.SetActive(visible);
            if (!visible) return;
            mesh.SetVertexBufferData(buffer,0,0,drawn*4,0,Fast);
            var section=new SubMeshDescriptor(0,drawn*6) { vertexCount=drawn*4, bounds=mesh.bounds };
            mesh.SetSubMesh(0,section,Fast);
        }

        void Drips(Experiment world)
        {
            var air=world.Weather;
            if (air.State.Rain<.03f && air.State.ShowerTime<=0) return;
            var exits=air.Roofs.Eaves;
            for (int i=0;i<exits.Count && !Limited;i++)
            {
                var edge=exits[i];
                float distance=(edge-eye).sqrMagnitude;
                if (distance>31*31) continue;
                var field=air.At(edge);
                if (field.w<.032f) continue;
                float brightness=field.w*(1-Ease((distance-144)/815));
                float floor=world.Basin.Height(edge.x,edge.z);
                float time=Mathf.Sqrt(Mathf.Max(0,2*(edge.y-floor)/Gravity));
                if (time<.16f) continue;
                Vector3 wind=new Vector3(field.x,0,field.y)*.061f;
                var rand=Random.CreateFromIndex((uint)(1347+i*5139));
                for (int j=0;j<4;j++)
                {
                    float seed=rand.NextFloat(0,1);
                    float u=Mathf.Repeat(world.Seconds/time+seed,1);
                    float t=time*u;
                    Vector3 jitter=Direction(rand.NextFloat(0,6.283f))*rand.NextFloat(.008f,.067f);
                    Vector3 p=edge+wind*(t*t)+jitter*(1+2*t)-Vector3.up*(Gravity*.5f*t*t);
                    float opacity=brightness*rand.NextFloat(.23f,.69f);
                    float width=rand.NextFloat(.005f,.012f);
                    var v=wind*(2*t)-Vector3.up*(t*Gravity);
                    Streak(Medium.Droplet,p,v,width,Alpha(new Color32(193,219,228,255),opacity),seed,.014f);
                }
            }
        }

        static Vector3 Direction(float theta) => new Vector3(Mathf.Cos(theta),0,Mathf.Sin(theta));
        static float Ease(float t) { t=Mathf.Clamp01(t); return t*t*(3-2*t); }

        static Color32 Alpha(Color32 colour,float amount)
        {
            colour.a=(byte)(255*Mathf.Clamp01(amount));
            return colour;
        }

        void Quad(Medium medium,Vector3 centre,Vector3 halfX,Vector3 halfY,Color32 tint,float f)
        {
            if (Limited || tint.a==0) return;
            int i=Quads++*4;
            buffer[i]=new Vertex(centre-halfX-halfY,tint,-1,-1,medium,f);
            buffer[i+1]=new Vertex(centre+halfX-halfY,tint,1,-1,medium,f);
            buffer[i+2]=new Vertex(centre+halfX+halfY,tint,1,1,medium,f);
            buffer[i+3]=new Vertex(centre-halfX+halfY,tint,-1,1,medium,f);
        }

        void Cloud(Medium medium,Vector3 p,float size,Color32 tint,float phase) =>
            Quad(medium,p,right*size,up*size,tint,phase);

        void Streak(Medium medium,Vector3 p,Vector3 velocity,float radius,Color32 tint,float variation,float exposure=.006f)
        {
            var along=velocity-forward*Vector3.Dot(velocity,forward);
            float extent=along.magnitude;
            var y=extent<.001f ? up : along/extent;
            var x=Vector3.Cross(y,forward);
            Quad(medium,p,x*radius,y*(radius+extent*exposure),tint,variation);
        }

        void Segment(Medium medium,Vector3 a,Vector3 b,Vector3 c,Vector3 d,
            float x,float width,float y,float height,Color32 tint,float param)
        {
            if (Limited) return;
            int i=Quads++*4;
            buffer[i]=new Vertex(a,tint,x,y,medium,param);
            buffer[i+1]=new Vertex(b,tint,x+width,y,medium,param);
            buffer[i+2]=new Vertex(c,tint,x+width,y+height,medium,param);
            buffer[i+3]=new Vertex(d,tint,x,y+height,medium,param);
        }
    }
}
