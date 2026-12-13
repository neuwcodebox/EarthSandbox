using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using Object=UnityEngine.Object;

namespace EarthSandbox
{
    /// <summary>Shared heat sources for the editable ground and persistent bodies.
    /// The list of active cells depends on heat flow, never on the observation point.</summary>
    public sealed partial class Thermal : IDisposable
    {
        const int N=Basin.Side, Edge=Basin.Radius;
        const int Groups=4;
        const float Dt=SimulationClock.StepSeconds*Groups;
        readonly Experiment world;
        readonly Basin basin;
        readonly Weather weather;
        readonly Texture2D state;
        readonly Collider[] nearby=new Collider[1024];
        readonly List<Piece> pieces=new List<Piece>();
        readonly List<int>[] stripes=new List<int>[Groups];
        readonly List<int> marked=new List<int>();
        readonly Cell[] ground=new Cell[N*N];
        bool changed=true;
        long lastRain=-120;
        int iceBudget;
        public int Active { get; private set; }
        public int Burning { get; private set; }
        public int LitPieces { get; private set; }
        public IReadOnlyList<Piece> Heated => pieces;
        public IReadOnlyList<int> Marks => marked;

        public struct Cell
        {
            public HeatState Heat;
            public float Energy, Liquid, Crust, Exposed, Steam, Frost, Vapour;
            public float MaterialHeight;
            public bool Active;
        }

        public Thermal(Experiment w)
        {
            world=w;
            basin=w.Basin;
            weather=w.Weather;
            for (int i=0;i<Groups;i++) stripes[i]=new List<int>();
            state=new Texture2D(N,N,TextureFormat.RGBA32,false,true)
            {
                name="Surface heat, char, flame and crust",
                wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
            };
            var pixels=state.GetRawTextureData<Color32>();
            for (int i=0;i<pixels.Length;i++) pixels[i]=default;
        }

        public void Dispose() => Object.Destroy(state);

        public static Vector2 Location(int i) => new Vector2(i%N-Edge,i/N-Edge);
        public Cell Field(int id) => ground[id];
        public IReadOnlyList<int> ActiveSet(int index) => stripes[index];
        public const int Bands=Groups;

        public Vector3 Position(int i)
        {
            Vector2 xz=Location(i);
            float h=basin.Height(xz.x,xz.y);
            if (basin.Water.Cells[i].Depth>.015f) h=Max(h,basin.Water.Surface(i));
            return new Vector3(xz.x,h,xz.y);
        }

        public HeatState At(Vector3 point)
        {
            int i=Basin.Cell(point.x,point.z);
            var c=ground[i];
            if (c.Heat.Temperature>0) return c.Heat;
            // One temperature per cell, including before its first heat input.
            // A surface pick and a gauge at the bed must read the same column.
            return Initial(i,Position(i));
        }

        HeatState Initial(int i,Vector3 point)
        {
            var air=weather.At(point);
            float ambient=weather.Ambient(point);
            if (basin.Water.Cells[i].Depth>.018f) return new HeatState(Max(277,ambient-3),1,0);
            float h=basin.Height(point.x,point.z);
            var layer=world.Terrain.Stratum(point.x,point.z,h);
            float fertility=layer==Layer.Loam && h>basin.Shape.Stage(point.z)+.94f ? 1 : 0;
            if (fertility>0)
            {
                float patch=Mathf.PerlinNoise(point.x*.145f+63,point.z*.145f+163);
                fertility=(.38f+.62f*patch)*(.48f+world.Forest.Cover*.52f);
                if (world.Settlement.Cleared(point.x,point.z)) fertility=0;
            }
            float damp=Max(weather.Roofs.Outlet(i)>=0 ? 0 : air.z,basin.BankWetness[i]/255f);
            return new HeatState(ambient,Max(damp,.061f+.173f*weather.State.Humidity),fertility);
        }

        ref Cell Wake(int i)
        {
            ref Cell c=ref ground[i];
            if (c.Active) return ref c;
            if (c.Heat.Temperature<=0)
            {
                Vector3 p=Position(i);
                c.Heat=Initial(i,p);
                c.MaterialHeight=basin.Height(p.x,p.z);
                marked.Add(i);
            }
            c.Active=true;
            stripes[(i+i/N)&(Groups-1)].Add(i);
            Active++;
            return ref c;
        }

        static float DistanceWeight(float square,float reach)
        {
            float t=Clamp01(1-square/(reach*reach));
            return t*(2-t);
        }

        public void Apply(Vector3 point,float radius,float amount,Piece target=null)
        {
            if (amount==0 || !(radius>0) || !float.IsFinite(amount)) return;
            if (target!=null && !target.Removed) Receive(target,point,amount);
            Neighbours(point,radius,amount,target);
            Surface(point,radius,amount);
        }

