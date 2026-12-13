using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    /// <summary>Wind strains the root plate and trunk separately. Mobile crowns use
    /// compliant branch contacts before the rigid wood reaches the ground.</summary>
    public sealed class TreeLoads
    {
        const int Batches=12;
        readonly Experiment world;
        readonly List<Piece> holes=new List<Piece>();
        long lastGust=-500;
        int scattered;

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
            scattered=0;
            var air=world.Weather;
            if (air.State.Background.sqrMagnitude>14*14 || air.State.GustTime>0)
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
                    float speed=wind.magnitude;
                    float wet=air.At(tree.Origin).z;
                    float leverage=tree.Size.y/(tree.Size.x+.01f);
                    float load=speed*speed*leverage/39000;
                    float stem=(1.18f-.88f*tree.Char-.55f*tree.Damage)*(.91f+.028f*tree.Variant);
                    float roots=(1.2f-.51f*wet)*(.47f+.53f*tree.SupportedFraction);
                    float stress=load/Mathf.Max(.15f,Mathf.Min(stem,roots));
                    tree.WindLoad=Mathf.Max(0,tree.WindLoad+Mathf.Clamp(stress-.95f,-.95f,2.75f)*
                        (Batches*SimulationClock.StepSeconds));
                    if (tree.WindLoad<1 || released>=2) continue;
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

        public void Drag(Piece tree)
        {
            float h=tree.InitialSize.y;
            var rotation=tree.Rotation;
            Vector3 up=rotation*Vector3.up;
            Vector3 centre=tree.Position-rotation*tree.TextureOffset;
            var body=tree.Body;
            Vector3 crown=centre+up*(h*(tree.Crown.y+tree.Crown.x-1)*.36f);
            Vector3 flow=world.Weather.WindAt(crown)-body.GetPointVelocity(crown);
            // As the crown burns away the trunk loses aerodynamic area and
            // the small sprays no longer prop a fallen stem off the soil.
            float factor=Mathf.Min(Mathf.Clamp01(tree.Fuel*2),1-.89f*Mathf.SmoothStep(0,1,tree.Char));
            float area=tree.Size.y*tree.Size.y*.105f*factor;
            body.AddForceAtPosition(Vector3.ClampMagnitude(flow*(flow.magnitude*.32f*area),tree.Mass*5),crown);
            if (factor<.19f || up.y>.84f || tree.BrokenBoughs==255) return;
            var basin=world.Basin;
            bool crowded=world.Dynamics.Load>=192;
            for (int k=0;k<8;k++)
            {
                if ((tree.BrokenBoughs&(1<<k))!=0) continue;
                float level=k>=4 ? .69f : .385f;
                if (level<tree.Crown.x || level>tree.Crown.y) continue;
                Vector3 axis=(k&3) switch { 0=>Vector3.right,1=>Vector3.forward,2=>Vector3.left,_=>Vector3.back };
                Vector3 basePoint=centre+up*(h*(level-.5f));
                Vector3 dir=rotation*axis;
                float length=h*(k>=4 ? .072f : .108f)*Mathf.Sqrt(factor);
                Vector3 tip=basePoint+dir*length;
                if (!Basin.Contains(tip.x,tip.z)) continue;
                float y=basin.Height(tip.x,tip.z);
                float sink=y-tip.y+.12f;
                if (sink<=0)
                {
                    if (crowded && !tree.InWater && basin.Water.Cells[Basin.Cell(tip.x,tip.z)].Depth<=Basin.Film) continue;
                    var water=basin.Sample(tip);
                    if (water.Depth>.1f && tip.y<water.Level)
                        body.AddForceAtPosition(Vector3.ClampMagnitude((water.Current-body.GetPointVelocity(tip))*.25f,2)*tree.Mass,tip);
                    continue;
                }
                var v=body.GetPointVelocity(tip);
                var n=basin.Normal(tip.x,tip.z);
                float speed=-Vector3.Dot(v,n);
                float force=Mathf.Clamp(sink*31+speed*4.21f,0,28);
                body.AddForceAtPosition(n*(force*tree.Mass),tip);
                if (speed<2 && sink<length*.36f) continue;
                if (speed+sink*2<2.3f*factor) continue;
                if (!crowded && scattered>=5) continue;
                tree.BrokenBoughs|=1<<k;
                float diameter=Mathf.Clamp(tree.InitialSize.x*.16f,.03f,.12f);
                Vector3 contact=new Vector3(tip.x,y,tip.z);
                if (crowded)
                {
                    // Small sprays break off as litter, outside the load-bearing graph.
                    if (scattered<8)
                        world.Events.Add(Occurrence.Break,contact,v,length*.27f,
                            310*diameter*diameter*length*(speed*speed+4),tree.Id,n);
                    scattered++;
                    continue;
                }
                Vector3 pos=basePoint+dir*(length*.57f)+n*Mathf.Max(0,sink+.035f);
                Quaternion orientation=Quaternion.FromToRotation(Vector3.up,dir);
                var branch=world.Dynamics.Spawn(PieceKind.Log,pos,new Vector3(diameter,length*.84f,diameter),
                    orientation,body.GetPointVelocity(pos)+n*Mathf.Max(0,speed*.39f),body.angularVelocity,tree.Variant);
                branch.ParentId=tree.Id;
                branch.Bough=true;
                branch.Moisture=tree.Moisture;
                branch.Temperature=tree.Temperature;
                branch.Char=tree.Char;
                branch.Fuel=tree.Fuel;
                world.Forest.Register(branch);
                world.Pieces.Redraw(branch);
                world.Events.Add(Occurrence.Break,contact,v,length*.27f,branch.Mass*(speed*speed+4),tree.Id,n);
                scattered++;
            }
        }
    }
}
