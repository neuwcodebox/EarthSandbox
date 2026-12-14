using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace EarthSandbox
{
    /// <summary>Wind strains the root plate and trunk separately. Mobile crowns use
    /// compliant branch contacts before the rigid wood reaches the ground.</summary>
    public sealed class TreeLoads : System.IDisposable
    {
        const int Batches=12;
        readonly Experiment world;
        readonly List<Piece> holes=new List<Piece>();
        long lastGust=-500;

        public TreeLoads(Experiment world) => this.world=world;

        public void Detach(Piece tree)
        {
            tree.Uprooted=true;
            RootPlate.Attach(tree,world.Shapes);
            // Supports can detach several roots during a terrain publication.
            // Excavate on the next publication, not while iterating the dirty regions.
            holes.Add(tree);
        }

        public void Step()
        {
            var air=world.Weather;
            bool flood=world.Sea.Slots(world.Seconds)>0;
            if (flood || air.State.Background.sqrMagnitude>14*14 || air.State.GustTime>0 || air.State.TwisterTime>0)
                lastGust=world.Tick;
            if (world.Tick-lastGust<180)
            {
                var stand=world.Forest.Trees;
                int released=0;
                for (int i=(int)(world.Tick%Batches);i<stand.Count;i+=Batches)
                {
                    var tree=stand[i];
                    if (tree.Removed || tree.Support!=Fixing.Rooted || tree.Kind!=PieceKind.Tree) continue;
                    var wind=air.WindAt(tree.Origin);
                    if (flood)
                    {
                        var cell=world.Basin.Water.Cells[Basin.Cell(tree.Origin.x,tree.Origin.z)];
                        if (cell.Depth>.22f)
                            wind+=new Vector3(cell.X,0,cell.Z)*(14*Mathf.Clamp01((cell.Depth-.22f)/1.8f)/cell.Depth);
                    }
                    float speed=wind.magnitude;
                    float wet=air.At(tree.Origin).z;
                    float leverage=tree.Size.y/(tree.Size.x+.01f);
                    float load=speed*speed*leverage/39000;
                    float stem=(1.18f-.88f*tree.Char-.55f*tree.Damage)*(.91f+.028f*tree.Variant);
                    float roots=(1.2f-.51f*wet)*(.47f+.53f*tree.SupportedFraction);
                    float stress=load/Mathf.Max(.15f,Mathf.Min(stem,roots));
                    tree.WindLoad=Mathf.Max(0,tree.WindLoad+Mathf.Clamp(stress-.95f,-.95f,2.75f)*
                        (Batches*SimulationClock.StepSeconds));
                    if (tree.WindLoad<1 || released>=(world.Dynamics.Load>420 ? 1 : 2)) continue;
                    Vector3 drive=wind.normalized*Mathf.Min(3.7f,speed*.073f);
                    var basePoint=tree.Origin-tree.Node.up*(tree.Size.y*.5f);
                    Vector3 point=basePoint+tree.Node.up*Mathf.Max(.77f,tree.Size.y*(.09f+.037f*tree.Variant));
                    if (stem<roots)
                    {
                        float energy=tree.Mass*9.81f;
                        if (!world.Fracture.Split(tree,point,tree.Node.up-drive*.14f,drive,energy)) continue;
                    }
                    else
                    {
                        var rate=Vector3.Cross(Vector3.up,drive)*(.73f/tree.Size.y);
                        world.Dynamics.Release(tree,drive*.29f,rate);
                    }
                    released++;
                }
            }
            foreach (var tree in holes)
            {
                Vector3 root=tree.Origin-tree.Basis*Vector3.up*(.5f*tree.Size.y);
                float span=RootPlate.Radius(tree);
                if (world.Basin.Height(root.x,root.z)>root.y-.11f)
                    world.Terrain.Stroke(root,null,span*1.28f,-.64f*span);
                world.Events.Add(Occurrence.Break,root,Vector3.up*3.4f,span,tree.Mass*8.73f,tree.Id,Vector3.up);
            }
            holes.Clear();
        }

        // Drag at the crown centre cannot oppose twisting around the trunk.
        // Apply implicit drag to that component only, after branch/contact
        // impulses. Leave the transverse motion that topples the tree intact.
        internal static void ResistSpin(Piece tree)
        {
            var body=tree.Body;
            Vector3 omega=body.angularVelocity;
            if (omega.sqrMagnitude<.01f) return;
            Vector3 axis=tree.Node.up;
            float spin=Vector3.Dot(omega,axis);
            if (Mathf.Abs(spin)<.08f) return;
            float drag=(tree.InWater ? 6f : 1.35f)+.68f*Mathf.Abs(spin);
            float limit=Mathf.Clamp(34/tree.Size.y,2.4f,6);
            float next=Mathf.Clamp(spin/(1+SimulationClock.StepSeconds*drag),-limit,limit);
            body.angularVelocity=omega+axis*(next-spin);
        }

        // Gather each moving pose once. The resultant force and torque are
        // applied to the original rigid body before the same PhysX step.
        struct Crown
        {
            public int Id,Lost;
            public Vector3 Centre,Pivot,Velocity,Omega,Force,Torque;
            public Quaternion Rotation;
            public Vector2 Range;
            public float Height,Mass,Factor,Area;
            public bool Wet;
            public Vector3 At(Vector3 p) => Velocity+Vector3.Cross(Omega,p-Pivot);
            public void Push(Vector3 force,Vector3 point)
            {
                Force+=force;
                Torque+=Vector3.Cross(point-Pivot,force);
            }
        }

        struct Tip
        {
            public int Id;
            public Vector3 Contact,Normal,Base,Axis,Velocity;
            public float Length,Sink,Speed;
        }

        NativeList<Crown> crowns=new NativeList<Crown>(128,Allocator.Persistent);
        NativeList<Tip> severed=new NativeList<Tip>(8,Allocator.Persistent);

        public void Dispose()
        {
            if (crowns.IsCreated) crowns.Dispose();
            if (severed.IsCreated) severed.Dispose();
        }

        internal void DragAll(List<Piece> moving)
        {
            crowns.Clear();
            severed.Clear();
            for (int i=0;i<moving.Count;i++)
            {
                var tree=moving[i];
                if (tree.Removed || tree.Kind!=PieceKind.Tree || tree.Dormant || tree.Fuel<=0) continue;
                var rotation=tree.Rotation;
                var body=tree.Body;
                float factor=Mathf.Min(Mathf.Clamp01(tree.Fuel*2),1-.89f*Mathf.SmoothStep(0,1,tree.Char));
                crowns.Add(new Crown {
                    Id=tree.Id,Lost=tree.BrokenBoughs,Height=tree.InitialSize.y,
                    Centre=tree.Position-rotation*tree.TextureOffset,Rotation=rotation,
                    Range=tree.Crown,Pivot=body.worldCenterOfMass,
                    Velocity=body.linearVelocity,Omega=body.angularVelocity,
                    Mass=tree.Mass,Area=tree.Size.y*tree.Size.y*.105f*factor,Factor=factor,Wet=tree.InWater
                });
            }
            if (crowns.Length==0) return;
            var basin=world.Basin;
            // Large releases of trunks already provide moving collision
            // bodies. Send small branch failures to the litter stream early.
            bool crowded=world.Dynamics.Load>=112;
            new Sway {
                Crowns=crowns.AsArray(),Severed=severed,Crowded=crowded,
                Ground=basin.Ground,Bed=basin.Water.Bed,Cells=basin.Water.Cells,
                Air=world.Weather.Air,Flow=world.Weather.WaterWind,Wind=world.Weather.State.Background
            }.Run();
            for (int i=0;i<crowns.Length;i++)
            {
                var c=crowns[i];
                var tree=world.Pieces[c.Id];
                tree.BrokenBoughs=c.Lost;
                tree.Body.AddForce(c.Force);
                tree.Body.AddTorque(c.Torque);
            }
            for (int i=0;i<severed.Length;i++) Scatter(severed[i],crowded);
        }

        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict)]
        struct Sway : IJob
        {
            [ReadOnly] public NativeArray<float> Ground,Bed;
            [ReadOnly] public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float4> Air,Flow;
            public Vector2 Wind;
            public NativeArray<Crown> Crowns;
            public NativeList<Tip> Severed;
            public bool Crowded;

            public void Execute()
            {
                for (int i=0;i<Crowns.Length;i++)
                {
                    var tree=Crowns[i];
                    var up=tree.Rotation*Vector3.up;
                    Vector3 leaf=tree.Centre+up*(tree.Height*(tree.Range.y+tree.Range.x-1)*.36f);
                    var wind=Weather.WindAt(leaf,Air,Flow,Wind)-tree.At(leaf);
                    tree.Push(Vector3.ClampMagnitude(wind*(wind.magnitude*.32f*tree.Area),tree.Mass*5),leaf);
                    // Burnt sprays no longer prop up a fallen stem.
                    if (tree.Factor>=.19f && up.y<=.84f && tree.Lost!=255) Contact(ref tree,up);
                    Crowns[i]=tree;
                }
            }

            void Contact(ref Crown tree,Vector3 up)
            {
                for (int k=0;k<8;k++)
                {
                    if ((tree.Lost&(1<<k))!=0) continue;
                    float level=k>=4 ? .69f : .385f;
                    if (level<tree.Range.x || level>tree.Range.y) continue;
                    Vector3 axis=(k&3) switch { 0=>Vector3.right,1=>Vector3.forward,2=>Vector3.left,_=>Vector3.back };
                    Vector3 origin=tree.Centre+up*(tree.Height*(level-.5f));
                    Vector3 dir=tree.Rotation*axis;
                    float length=tree.Height*(k>=4 ? .072f : .108f)*Mathf.Sqrt(tree.Factor);
                    Vector3 tip=origin+dir*length;
                    if (!Basin.Contains(tip.x,tip.z)) continue;
                    float y=Basin.TerrainAt(Ground,tip.x,tip.z);
                    float sink=y-tip.y+.12f;
                    if (sink<=0)
                    {
                        if (Crowded && !tree.Wet && Cells[Basin.Cell(tip.x,tip.z)].Depth<=Basin.Film) continue;
                        var liquid=Basin.ReadColumn(Ground,Bed,Cells,tip);
                        if (liquid.Depth>.1f && tip.y<liquid.Level)
                            tree.Push(Vector3.ClampMagnitude((liquid.Current-tree.At(tip))*.25f,2)*tree.Mass,tip);
                        continue;
                    }
                    var v=tree.At(tip);
                    var n=Basin.NormalAt(Ground,tip.x,tip.z);
                    float speed=-Vector3.Dot(v,n);
                    tree.Push(n*(Mathf.Clamp(sink*31+speed*4.21f,0,28)*tree.Mass),tip);
                    if (speed<2 && sink<length*.36f || speed+sink*2<2.3f*tree.Factor) continue;
                    if (!Crowded && Severed.Length>=5) continue;
                    tree.Lost|=1<<k;
                    if (Crowded && Severed.Length>=6) continue;
                    Severed.Add(new Tip { Id=tree.Id,Contact=new Vector3(tip.x,y,tip.z),Normal=n,
                        Base=origin,Axis=dir,Length=length,Sink=sink,Speed=speed,Velocity=v });
                }
            }
        }

        void Scatter(Tip tip,bool litter)
        {
            var tree=world.Pieces[tip.Id];
            float diameter=Mathf.Clamp(tree.InitialSize.x*.16f,.03f,.12f);
            float length=tip.Length;
            float mass=310*diameter*diameter*length;
            if (!litter)
            {
                var body=tree.Body;
                var pos=tip.Base+tip.Axis*(length*.57f)+tip.Normal*Mathf.Max(0,tip.Sink+.035f);
                var orientation=Quaternion.FromToRotation(Vector3.up,tip.Axis);
                var branch=world.Dynamics.Spawn(PieceKind.Log,pos,new Vector3(diameter,length*.84f,diameter),
                    orientation,body.GetPointVelocity(pos)+tip.Normal*Mathf.Max(0,tip.Speed*.39f),body.angularVelocity,tree.Variant);
                branch.ParentId=tree.Id;
                branch.Bough=true;
                branch.Moisture=tree.Moisture;
                branch.Temperature=tree.Temperature;
                branch.Char=tree.Char;
                branch.Fuel=tree.Fuel;
                world.Forest.Register(branch);
                world.Pieces.Redraw(branch);
                mass=branch.Mass;
            }
            world.Events.Add(Occurrence.Break,tip.Contact,tip.Velocity,length*.27f,
                mass*(tip.Speed*tip.Speed+4),tree.Id,tip.Normal);
        }
    }
}
