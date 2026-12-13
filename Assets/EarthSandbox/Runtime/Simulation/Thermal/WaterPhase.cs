using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    public sealed partial class Thermal
    {
        public struct Parcel
        {
            public Vector3 Position,Velocity;
            public float Volume,Temperature,Age;
            public bool Drops;
        }
        const int MaxParcels=480;
        readonly List<Parcel> mist=new List<Parcel>();
        public IReadOnlyList<Parcel> Mist => mist;
        public double Evaporated { get; private set; }
        public double Condensed { get; private set; }
        public double Frozen { get; private set; }
        public double Melted { get; private set; }
        public double HeldWater => Evaporated-Condensed+Frozen-Melted;
        public int Floes { get; private set; }

        void WaterHeat(int i,Vector3 at,ref Cell cell,float input,float ambient,float seconds)
        {
            float air=Max(277,ambient);
            float temperature=cell.Heat.Temperature;
            temperature+=.23f*input+(air-temperature)*.21f*seconds;
            cell.Heat.Flame=0;
            cell.Heat.Moisture=1;
            if (cell.Liquid>0)
            {
                cell.Steam=1;
                Solidify(i,at,ref cell);
            }
            if (temperature>HeatTransfer.Boiling)
            {
                var col=basin.Water.Cells[i];
                float before=col.Depth;
                float change=Min(before-.001f,(temperature-HeatTransfer.Boiling)*.00049f);
                col.Depth-=Max(0,change);
                basin.Water.Cells[i]=col;
                float mass=before-col.Depth;
                Evaporated+=mass;
                cell.Vapour+=mass;
                cell.Steam=Clamp01(cell.Steam+mass*257);
                temperature=HeatTransfer.Boiling;
            }
            if (temperature<HeatTransfer.Freezing)
            {
                cell.Frost=Min(.255f,cell.Frost+(HeatTransfer.Freezing-temperature)*.0045f);
                temperature=HeatTransfer.Freezing;
            }
            else cell.Frost=Max(0,cell.Frost-(temperature-HeatTransfer.Freezing)*Dt*.012f);
            if (cell.Frost>.107f && iceBudget>0 && Floes<192 && Freeze(i,at,cell.Frost))
            {
                cell.Frost=0;
                iceBudget--;
            }
            cell.Heat.Temperature=temperature;
        }

        void ReleaseVapour(Vector3 at,ref Cell c)
        {
            if (c.Vapour<=0 || c.Vapour<.0031f && c.Steam>0) return;
            if (mist.Count>=MaxParcels)
            {
                // Keep the excess mass at its source until a transport slot opens.
                return;
            }
            mist.Add(new Parcel
            {
                Position=at+Vector3.up*.05f,Volume=c.Vapour,Temperature=HeatTransfer.Boiling,
                Velocity=Vector3.up*2.14f
            });
            c.Vapour=0;
        }

        void Drift()
        {
            for (int i=mist.Count-1;i>=0;i--)
            {
                var q=mist[i];
                float air=weather.Ambient(q.Position);
                q.Age+=Dt;
                q.Temperature+=(air-q.Temperature)*Dt*.81f;
                if (!q.Drops && q.Temperature<air+4+12*weather.State.Humidity)
                {
                    q.Drops=true;
                    if (q.Volume>.003f)
                        world.Events.Add(Occurrence.Condense,q.Position,q.Velocity,1.4f,q.Volume*610);
                }
                Vector3 across=weather.WindAt(q.Position)*(q.Drops ? .27f : .62f);
                Vector3 target=across+Vector3.up*(q.Drops ? -3.4f : 1.03f);
                q.Velocity=Vector3.Lerp(q.Velocity,target,Dt*(q.Drops ? 3.3f : 1.6f));
                q.Position+=q.Velocity*Dt;
                q.Position.x=Clamp(q.Position.x,-Edge+1,Edge-1);
                q.Position.z=Clamp(q.Position.z,-Edge+1,Edge-1);
                if (q.Drops && q.Position.y<=basin.Sample(q.Position).Level)
                {
                    ReturnWater(q.Position,q.Volume);
                    Condensed+=q.Volume;
                    mist[i]=mist[^1];
                    mist.RemoveAt(mist.Count-1);
                }
                else mist[i]=q;
            }
        }

        void ReturnWater(Vector3 point,float volume)
        {
            int i=Basin.Cell(point.x,point.z);
            var col=basin.Water.Cells[i];
            col.Depth+=volume;
            basin.Water.Cells[i]=col;
        }

        bool Freeze(int i,Vector3 point,float reserve)
        {
            var col=basin.Water.Cells[i];
            if (col.Depth<.084f) return false;
            var shape=world.Shapes.Floe(i,out var form);
            Vector3 size=form.size;
            float available=Min(col.Depth*.72f,reserve);
            size.y=Min(.29f,available/(shape.Fill*.916f*size.x*size.z));
            Vector3 origin=point+form.center-Vector3.up*(size.y*.41f);
            int count=world.Physics.OverlapBox(origin,new Vector3(size.x*.49f,size.y*.58f,size.z*.49f),
                nearby,Quaternion.identity,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            for (int k=0;k<count;k++)
            {
                var p=world.Pieces.Find(nearby[k]);
                if (p==null) continue;
                if (p.Kind!=PieceKind.Ice || (p.Position-origin).sqrMagnitude<.34f) return false;
                if ((p.Origin-p.Position).sqrMagnitude>.007f && nearby[k].bounds.Contains(origin)) return false;
            }
            var ice=world.Dynamics.Spawn(PieceKind.Ice,origin,size,Quaternion.identity,variant:i);
            ice.Collider.contactOffset=.003f;
            ice.Temperature=HeatTransfer.Freezing-4;
            ice.Moisture=1;
            ice.Latent=0;
            world.Dynamics.Water.CheckInitialContact(ice);
            world.Pieces.Redraw(ice);
            float volume=ice.Mass/1000;
            col.Depth-=volume;
            basin.Water.Cells[i]=col;
            Frozen+=volume;
            Floes++;
            Receive(ice,origin,0);
            world.Events.Add(Occurrence.Freeze,point,Vector3.zero,.54f,volume*1000,ice.Id,Vector3.up);
            return true;
        }

        void Thaw(Piece ice,float input,float ambient,float immersed)
        {
            float k=ice.Temperature;
            float rate=.048f+.061f*immersed;
            float delta=input*.47f+(Max(274,ambient)-k)*rate*Dt;
            if (delta<0 && ice.Latent>0)
            {
                float spent=Min(-delta,ice.Latent);
                ice.Latent-=spent;
                delta+=spent;
            }
            k=Max(208,k+delta);
            if (k>HeatTransfer.Freezing)
            {
                ice.Latent+=k-HeatTransfer.Freezing;
                k=HeatTransfer.Freezing;
            }
            ice.Temperature=k;
            // Accumulate small amounts of thaw to avoid rescaling a sleeping
            // collider on every stripe. Transfer that exact mass at its new position.
            if (ice.Latent<2.1f) return;
            float release=Min(ice.Volume,ice.OriginalVolume*ice.Latent/42);
            if (ice.Volume-release<ice.OriginalVolume*.037f) release=ice.Volume;
            ice.Latent=0;
            Vector3 at=ice.Position;
            float volume=release*ice.Density/1000;
            ReturnWater(at,volume);
            ref var c=ref Wake(Basin.Cell(at.x,at.z));
            c.Heat.Temperature=Max(c.Heat.Temperature,HeatTransfer.Freezing);
            c.Frost=0;
            Melted+=volume;
            if (release<ice.Volume)
            {
                ice.Shrink(release);
                world.Pieces.Redraw(ice);
                return;
            }
            Floes=Max(0,Floes-1);
            world.Dynamics.Remove(ice);
            world.Events.Add(Occurrence.Melt,at,Vector3.zero,.46f,volume*1000,ice.Id,Vector3.up);
        }
    }
}
