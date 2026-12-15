using System;
using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    public enum PieceKind { Rock, Shingle, Clod, Log, Post, Beam, Board, Tree, Stump, Concrete, Metal, Glass, Ice }
    public enum Finishing { Natural, DarkWood, Siding, Door, Deck, Steel, Seam, Window, Cement, Stove }
    public enum Fixing { Free, Resting, Rooted, Fixed, Supported }

    /// <summary>Persistent identity and material state outlive the switch from attached to mobile.</summary>
    public sealed partial class Piece
    {
        public readonly int Id, Variant;
        public readonly PieceKind Kind;
        public Vector3 Size { get; private set; }
        public readonly ShapeLibrary.Shape Shape;
        public readonly Transform Node;
        public readonly MeshRenderer Renderer;
        public readonly Collider Collider;
        public float Volume { get; private set; }
        public float OriginalVolume { get; }
        readonly float density;
        public Finishing Finish;
        // A folded roof sheet and hollow steel sections do not fill their outer box.
        public float Density => Finish==Finishing.Seam ? 128 : (Finish==Finishing.Steel || Finish==Finishing.Stove) ? 1380 : density;
        public Vector3 Origin { get; private set; }

        // The stand caches its transform. Its rooting point, unlike a
        // structural support's reference pose, follows permanent bed slip.
        internal float RootLift,RootTarget;
        internal void LiftBase(float shift)
        {
            if (Support==Fixing.Rooted)
            {
                Origin+=Vector3.up*shift;
                Node.position=Origin;
            }
            else Node.position+=Vector3.up*shift;
        }
        public bool Removed { get; internal set; }
        public readonly bool Fragment;
        public int ParentId=-1;
        public int GrainId;
        public Vector3 TextureOffset, InitialSize;
        internal Vector4 Formation;
        public Vector2 Crown;
        public int Splits;
        public bool Uprooted, Bough;
        public int BrokenBoughs;
        public float WindLoad;
        internal GameObject Roots;
        public readonly Quaternion Basis;
        public int Left = -1, Right = -1;
        public HingeJoint Crease;
        public Rigidbody Body { get; internal set; }
        public Fixing Support;
        public HeatState Heat=new HeatState(288,.12f);
        public float Temperature { get=>Heat.Temperature; set=>Heat.Temperature=value; }
        public float Moisture { get=>Heat.Moisture; set=>Heat.Moisture=value; }
        public float Char { get=>Heat.Char; set=>Heat.Char=value; }
        public float Fuel { get=>Heat.Fuel; set=>Heat.Fuel=value; }
        public float Damage;
        // The primary fissure stays in the original pane's material coordinates.
        public Vector3 PaneCrack { get; internal set; }
        internal bool Heated;
        internal float Flux,Steam,Latent;
        internal Vector3 ContactLocal;
        internal float HeatReach;
        internal Vector4 HotArea;
        internal float HeatHeight => Mathf.Clamp01(.5f+HotArea.y/InitialSize.y);
        public Vector3 HotFace => Support==Fixing.Rooted ? Origin+Basis*Vector3.Scale(ContactLocal,Size)
            : Node.TransformPoint(ContactLocal);
        public float SupportedFraction = 1;
        public float Submerged, LastImpact, Deflection;

        // Record the two most informative waterlines in the material's frame:
        // the largest immersed section and the most recent contact. Both rotate
        // with the piece, including when that section later splits.
        public struct Stain
        {
            public Vector4 Recent,Deepest,State; // contact times, peak fraction, dry moisture
        }
        public Stain Damp;

        internal void WetAt(float level,float fraction,long tick)
        {
            if (Kind==PieceKind.Ice) return;
            float now=tick*SimulationClock.StepSeconds;
            float amount=Mathf.Clamp01(fraction);
            var state=Damp.State;
            bool first=state.x<=0 || now-state.x>32;
            if (first) state.w=Moisture;
            float moisture=Mathf.Clamp01(.14f+.91f*Mathf.Sqrt(amount));
            Moisture=Mathf.Max(Moisture,moisture);
            // Let the shader draw the exact moving intersection every frame.
            // Refresh the trail only at meaningful changes or while it ages.
            if (!first && now-state.x<.095f && amount<state.z+.045f) return;
            var up=Quaternion.Inverse(Rotation)*Vector3.up;
            float offset=level-Position.y;
            if (amount>.985f) offset=Size.magnitude*.6f;
            var line=new Vector4(-up.x,-up.y,-up.z,offset+Vector3.Dot(up,TextureOffset));
            Damp.Recent=line;
            state.x=now;
            if (first || amount>state.z || now-state.y>=30)
            {
                Damp.Deepest=line;
                state.y=now;
                state.z=amount;
            }
            Damp.State=state;
        }
        public float ContactTime = -100;
        internal Vector3 LastContact;
        internal int LastTarget = -1;
        public bool InWater;
        public long LastEntry = -60, BrokenAt = -60;
        public float StrainRate;
        public bool LeftBroken, RightBroken;
        public float Mass => Volume * Density;
        public Vector3 Position => Node.position;
        public Quaternion Rotation => Node.rotation;
        public bool Wood => Kind >= PieceKind.Log && Kind <= PieceKind.Stump;
        public bool Attached => !Removed && Support!=Fixing.Free;
        // The live world never converts a rigid body back to an anchored shape.
        public bool Mobile => !Removed && Body is not null;
        internal byte RestTicks;
        internal bool CoarseContact,SampledFluid,GroupedFluid,Dormant,Reduced,PaintQueued;
        internal float WetReference,RestVolume;
        internal long LoadStep=-1;
        internal int LoadSlot;

        internal Piece(int id, PieceKind kind, int variant, Vector3 position, Quaternion rotation,
            Vector3 size, Fixing support, ShapeLibrary shapes, Transform parent,ShapeLibrary.Shape geometry)
        {
            Id = id;
            Kind = kind;
            Variant = variant;
            Size = size;
            Support = support;
            Origin = position;
            Basis = rotation;
            GrainId=id;
            InitialSize=size;
            if (kind==PieceKind.Rock || kind==PieceKind.Shingle)
                Formation=new Vector4(position.x,position.y,position.z,rotation.eulerAngles.y*Mathf.Deg2Rad);
            if (kind==PieceKind.Tree)
            {
                Crown=new Vector2(0,1);
                Formation=new Vector4(position.x,position.y,position.z,1);
            }
            if (kind==PieceKind.Board || kind==PieceKind.Beam || kind==PieceKind.Metal) Formation=size;
            Shape = geometry ?? shapes.For(kind, variant);
            Fragment=geometry!=null;
            density = kind switch
            {
                PieceKind.Clod => 1550, PieceKind.Glass => 2480, PieceKind.Concrete => 2290,
                PieceKind.Metal => 7800, PieceKind.Ice => 916, _ => Wood ? 600 : 2630
            };
            OriginalVolume = Volume = Shape.Fill * size.x * size.y * size.z;

            GameObject go;
            if (kind==PieceKind.Tree && !Fragment)
            {
                go = new GameObject("Trunk");
                go.transform.SetParent(parent, false);
            }
            else
            {
                go = Landscape.Attach(parent, Shape.Mesh, kind==PieceKind.Glass ? shapes.Glass : shapes.Material);
                Renderer = go.GetComponent<MeshRenderer>();
            }
            Node = go.transform;
            Node.SetPositionAndRotation(position, rotation);
            Node.localScale = size;
            // A long snapped trunk can use the same stem contact as a standing
            // tree. Keep short pieces and stumps on their cut convex hulls.
            if (kind==PieceKind.Tree && (!Fragment || Shape.SnappedStem && size.y>8*Mathf.Max(size.x,size.z)))
            {
                var capsule = go.AddComponent<CapsuleCollider>();
                capsule.radius = .46f;
                capsule.height = 1;
                Collider = capsule;
            }
            else if (Fragment || kind == PieceKind.Ice || kind == PieceKind.Rock || kind == PieceKind.Shingle || kind == PieceKind.Clod
                || kind == PieceKind.Post || kind == PieceKind.Log || kind == PieceKind.Stump)
            {
                var mesh = go.AddComponent<MeshCollider>();
                mesh.convex = true;
                if (!Fragment && (kind==PieceKind.Rock || kind==PieceKind.Shingle) && size.sqrMagnitude>1.04f)
                {
                    // Assign only after the collider has taken the original mesh.
                    go.GetComponent<MeshFilter>().sharedMesh=shapes.Relief(Shape,size);
                }
                Collider = mesh;
            }
            else Collider = go.AddComponent<BoxCollider>();
        }

        // The unmelted core retains its convex shape and orientation. Keep the
        // physical mesh, inertial mass and sampled displacement in the same units.
        internal void Shrink(float volume)
        {
            if (volume<=0 || volume>=Volume) return;
            float scale=Mathf.Pow(1-volume/Volume,1f/3);
            Volume-=volume;
            Size*=scale;
            if (HotArea.w>0)
            {
                Vector3 spot=Vector3.LerpUnclamped(TextureOffset,HotArea,scale);
                HotArea=new Vector4(spot.x,spot.y,spot.z,HotArea.w);
            }
            Node.localScale=Size;
            if (!Body) return;
            Body.mass=Mathf.Max(.005f,Mass);
            Body.centerOfMass=Vector3.Scale(Shape.Centroid,Size);
            Body.ResetInertiaTensor();
            Body.WakeUp();
        }

        static readonly int AnchoredProp=Shader.PropertyToID("_ESAnchored");
        static readonly int RecentProp=Shader.PropertyToID("_ESRecent");
        static readonly int DeepestProp=Shader.PropertyToID("_ESDeepest");
        static readonly int DippedProp=Shader.PropertyToID("_ESDipped");
        static readonly int FormationProp=Shader.PropertyToID("_ESFormation");
        static readonly int CrackProp=Shader.PropertyToID("_ESCrack");
        static readonly int FinishProp=Shader.PropertyToID("_ESFinish");
        static readonly int SizeProp=Shader.PropertyToID("_ESSize");
        static readonly int HotSpotProp=Shader.PropertyToID("_ESHotSpot");
        static readonly int LocalProp=Shader.PropertyToID("_ESLocal");
        static readonly int DetailProp=Shader.PropertyToID("_ESDetail");
        static readonly int HotAreaProp=Shader.PropertyToID("_ESHotArea");
        Vector4 paintedHeat,paintedArea;
        Vector3 paintedContact;
        internal bool HeatChanged =>
            Renderer && (Mathf.Abs(paintedHeat.x-Moisture)>.009f ||
                Mathf.Abs(paintedHeat.y-Char)>.007f || Mathf.Abs(paintedHeat.z-Heat.Flame)>.025f ||
                Mathf.Abs(paintedHeat.w-Temperature)>8 ||
                Temperature>480 && ((ContactLocal-paintedContact).sqrMagnitude>.001f ||
                    (paintedArea-HotArea).sqrMagnitude>.0144f));

        public void Paint(MaterialPropertyBlock block)
        {
            if (!Renderer) return;
            paintedHeat=new Vector4(Moisture,Char,Heat.Flame,Temperature);
            paintedContact=ContactLocal;
            paintedArea=HotArea;
            int finish = Kind switch
            {
                PieceKind.Log or PieceKind.Post or PieceKind.Stump or PieceKind.Tree => 1,
                PieceKind.Beam or PieceKind.Board => 2, PieceKind.Metal => 3, PieceKind.Glass => 4,
                PieceKind.Concrete => 5, PieceKind.Ice => 6, PieceKind.Clod => 7, _ => 0
            };
            block.SetFloat(AnchoredProp,Attached ? 1 : 0);
            block.SetVector(RecentProp,Damp.Recent);
            block.SetVector(DeepestProp,Damp.Deepest);
            block.SetVector(DippedProp,Damp.State);
            if (finish<=3) block.SetVector(FormationProp,Formation);
            if (finish==4) block.SetVector(CrackProp,PaneCrack);
            block.SetVector(FinishProp, new Vector4(finish, (GrainId * .618034f) % 1, Moisture, Char));
            block.SetVector(SizeProp, new Vector4(Size.x, Size.y, Size.z, Temperature));
            var hot=Vector3.Scale(ContactLocal,Size)+TextureOffset;
            block.SetVector(HotSpotProp,new Vector4(hot.x,hot.y,hot.z,Heat.Flame));
            block.SetVector(HotAreaProp,HotArea);
            block.SetVector(LocalProp,new Vector4(TextureOffset.x,TextureOffset.y,TextureOffset.z,InitialSize.y));
            block.SetVector(DetailProp,new Vector4((int)Finish,Variant,Damage,InitialSize.x));
            Renderer.SetPropertyBlock(block);
        }
    }

    public sealed class PieceStore : IDisposable
    {
        readonly Experiment world;
        readonly ShapeLibrary shapes;
        readonly Transform root;
        readonly Dictionary<Collider, Piece> lookup = new Dictionary<Collider, Piece>();
        readonly List<Piece> parts = new List<Piece>();
        internal readonly Anchors Anchors;
        readonly HashSet<Mesh> owned=new HashSet<Mesh>();
        readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        public IReadOnlyList<Piece> All => parts;
        public int Count => parts.Count;
        public Piece this[int id] => id >= 0 && id < parts.Count ? parts[id] : null;
        public Piece Find(Collider c) => c && lookup.TryGetValue(c, out var piece) && !piece.Removed ? piece : null;
        public Piece Headstone { get; internal set; }
        public Piece LastAdded => parts.Count==0 ? null : parts[parts.Count-1];
        public Piece PierEnd { get; internal set; }

        public PieceStore(Experiment world, ShapeLibrary library)
        {
            this.world=world;
            shapes = library;
            Anchors=new Anchors(this);
            root = world.Root.transform;
        }

        public Piece Add(PieceKind kind, Vector3 position, Vector3 size, Quaternion rotation,
            Fixing fixing, int variant = 0, int left = -1, int right = -1, ShapeLibrary.Shape geometry=null)
        {
            if (geometry!=null) owned.Add(geometry.Mesh);
            var piece = new Piece(parts.Count, kind, variant, position, rotation, size, fixing, shapes, root, geometry)
            {
                Left = left, Right = right, Temperature=world.Weather.Ambient(position)
            };
            parts.Add(piece);
            lookup.Add(piece.Collider, piece);
            piece.Paint(block);
            return piece;
        }

        // Physics can run several steps between two renders. Wetting, heat,
        // breakage and support changes only need one property upload per piece.
        readonly List<Piece> repaint=new List<Piece>();
        public void Redraw(Piece piece)
        {
            if (piece.PaintQueued || piece.Removed || piece.Renderer is null) return;
            piece.PaintQueued=true;
            repaint.Add(piece);
        }

        internal void PaintChanges()
        {
            foreach (var p in repaint)
            {
                p.PaintQueued=false;
                if (!p.Removed) p.Paint(block);
            }
            repaint.Clear();
        }

        public void Dispose()
        {
            foreach (var mesh in owned) if (mesh) ShapeLibrary.Recycle(mesh);
            owned.Clear();
            Anchors.Dispose();
        }
    }
}