        void Surface(Vector3 point,float radius,float amount,float source=0)
        {
            float span=Max(.86f,radius);
            int x0=Max(1,CeilToInt(point.x-span)+Edge),x1=Min(N-2,FloorToInt(point.x+span)+Edge);
            int z0=Max(1,CeilToInt(point.z-span)+Edge),z1=Min(N-2,FloorToInt(point.z+span)+Edge);
            for (int z=z0;z<=z1;z++)
            for (int x=x0;x<=x1;x++)
            {
                int i=x+N*z;
                Vector3 d=Position(i)-point;
                float f=DistanceWeight(d.sqrMagnitude,span);
                if (f<.001f) continue;
                ref Cell c=ref Wake(i);
                c.Energy+=source>0 ? HeatTransfer.Incident(amount*f,source,c.Heat.Temperature,c.Energy) : amount*f;
            }
        }

        void Neighbours(Vector3 at,float radius,float heat,Piece except,float source=0)
        {
            int n=world.Physics.OverlapSphere(at,radius,nearby,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore);
            for (int i=0;i<n;i++)
            {
                var p=world.Pieces.Find(nearby[i]);
                if (p==null || p==except || p.Removed) continue;
                Vector3 near=p.Collider.ClosestPoint(at);
                float f=DistanceWeight((near-at).sqrMagnitude,radius);
                if (f<=.005f) continue;
                float delta=source>0 ? HeatTransfer.Incident(heat*f,source,p.Temperature,p.Flux) : heat*f;
                if (Abs(delta)>.001f) Receive(p,near,delta);
            }
        }

        public void Receive(Piece p,Vector3 point,float amount)
        {
            if (p.Removed) return;
            if (!p.Heated || !p.Heat.Burning && (Abs(amount)>Abs(p.Flux)*.5f || p.Flux==0))
                p.ContactLocal=p.Node.InverseTransformPoint(point);
            if (!p.Heated)
            {
                pieces.Add(p);
                p.Heated=true;
            }
            p.Flux+=amount;
        }

        internal void IceSplit() => Floes++;

        internal void Inherit(Piece source,Piece child)
        {
            child.Steam=source.Steam;
            child.Latent=source.Latent;
            Receive(child,child.Collider.ClosestPoint(source.HotFace),source.Flux);
        }

        public void Step(long tick)
        {
            iceBudget=3;
            if (weather.State.TargetRain>.001f || weather.State.ShowerTime>0 || weather.State.Rain>.01f)
                lastRain=tick;
            bool rained=tick-lastRain<60*130;
            for (int i=(int)(tick%30);i<world.Pieces.Count;i+=30)
            {
                Piece p=world.Pieces[i];
                if (p.Heated || p.Removed || p.InWater || (!rained && p.Damp.State.x<=0)) continue;
                var place=p.Support==Fixing.Rooted ? p.Origin : p.Position;
                var air=weather.At(place);
                if (p.Support!=Fixing.Rooted && weather.Roofs.Overhead(place)) air.z=air.w=0;
                float old=p.Moisture;
                float target=Max(.05f+.12f*weather.State.Humidity,air.z);
                p.Moisture=MoveTowards(old,target,air.w*.26f+.009f);
                if (p.Renderer && Abs(old-p.Moisture)>.002f) world.Pieces.Redraw(p);
            }
            int index=(int)(tick&(Groups-1));
            if (index==0)
            {
                MaterialStep();
                Airborne();
            }
            var active=stripes[index];
            for (int j=active.Count-1;j>=0;j--)
            {
                int id=active[j];
                if (UpdateCell(id)) continue;
                active[j]=active[^1];
                active.RemoveAt(active.Count-1);
                ground[id].Active=false;
                Active--;
            }
            FinishMelt();
        }

