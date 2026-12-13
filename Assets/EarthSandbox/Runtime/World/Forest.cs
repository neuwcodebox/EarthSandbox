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
        readonly List<Matrix4x4> planted = new List<Matrix4x4>();
        readonly List<GroveBatch> distant=new List<GroveBatch>();
        readonly Plane[] frustum=new Plane[6];
        readonly GroveBatch[] batches;
        readonly GroveBatch sprays,collars;
        readonly int firstAddition;
        public IReadOnlyList<Piece> Trees => stems;
        readonly Experiment world;
        readonly List<Plant> nursery=new List<Plant>();
        readonly Collider[] visitors=new Collider[32];
        public float Cover { get; private set; }
        public int Fringe { get; private set; }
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
            collars=new GroveBatch(library.Material,library.Collar);
            batches = new GroveBatch[library.Meshes.Length];
            for (int i = 0; i < batches.Length; ++i)
                batches[i] = new GroveBatch(library.Material, library.Meshes[i]);
            var b = world.Basin;
            var rng = Geography.Stream(unchecked((uint)b.Shape.Options.Seed * 1129u + 4397));
            const float spacing = 5.1f;
            for (float z0 = -Basin.Radius+2; z0 < Basin.Radius-1; z0 += spacing)
            for (float x0 = -Basin.Radius+3; x0 < Basin.Radius-1; x0 += spacing)
            {
                float x = x0 + rng.NextFloat(-2.07f,2.07f);
                float z = z0 + rng.NextFloat(-2.07f,2.07f);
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
            firstAddition=world.Pieces.Count;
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
                float chance=Density(point,shape.Phase,Cover)*Woodland(shape,plant.Root.y);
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
                    AddStem(tree);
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

        // A stand leaves litter after a tree falls. Use the original nursery
        // rather than the current locations of fallen trunks or crown fragments.
        internal void Litter(Texture2D map)
        {
            using var sites=new NativeList<float3>(nursery.Count,Allocator.TempJob);
            for (int i=0;i<nursery.Count;i++)
            {
                var plant=nursery[i];
                if (plant.Hidden || plant.Tree==null) continue;
                sites.AddNoResize(new float3(plant.Root.x,plant.Root.z,.61f+plant.Size.y*.166f));
            }
            new Scatter
            {
                Sites=sites.AsArray(),Side=map.width,Mask=map.GetPixelData<byte>(0)
            }.Run();
            map.Apply(true,false);
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Scatter : IJob
        {
            [ReadOnly] public NativeArray<float3> Sites;
            public NativeArray<byte> Mask;
            public int Side;

            public void Execute()
            {
                for (int i=0;i<Mask.Length;i++) Mask[i]=0;
                float scale=(float)Side/Basin.Span;
                for (int i=0;i<Sites.Length;i++)
                {
                    var site=Sites[i];
                    float2 p=(site.xy+Basin.Radius)*scale-.5f;
                    float r=site.z*scale;
                    int2 a=max(0,(int2)floor(p-r)),b=min(Side-1,(int2)ceil(p+r));
                    for (int y=a.y;y<=b.y;y++)
                    for (int x=a.x;x<=b.x;x++)
                    {
                        float coverage=saturate(1-distance(new float2(x,y),p)/r);
                        int k=y*Side+x;
                        Mask[k]=(byte)max((int)Mask[k],(int)(coverage*255));
                    }
                }
            }
        }

        void RefreshFringe()
        {
            var shape=world.Basin.Shape;
            shape.Options.TreeCover=Cover;
            distant.Clear();
            Fringe=0;
            if (Cover<=0) return;
            using var buffer=new NativeArray<Stand>(Rim.Samples*Rim.Samples,Allocator.TempJob);
            new Rim { Shape=shape, Items=buffer }.Schedule(buffer.Length,128).Complete();
            // The non-interactive rim never moves between cover changes. Store
            // its poses and shader data once in spatially coherent draw calls.
            const int width=56;
            var groups=new GroveBatch[Conifer.Varieties];
            for (int top=0;top<Rim.Samples;top+=width)
            for (int left=0;left<Rim.Samples;left+=width)
            {
                System.Array.Clear(groups,0,groups.Length);
                int end=min(top+width,Rim.Samples),right=min(left+width,Rim.Samples);
                for (int z=top;z<end;z++)
                for (int x=left;x<right;x++)
                {
                    var item=buffer[x+Rim.Samples*z];
                    if (item.Height<=0) continue;
                    ref var group=ref groups[item.Variety];
                    if (group==null || group.Full)
                    {
                        group=new GroveBatch(batches[item.Variety+2*Conifer.Varieties]);
                        distant.Add(group);
                    }
                    group.Plant(item);
                    Fringe++;
                }
            }
            foreach (var group in distant) group.Seal();
        }

        // Only the rigid transform is immutable while a tree remains rooted.
        // Health, broken limbs and wind still come from the current world.
        void AddStem(Piece tree)
        {
            stems.Add(tree);
            planted.Add(Matrix4x4.TRS(tree.Origin,tree.Basis,Vector3.one*tree.InitialSize.y));
        }

        public void Register(Piece fragment)
        {
            if (!fragment.Bough && fragment.Crown.y<=fragment.Crown.x) return;
            AddStem(fragment);
            if (Focal==null || Focal.Removed) Focal=fragment;
        }

        static float Woodland(Geography shape,float elevation)
        {
            if (shape.Form==Landform.Mesa) return .32f;
            if (shape.Form==Landform.Inlets) return 1-smoothstep(52,79,elevation);
            return 1;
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
            public const int Samples = 254;
            public Geography Shape;
            [WriteOnly] public NativeArray<Stand> Items;
            public void Execute(int index)
            {
                var r = Geography.Stream(unchecked((uint)(index+Shape.Options.Seed*121)));
                float2 p = (new float2(index%Samples,index/Samples)-Samples*.5f)*5.4f + r.NextFloat2(-2.6f,2.6f);
                float distance = cmax(abs(p));
                if (distance < Basin.Radius || p.y < -Basin.Radius || r.NextFloat() >
                    Density(p,Shape.Phase,Shape.Options.TreeCover)*(1-smoothstep(95,289,distance-Basin.Radius))) return;
                float h = Shape.Elevation(p);
                if (h < 1 || h > 165 || r.NextFloat()>Woodland(Shape,h)) return;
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

        void Collar(Piece tree,Vector3 eye)
        {
            if (tree.Support!=Fixing.Rooted || tree.Removed) return;
            var p=tree.Origin-tree.Basis*(tree.TextureOffset+Vector3.up*(tree.InitialSize.y*.5f-.27f));
            float distance=(p-eye).sqrMagnitude;
            if (distance>=34*34) return;
            if (tree.Kind==PieceKind.Stump && tree.Size.y<.32f) return;
            var source=world.Pieces[tree.GrainId].Origin;
            var pattern=new Vector4(source.x,source.z,0,1+tree.HeatHeight);
            float scale=tree.InitialSize.x;
            float remaining=tree.Kind==PieceKind.Stump ? saturate((tree.Size.y-.27f)/(scale*2.18f)) : 1;
            scale*=remaining*(1-smoothstep(25,34,sqrt(distance)));
            if (scale<.012f) return;
            collars.Push(p,tree.Basis,scale,new Vector4(tree.Char,tree.Moisture,tree.Temperature,tree.Fuel),default,pattern);
        }

        public void Draw(Camera camera,bool terrainOnly=false)
        {
            Vector3 eye = camera.transform.position, forward = camera.transform.forward;
            float half = tan(radians(camera.fieldOfView)*.5f);
            float cone = 1/(1+half*half*(1+camera.aspect*camera.aspect));
            for (int i = 0; i < stems.Count; ++i)
            {
                var tree = stems[i];
                if (tree.Removed) continue;
                bool standing = tree.Support == Fixing.Rooted;
                if (terrainOnly && standing) continue;
                Vector3 p = standing ? tree.Origin : tree.DrawPosition(world.Motion.Back);
                Vector3 d = p - eye;
                if (Outside(d,forward,cone)) continue;
                float range=d.sqrMagnitude;
                int lod=range<61*61 ? 0 : range<166*166 ? 1 : 2;
                Vector3 origin=tree.Origin;
                // Children and detached sprays keep the parent tree's variations.
                if (tree.GrainId!=tree.Id) origin=world.Pieces[tree.GrainId].Origin;
                else if (tree.Bough && tree.ParentId>=0) origin=world.Pieces[tree.ParentId].Origin;
                if (standing && range<39*39 && !tree.Fragment) Collar(tree,eye);
                var pattern=new Vector4(origin.x,origin.z,0,-tree.HeatHeight);
                var r = standing ? tree.Basis : tree.DrawRotation(world.Motion.Back);
                if (tree.Bough)
                {
                    if (lod<2)
                        sprays.Push(p,r,tree.Size.y,new Vector4(tree.Char,tree.Moisture,tree.Temperature,tree.Fuel),
                            new Vector4(0,1,1,0),pattern);
                    continue;
                }
                if (tree.Fragment) p-=r*tree.TextureOffset;
                var heat=new Vector4(tree.Char,tree.Moisture,tree.Temperature,tree.Fuel);
                var cut=new Vector4(tree.Crown.x,tree.Crown.y,tree.Fragment ? 1 : standing ? 0 : -1,tree.BrokenBoughs);
                int index=tree.Variant+lod*Conifer.Varieties;
                var pose=standing && !tree.Fragment ? planted[i] : Matrix4x4.TRS(p,r,Vector3.one*tree.InitialSize.y);
                if (lod==0 && range>55*55 || lod==1 && range>152*152)
                {
                    float blend=lod==0 ? (61-sqrt(range))/6 : (166-sqrt(range))/14;
                    pattern.z=-clamp(blend,.00001f,.99999f);
                    batches[index+Conifer.Varieties].Push(pose,heat,cut,pattern);
                    pattern.z=-pattern.z;
                }
                batches[index].Push(pose,heat,cut,pattern);
            }
            GeometryUtility.CalculateFrustumPlanes(camera,frustum);
            if (!terrainOnly) foreach (var group in distant) group.DrawRim(frustum);
            // Short stumps have no crown and therefore aren't in the list of stems.
            for (int i=firstAddition;i<world.Pieces.Count;i++)
            {
                var p=world.Pieces[i];
                if (p.Kind==PieceKind.Stump) Collar(p,eye);
            }
            collars.Flush();
            foreach (var group in batches) group.Flush();
            sprays.Flush();
        }

        sealed class GroveBatch
        {
            const int Capacity = 240;
            static readonly int Canopy=Shader.PropertyToID("_ESCanopy");
            static readonly int Cut=Shader.PropertyToID("_ESCut");
            static readonly int StandId=Shader.PropertyToID("_ESStand");
            readonly Matrix4x4[] poses = new Matrix4x4[Capacity];
            readonly Vector4[] values = new Vector4[Capacity], cuts = new Vector4[Capacity];
            readonly Vector4[] patterns = new Vector4[Capacity];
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

            public GroveBatch(GroveBatch source) : this(source.settings.material,source.mesh) { }

            public bool Full => count==Capacity;

            public void Plant(in Stand tree)
            {
                var p=tree.Centre;
                if (count==0) settings.worldBounds=new Bounds(p,Vector3.zero);
                else
                {
                    var bounds=settings.worldBounds;
                    bounds.Encapsulate(p);
                    settings.worldBounds=bounds;
                }
                poses[count]=Matrix4x4.TRS(p,Quaternion.Euler(0,tree.Yaw,0),Vector3.one*tree.Height);
                patterns[count]=new Vector4(p.x,p.z,0,0);
                values[count++]=new Vector4(0,.2f,288,1);
            }

            public void Seal()
            {
                // Include crowns, wind and near-edge shadow casters.
                var bounds=settings.worldBounds;
                bounds.Expand(98);
                settings.worldBounds=bounds;
                Apply();
            }

            public void DrawRim(Plane[] planes)
            {
                if (GeometryUtility.TestPlanesAABB(planes,settings.worldBounds))
                    Graphics.RenderMeshInstanced(settings,mesh,0,poses,count);
            }

            public void Push(Vector3 centre, Quaternion orientation, float length, Vector4 state,Vector4 slice,Vector4 pattern)
            {
                Push(Matrix4x4.TRS(centre,orientation,Vector3.one*length),state,slice,pattern);
            }

            public void Push(in Matrix4x4 pose,Vector4 state,Vector4 slice,Vector4 pattern)
            {
                poses[count]=pose;
                patterns[count]=pattern;
                cuts[count]=slice;
                values[count++] = state;
                if (count==Capacity) Flush();
            }

            void Apply()
            {
                settings.matProps.SetVectorArray(Canopy,values);
                settings.matProps.SetVectorArray(Cut,cuts);
                settings.matProps.SetVectorArray(StandId,patterns);
            }

            public void Flush()
            {
                if (count==0) return;
                Apply();
                Graphics.RenderMeshInstanced(settings,mesh,0,poses,count);
                count=0;
            }
        }
    }
}
