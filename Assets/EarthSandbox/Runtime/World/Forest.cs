using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using Random = Unity.Mathematics.Random;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    /// <summary>Trunks are persistent pieces in the physical catchment. The rim only contributes silhouettes.</summary>
    public sealed class Forest
    {
        readonly List<Piece> stems = new List<Piece>();
        readonly List<Stand> distant = new List<Stand>();
        readonly GroveBatch[] batches;
        readonly GroveBatch sprays;
        public IReadOnlyList<Piece> Trees => stems;
        readonly Experiment world;
        readonly List<Plant> nursery=new List<Plant>();
        readonly Collider[] visitors=new Collider[32];
        public float Cover { get; private set; }
        public int Fringe => distant.Count;
        public Piece Focal { get; private set; }

        struct Plant
        {
            public Vector3 Root,Size;
            public Quaternion Rotation;
            public float Distance,Chance;
            public int Variety;
            public Piece Tree;
            public bool Hidden;
        }

        struct Stand
        {
            public float3 Centre;
            public float Height, Yaw;
            public int Variety;
        }

        public Forest(Experiment world, EnvironmentView view)
        {
            this.world=world;
            var library = view.Trees;
            sprays=new GroveBatch(library.Material,library.Sprig);
            batches = new GroveBatch[library.Meshes.Length];
            for (int i = 0; i < batches.Length; ++i)
                batches[i] = new GroveBatch(library.Material, library.Meshes[i]);
            var b = world.Basin;
            var rng = Geography.Stream(unchecked((uint)b.Shape.Options.Seed * 1129u + 4397));
            const float spacing = 3.55f;
            for (float z0 = -141; z0 < Basin.Radius-1; z0 += spacing)
            for (float x0 = -Basin.Radius+2; x0 < Basin.Radius-1; x0 += spacing)
            {
                float x = x0 + rng.NextFloat(-1.43f,1.43f);
                float z = z0 + rng.NextFloat(-1.43f,1.43f);
                float h = b.Height(x,z);
                if (h <= b.Shape.Stage(z)+.75f || b.Normal(x,z).y < .694f) continue;
                if (abs(x-b.Pier.x)<6.2f && abs(z-b.Pier.z)<3.5f) continue;
                if (abs(z-b.Bluff.z)<18 && abs(x-b.Bluff.x)<7.5f) continue;
                float2 p = new float2(x,z);
                float d = lengthsq(p-new float2(b.Grove.x,b.Grove.z));
                float chance=rng.NextFloat();
                float tall = rng.NextFloat(5.7f,15.8f) * (1-.26f*noise.snoise(.025f*p));
                if (d < 8*8) tall = max(9,tall);
                int variety = rng.NextInt(0,Conifer.Varieties);
                float size = tall*Conifer.Diameter(variety);
                var rotation = Quaternion.Euler(rng.NextFloat(-3,3),rng.NextFloat(360),rng.NextFloat(-4,4));
                if (world.Settlement.Cleared(x,z)) continue;
                nursery.Add(new Plant { Root=new Vector3(x,h-.27f,z),Size=new Vector3(size,tall,size),
                    Rotation=rotation,Distance=d,Chance=chance,Variety=variety });
            }
            Physics.SyncTransforms();
            SetCover(b.Shape.Options.TreeCover);
        }

        bool Occupied(in Plant plant)
        {
            var basin=world.Basin;
            Vector3 p=plant.Root;
            if (Mathf.Abs(basin.Height(p.x,p.z)-p.y-.27f)>.19f || basin.Sample(p).Depth>.08f) return true;
            Vector3 axis=plant.Rotation*Vector3.up;
            int n=world.Physics.OverlapCapsule(p+axis*.38f,p+axis*plant.Size.y,plant.Size.x*.56f,visitors);
            for (int i=0;i<n;i++)
            {
                var part=world.Pieces.Find(visitors[i]);
                if (part!=null && part.Support!=Fixing.Rooted) return true;
            }
            return false;
        }

        // Every potential plot has an independent cover threshold. Retain altered trees,
        // fallen wood and stumps. Repeated thinning/restoration reuses the same colliders.
        public void SetCover(float value)
        {
            var b=world.Basin;
            var shape=b.Shape;
            Cover=saturate(value);
            float nearest=float.MaxValue;
            Focal=null;
            for (int k=0;k<nursery.Count;k++)
            {
                var plant=nursery[k];
                var tree=plant.Tree;
                if (tree!=null && (!plant.Hidden && tree.Removed || tree.Support!=Fixing.Rooted)) continue;
                float2 point=new float2(plant.Root.x,plant.Root.z);
                float chance=Density(point,shape.Phase,Cover);
                if (plant.Distance<16*16) chance=max(chance,.98f*Cover);
                bool retain=tree!=null && (tree.Damage>0 || tree.Char>0 || tree.Temperature>343);
                bool present=plant.Chance<chance || retain;
                if (present && (tree==null || plant.Hidden) && Occupied(plant)) continue;
                if (tree==null)
                {
                    if (!present) continue;
                    Vector3 centre=plant.Root+plant.Rotation*Vector3.up*(plant.Size.y*.5f);
                    tree=plant.Tree=world.Pieces.Add(PieceKind.Tree,centre,plant.Size,plant.Rotation,Fixing.Rooted,plant.Variety);
                    tree.Moisture=.11f+.28f*b.Shape.Options.Climate;
                    stems.Add(tree);
                }
                else if (present==plant.Hidden)
                {
                    tree.Removed=plant.Hidden=!present;
                    tree.Node.gameObject.SetActive(present);
                    tree.WindLoad=0;
                }
                nursery[k]=plant;
                if (present && plant.Distance<nearest)
                {
                    nearest=plant.Distance;
                    Focal=tree;
                }
            }
            RefreshFringe();
        }

        internal void Record(RecordBuffer r)
        {
            float level=r.Value(Cover);
            if (!r.Write && level!=Cover)
            {
                Cover=level;
                RefreshFringe();
            }
            Focal=world.Pieces[r.Value(Focal?.Id??-1)];
            int count=r.Value(stems.Count);
            int begin=r.Key ? 0 : r.Write ? r.Stems : stems.Count;
            if (!r.Write && r.Key) stems.Clear();
            for (int i=begin;i<count;i++)
            {
                int id=r.Value(r.Write ? stems[i].Id : -1);
                if (!r.Write) stems.Add(world.Pieces[id]);
            }
            if (r.Write) r.Stems=count;
            if (!r.Key) return;
            var state=RecordBuffer.Scratch<int>(nursery.Count);
            if (r.Write)
                for (int i=0;i<nursery.Count;i++)
                {
                    var p=nursery[i];
                    int id=p.Tree?.Id+1??0;
                    state[i]=p.Hidden ? -id : id;
                }
            r.Data(state,nursery.Count);
            if (!r.Write)
                for (int i=0;i<nursery.Count;i++)
                {
                    var p=nursery[i];
                    p.Tree=world.Pieces[abs(state[i])-1];
                    p.Hidden=state[i]<0;
                    nursery[i]=p;
                }
        }

        void RefreshFringe()
        {
            var shape=world.Basin.Shape;
            shape.Options.TreeCover=Cover;
            distant.Clear();
            if (Cover<=0) return;
            using var buffer=new NativeArray<Stand>(Rim.Samples*Rim.Samples,Allocator.TempJob);
            new Rim { Shape=shape, Items=buffer }.Schedule(buffer.Length,128).Complete();
            foreach (var item in buffer) if (item.Height>0) distant.Add(item);
        }

        public void Register(Piece fragment)
        {
            if (!fragment.Bough && fragment.Crown.y<=fragment.Crown.x) return;
            stems.Add(fragment);
            if (Focal==null || Focal.Removed) Focal=fragment;
        }

        static float Density(float2 point, float2 shift, float total)
        {
            float broad = noise.snoise(point*.014f + shift);
            float narrow = noise.snoise(point*.046f + shift);
            return saturate((total-.27f)*1.46f + broad*.64f + narrow*.38f) * min(1,total*5);
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Rim : IJobParallelFor
        {
            public const int Samples = 182;
            public Geography Shape;
            [WriteOnly] public NativeArray<Stand> Items;
            public void Execute(int index)
            {
                var r = Geography.Stream(unchecked((uint)(index+Shape.Options.Seed*121)));
                float2 p = (new float2(index%Samples,index/Samples)-Samples*.5f)*5.4f + r.NextFloat2(-2.6f,2.6f);
                float distance = cmax(abs(p));
                if (distance < Basin.Radius || p.y < -150 || r.NextFloat() >
                    Density(p,Shape.Phase,Shape.Options.TreeCover)*(1-smoothstep(288,478,distance))) return;
                float h = Shape.Elevation(p);
                if (h < 1 || h > 165) return;
                float scale = r.NextFloat(6.5f,16);
                Items[index] = new Stand
                {
                    Height=scale, Centre=new float3(p.x,h+scale*.5f-1.65f,p.y),
                    Yaw=r.NextFloat(0,360), Variety=r.NextInt(0,Conifer.Varieties)
                };
            }
        }

        static bool Outside(Vector3 delta, Vector3 axis, float limit)
        {
            float range = Vector3.Dot(delta,axis);
            // Keep a band for shadow casters just behind the eye.
            if (range < -47) return true;
            float guard = range+54;
            return delta.sqrMagnitude*limit > guard*guard;
        }

        public void Draw(Camera camera)
        {
            Vector3 eye = camera.transform.position, forward = camera.transform.forward;
            float half = tan(radians(camera.fieldOfView)*.5f);
            float cone = 1/(1+half*half*(1+camera.aspect*camera.aspect));
            for (int i = 0; i < stems.Count; ++i)
            {
                var tree = stems[i];
                if (tree.Removed) continue;
                bool standing = tree.Support == Fixing.Rooted;
                Vector3 p = standing ? tree.Origin : tree.Position;
                Vector3 d = p - eye;
                if (Outside(d,forward,cone)) continue;
                int lod = d.sqrMagnitude < 58*58 ? 0 : d.sqrMagnitude < 159*159 ? 1 : 2;
                var r = standing ? tree.Basis : tree.Rotation;
                if (tree.Bough)
                {
                    if (lod<2)
                        sprays.Push(p,r,tree.Size.y,new Vector4(tree.Char,tree.Moisture,tree.Temperature,tree.Fuel),
                            new Vector4(0,1,1,0));
                    continue;
                }
                if (tree.Fragment) p-=r*tree.TextureOffset;
                batches[tree.Variant + lod*Conifer.Varieties].Push(p,r,tree.InitialSize.y,
                    new Vector4(tree.Char,tree.Moisture,tree.Temperature,tree.Fuel),
                    new Vector4(tree.Crown.x,tree.Crown.y,tree.Fragment ? 1 : standing ? 0 : -1,tree.BrokenBoughs));
            }
            for (int i = 0; i < distant.Count; ++i)
            {
                var tree = distant[i];
                if (Outside((Vector3)tree.Centre-eye,forward,cone)) continue;
                batches[tree.Variety+2*Conifer.Varieties].Push(tree.Centre, Quaternion.Euler(0,tree.Yaw,0), tree.Height,
                    new Vector4(0,.2f,288,1));
            }
            foreach (var group in batches) group.Flush();
            sprays.Flush();
        }

        sealed class GroveBatch
        {
            const int Capacity = 240;
            readonly Matrix4x4[] poses = new Matrix4x4[Capacity];
            readonly Vector4[] values = new Vector4[Capacity], cuts = new Vector4[Capacity];
            readonly Mesh mesh;
            RenderParams settings;
            int count;

            public GroveBatch(Material material, Mesh mesh)
            {
                this.mesh = mesh;
                settings = new RenderParams(material)
                {
                    shadowCastingMode=ShadowCastingMode.On, receiveShadows=true, lightProbeUsage=LightProbeUsage.Off,
                    reflectionProbeUsage=ReflectionProbeUsage.Off, motionVectorMode=MotionVectorGenerationMode.ForceNoMotion,
                    matProps=new MaterialPropertyBlock()
                };
            }

            public void Push(Vector3 centre, Quaternion orientation, float length, Vector4 state,Vector4 slice=default)
            {
                poses[count] = Matrix4x4.TRS(centre,orientation,Vector3.one*length);
                cuts[count]=slice;
                values[count++] = state;
                if (count==Capacity) Flush();
            }

            public void Flush()
            {
                if (count == 0) return;
                settings.matProps.SetVectorArray("_ESCanopy",values);
                settings.matProps.SetVectorArray("_ESCut",cuts);
                Graphics.RenderMeshInstanced(settings,mesh,0,poses,count);
                count=0;
            }
        }
    }
}