        bool UpdateCell(int i)
        {
            ref Cell c=ref ground[i];
            Vector3 p=Position(i);
            float floor=basin.Height(p.x,p.z);
            float ambient=weather.Ambient(p);
            var air=weather.At(p);
            if (air.w>0 && weather.Roofs.Outlet(i)>=0) air.w=0;
            Vector2 wind=new Vector2(air.x,air.y);
            float speed=wind.magnitude;
            bool was=c.Heat.Burning;
            float input=c.Energy;
            c.Energy=0;
            c.Steam=MoveTowards(c.Steam,0,Dt*1.81f);
            if (basin.Water.Cells[i].Depth>.019f)
            {
                WaterHeat(i,p,ref c,input,ambient);
                ambient=Max(277,ambient);
            }
            else
            {
                c.Frost=0;
                if (Abs(floor-c.MaterialHeight)>.29f && c.Liquid<=0)
                {
                    c.Heat=Initial(i,p);
                    c.MaterialHeight=floor;
                }
                float gone=HeatTransfer.Advance(ref c.Heat,input,Dt,ambient,weather.State.Humidity,speed,
                    air.w,0,c.Heat.Fuel>0 ? 4.4f : 0);
                if (gone>0) basin.BankWetness[i]=(byte)Min(basin.BankWetness[i],RoundToInt(c.Heat.Moisture*255));
                c.Steam=Clamp01(c.Steam+gone*4);
                Pool(i,p,ref c);
            }
            if (c.Vapour>0) ReleaseVapour(p,ref c);
            if (was!=c.Heat.Burning)
            {
                Burning+=c.Heat.Burning ? 1 : -1;
                world.Events.Add(c.Heat.Burning ? Occurrence.Flame : Occurrence.Extinguish,p,Vector3.zero,.62f,
                    c.Heat.Temperature,-1,Vector3.up);
            }
            if (basin.Water.Cells[i].Depth<=.019f)
                Emit(p,i,.73f,c.Heat.Flame,c.Heat.Char,c.Heat.Temperature,c.Steam,false);
            if (c.Heat.Burning || c.Liquid>.01f) Radiate(i,p,c,wind);
            changed=true;
            return c.Heat.Burning || c.Liquid>.0001f || c.Steam>0 || c.Vapour>0 || c.Frost>.001f ||
                Abs(c.Heat.Temperature-ambient)>.95f;
        }

        // A cold charred patch need not run at 15 Hz. Check it again only if
        // digging, sediment or a change of support exposes another stratum.
        internal void BedChanged(IReadOnlyList<EditRegion> edits)
        {
            if (marked.Count==0) return;
            for (int j=0;j<edits.Count;j++)
            {
                var e=edits[j];
                int x0=Max(1,FloorToInt(e.Centre.x-e.Half.x)+Edge),x1=Min(N-2,CeilToInt(e.Centre.x+e.Half.x)+Edge);
                int z0=Max(1,FloorToInt(e.Centre.y-e.Half.y)+Edge),z1=Min(N-2,CeilToInt(e.Centre.y+e.Half.y)+Edge);
                for (int z=z0;z<=z1;z++)
                for (int x=x0;x<=x1;x++)
                {
                    int i=x+N*z;
                    ref Cell c=ref ground[i];
                    if (c.Heat.Temperature<=0 || c.Liquid>0) continue;
                    float h=basin.Height(x-Edge,z-Edge);
                    if (Abs(h-c.MaterialHeight)<.29f) continue;
                    c.Crust=0;
                    if (!c.Active)
                    {
                        c.Heat=Initial(i,Position(i));
                        c.MaterialHeight=h;
                    }
                    changed=true;
                }
            }
        }

        public void Upload()
        {
            if (changed)
            {
                var pixels=state.GetRawTextureData<Color32>();
                foreach (var i in marked)
                {
                    var c=ground[i];
                    pixels[i]=new Color32((byte)Clamp((c.Heat.Temperature-273)*.139f,0,255),
                        (byte)(c.Heat.Char*255),(byte)(c.Heat.Flame*255),
                        (byte)(c.Liquid>.001f ? 136+119*c.Exposed : 118*Clamp01(c.Crust)));
                }
                state.Apply(false,false);
                changed=false;
            }
            Shader.SetGlobalTexture("_ESHeat",state);
        }

        internal void Record(RecordBuffer r)
        {
            // Only touched cells own persistent heat. Rewinding past ignition
            // must also clear the pixels and cells that belonged to the future.
            if (!r.Write && r.Key)
            {
                var pixels=state.GetRawTextureData<Color32>();
                foreach (int id in marked) { ground[id]=default; pixels[id]=default; }
            }
            r.Items(marked);
            var cells=r.Scratch<Cell>(marked.Count);
            if (r.Write)
                for (int i=0;i<marked.Count;i++) cells[i]=ground[marked[i]];
            r.Data(cells,marked.Count);
            if (!r.Write)
            {
                for (int i=0;i<marked.Count;i++) ground[marked[i]]=cells[i];
                changed=true;
            }
            for (int j=0;j<Groups;j++) r.Items(stripes[j]);
            r.Parts(pieces,world.Pieces);
            r.Items(embers);
            r.Items(smoke);
            r.Items(mist);
            Active=r.Value(Active);
            Burning=r.Value(Burning);
            LitPieces=r.Value(LitPieces);
            Landed=r.Value(Landed);
            lastRain=r.Value(lastRain);
            PouredRock=r.Value(PouredRock);
            FusedBed=r.Value(FusedBed);
            Flowing=r.Value(Flowing);
            Hardened=r.Value(Hardened);
            Evaporated=r.Value(Evaporated);
            Condensed=r.Value(Condensed);
            Frozen=r.Value(Frozen);
            Melted=r.Value(Melted);
            Floes=r.Value(Floes);
        }
    }
}
