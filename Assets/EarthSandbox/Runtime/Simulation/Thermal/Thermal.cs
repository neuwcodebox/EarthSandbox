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
        readonly Collider[] nearby=new Collider[4096];
        readonly List<Piece> pieces=new List<Piece>();
        readonly List<int>[] stripes=new List<int>[Groups];
        readonly List<int> marked=new List<int>();
        readonly List<int> dirty=new List<int>();
        readonly List<int> emissive=new List<int>();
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
            // The water film and the incandescent interior of a quenched
            // pillow have different temperatures. Only the skin emits light.
            internal float RainPending,Quench;
            internal float Skin => Max(Heat.Temperature,273+1140*Quench);
            public float MaterialHeight;
            internal int Lamp;
            public bool Active,Pending;
            internal bool Slow,Dirty;
            internal byte Skipped;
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

        public void Dispose()
        {
            if (smoke.IsCreated) smoke.Dispose();
            Object.Destroy(state);
            if (skinHeat) Object.Destroy(skinHeat);
        }

        public static Vector2 Location(int i) => new Vector2(i%N-Edge,i/N-Edge);
        public Cell Field(int id) => ground[id];
        internal IReadOnlyList<int> Emissive => emissive;
        internal float FlameAt(int i) => ground[i].Heat.Flame;
        public const int Bands=Groups;

        float Floor(int i) => basin.Ground[2*(i%N+(i/N)*Basin.GroundSide)];

        public Vector3 Position(int i) => Position(i,Floor(i));

        Vector3 Position(int i,float floor)
        {
            if (basin.Water.Cells[i].Depth>.015f) floor=Max(floor,basin.Water.Surface(i));
            return new Vector3(i%N-Edge,floor,i/N-Edge);
        }

        public HeatState At(Vector3 point)
        {
            int i=Basin.Cell(point.x,point.z);
            var c=ground[i];
            var result=c.Heat.Temperature>0 ? c.Heat : Initial(i,Position(i));
            if (skinHeat && world.Seconds-lastFlash<45)
            {
                float warmth=Film(point)*Cooling;
                if (basin.Water.Cells[i].Depth>.02f) warmth=Min(98,warmth);
                if (warmth>.1f) result.Temperature=Max(result.Temperature,273+warmth);
            }
            return result;
        }

        HeatState Initial(int i,Vector3 point)
        {
            var air=weather.At(point);
            float ambient=weather.Ambient(point);
            if (basin.Water.Cells[i].Depth>.018f) return new HeatState(Max(277,ambient-3),1,0);
            float h=Floor(i);
            float fertility=world.Terrain.HasLoam(i,point,h) ? 1 : 0;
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
                c.MaterialHeight=Floor(i);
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
            if (target!=null && !target.Removed) Receive(target,point,amount,radius);
            Neighbours(point,radius,amount,target);
            Surface(point,radius,amount);
            if (amount<0) ChillFilm(point,radius,amount);
        }

        // Large cuts expose hot rock as each stratum opens. Only heat
        // the surrounding surface now, avoiding a second molten sheet on
        // the disappearing ground. Objects still receive the whole flash.
        internal void Flash(Vector3 point,float radius,float amount,float cut)
        {
            Neighbours(point,radius,amount,null);
            Surface(point,radius,amount,opening:cut>50 ? cut : 0);
            Irradiate(point,radius,amount);
        }

        void Surface(Vector3 point,float radius,float amount,float source=0,float opening=0)
        {
            long start=world.Costs?.Sample()??0;
            float span=Max(.86f,radius);
            int x0=Max(1,CeilToInt(point.x-span)+Edge),x1=Min(N-2,FloorToInt(point.x+span)+Edge);
            int z0=Max(1,CeilToInt(point.z-span)+Edge),z1=Min(N-2,FloorToInt(point.z+span)+Edge);
            for (int z=z0;z<=z1;z++)
            for (int x=x0;x<=x1;x++)
            {
                int i=x+N*z;
                Vector3 d=Position(i)-point;
                float f=DistanceWeight(d.sqrMagnitude,span);
                if (opening>0)
                {
                    float u=(d.x*d.x+d.z*d.z)/(opening*opening);
                    f*=Lerp(1,Clamp01((u-.65f)*2.3f),SmoothStep(0,1,(opening-50)*.06667f));
                }
                if (f<.001f) continue;
                ref Cell c=ref Wake(i);
                c.Energy+=source>0 ? HeatTransfer.Incident(amount*f,source,c.Heat.Temperature,c.Energy) : amount*f;
            }
            world.Costs?.Add(Stage.GroundFlux,start);
        }

        internal void Expose(int i,float input)
        {
            ref var cell=ref Wake(i);
            cell.Energy+=input;
        }

        internal void Neighbours(Vector3 at,float radius,float heat,Piece except,float source=0)
        {
            long start=world.Costs?.Sample()??0;
            int n=world.Physics.OverlapSphere(at,radius,nearby,Physics.DefaultRaycastLayers & ~(1<<Landscape.BedLayer),QueryTriggerInteraction.Ignore);
            for (int i=0;i<n;i++)
            {
                var p=world.Pieces.Find(nearby[i]);
                if (p==null || p==except || p.Removed) continue;
                if (source>0 && p.Temperature+Max(0,p.Flux)>=Min(1080,source-16)) continue;
                Vector3 near=p.Collider.ClosestPoint(at);
                float f=DistanceWeight((near-at).sqrMagnitude,radius);
                if (f<=.005f) continue;
                float delta=source>0 ? HeatTransfer.Incident(heat*f,source,p.Temperature,p.Flux) : heat*f;
                if (Abs(delta)>.001f) Receive(p,near,delta,radius*f);
            }
            world.Costs?.Add(Stage.NearHeat,start);
        }

        public void Receive(Piece p,Vector3 point,float amount,float reach=.29f)
        {
            if (p.Removed) return;
            if (!p.Heated || !p.Heat.Burning && (Abs(amount)>Abs(p.Flux)*.5f || p.Flux==0))
            {
                p.ContactLocal=p.Node.InverseTransformPoint(point);
                if (amount>0) p.HeatReach=reach;
            }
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
            child.HotArea=source.HotArea;
            Receive(child,child.Collider.ClosestPoint(source.HotFace),source.Flux,source.HeatReach);
        }

        public void Step(long tick)
        {
            iceBudget=3;
            FeedVent();
            Fall();
            if (rainCells.Count>0) LandRain();
            if (weather.State.TargetRain>.001f || weather.State.ShowerTime>0 || weather.State.Rain>.01f)
                lastRain=tick;
            // Wood dries slowly and starts with climate-dependent moisture.
            // Dry ground only needs the full cadence while precipitation
            // is still in the air grid. Standing water is checked per cell.
            bool rained=tick-lastRain<60*130;
            bool dry=tick-lastRain>Weather.Stride;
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
                if (old!=p.Moisture && p.HeatChanged) world.Pieces.Redraw(p);
            }
            int index=(int)(tick&(Groups-1));
            MaterialStep(index);
            world.Costs?.Mark(Stage.Heating);
            if (index==0)
            {
                Airborne();
                world.Costs?.Mark(Stage.Aerosols);
            }
            var active=stripes[index];
            for (int j=active.Count-1;j>=0;j--)
            {
                int id=active[j];
                ref var c=ref ground[id];
                // Only passive cooling may wait. A new impulse rejoins the
                // normal stripe immediately, even between two slow updates.
                if (c.Slow && c.Energy==0 && c.Liquid==0 && (tick/Groups+id)%7!=0 &&
                    (c.Heat.Temperature<HeatTransfer.Boiling || basin.Water.Cells[id].Depth<=.019f))
                {
                    c.Skipped++;
                    continue;
                }
                // A broad sheet of already molten rock changes temperature
                // slowly. Keep its downhill transport on the original clock.
                // Water and fresh heat inputs still force immediate exchange.
                if (Active>2500 && dry && c.Skipped<(Active>7200 ? 4 : 2) && c.Liquid>.01f &&
                    c.Energy==0 && c.Heat.Temperature>1170 && c.Heat.Flame==0 &&
                    c.Steam==0 && c.Vapour==0 && basin.Water.Cells[id].Depth<=.019f &&
                    (tick/Groups+id)%(Active>7200 ? 5 : 3)!=0)
                {
                    c.Skipped++;
                    continue;
                }
                // Mature, dry flames on broad sheets change over seconds.
                // Keep edges, first ignition, incoming heat and wetting at
                // full cadence. Offset neighbours in both dimensions.
                if (Burning>=1350 && dry && c.Skipped<2 && c.Liquid==0 &&
                    c.Heat.Flame>.71f && c.Heat.Fuel>.12f && c.Heat.Temperature>650 &&
                    c.Energy==0 && c.Steam==0 && c.Vapour==0 &&
                    basin.Water.Cells[id].Depth<=.019f && (tick/Groups+id+id/N)%3!=0)
                {
                    c.Skipped++;
                    continue;
                }
                if (UpdateCell(id)) continue;
                active[j]=active[^1];
                active.RemoveAt(active.Count-1);
                ground[id].Active=false;
                c.Slow=false;
                Active--;
            }
            FlowStep();
            FinishMelt();
        }

        // Audio and rendering only need flames and incandescent pools, not
        // every cooling or damp column around them.
        void TrackLight(int i,ref Cell c)
        {
            bool lit=c.Heat.Burning || c.Liquid>.001f;
            if (lit==(c.Lamp>0)) return;
            if (lit)
            {
                emissive.Add(i);
                c.Lamp=emissive.Count;
            }
            else
            {
                int last=emissive[^1];
                emissive[c.Lamp-1]=last;
                ground[last].Lamp=c.Lamp;
                c.Lamp=0;
                emissive.RemoveAt(emissive.Count-1);
            }
        }

        void Paint(int i,ref Cell c)
        {
            if (c.Dirty) return;
            c.Dirty=true;
            dirty.Add(i);
        }

        bool UpdateCell(int i)
        {
            ref Cell c=ref ground[i];
            float floor=Floor(i);
            Vector3 p=Position(i,floor);
            float ambient=weather.Ambient(p);
            var air=weather.At(p);
            if (air.w>0 && weather.Roofs.Outlet(i)>=0) air.w=0;
            Vector2 wind=new Vector2(air.x,air.y);
            float speed=wind.magnitude;
            bool was=c.Heat.Burning;
            float input=c.Energy;
            float dt=(c.Skipped+1)*Dt;
            c.Skipped=0;
            c.Energy=0;
            c.Steam=MoveTowards(c.Steam,0,Dt*1.81f);
            c.Quench=MoveTowards(c.Quench,0,dt*.172f);
            if (basin.Water.Cells[i].Depth>.019f)
            {
                WaterHeat(i,p,ref c,input,ambient,dt);
                ambient=Max(277,ambient);
            }
            else
            {
                c.Frost=0;
                if (Abs(floor-c.MaterialHeight)>.29f && c.Liquid<=0)
                {
                    c.Heat=Initial(i,p);
                    c.MaterialHeight=floor;
                    dt=Dt;
                }
                if (dt>Dt && input!=0)
                {
                    // Integrate the waiting period first. Its duration cannot
                    // accelerate a fire which has just been lit.
                    HeatTransfer.Advance(ref c.Heat,0,dt-Dt,ambient,weather.State.Humidity,speed,
                        air.w,0,c.Heat.Fuel>0 ? 4.4f : 0);
                    dt=Dt;
                }
                float gone=HeatTransfer.Advance(ref c.Heat,input,dt,ambient,weather.State.Humidity,speed,
                    air.w,0,c.Heat.Fuel>0 ? 4.4f : 0);
                if (gone>0) basin.BankWetness[i]=(byte)Min(basin.BankWetness[i],RoundToInt(c.Heat.Moisture*255));
                c.Steam=Clamp01(c.Steam+gone*4);
                Pool(i,p,ref c,dt);
            }
            if (c.Vapour>0) ReleaseVapour(i,p,ref c);
            if (was!=c.Heat.Burning)
            {
                Burning+=c.Heat.Burning ? 1 : -1;
                world.Events.Add(c.Heat.Burning ? Occurrence.Flame : Occurrence.Extinguish,p,Vector3.zero,.62f,
                    c.Heat.Temperature,-1,Vector3.up);
            }
            if (basin.Water.Cells[i].Depth<=.019f)
                Emit(p,i,.73f,c.Heat.Flame,c.Heat.Char,c.Heat.Temperature,c.Steam,false);
            if (c.Heat.Burning || c.Liquid>.01f) Radiate(i,p,in c,wind,speed,dt);
            TrackLight(i,ref c);
            Paint(i,ref c);
            // Bare, spent material has no flame to propagate. A rising water
            // column or an external source always interrupts slow cooling.
            c.Slow=c.Heat.Flame==0 && (c.Heat.Temperature<486 || c.Heat.Fuel==0) &&
                c.Liquid==0 && c.Steam==0 && c.Quench==0 &&
                (c.Vapour==0 || mist.Count>=MaxParcels) && c.Frost==0;
            return c.Quench>0 || c.Heat.Burning || c.Liquid>.0001f || c.Steam>0 || c.Vapour>0 || c.Frost>.001f ||
                Abs(c.Heat.Temperature-ambient)>.95f;
        }

        // A cold charred patch need not run at 15 Hz. Check it again only if
        // digging, sediment or a change of support exposes another stratum.
        internal void BedChanged(GroundChanges changes)
        {
            if (marked.Count==0) return;
            for (int j=0;j<changes.Active.Length;j++)
            {
                int patch=changes.Active[j];
                int x0=patch%GroundChanges.Side*8,z0=patch/GroundChanges.Side*8;
                // Heat cells share only the even/even land vertices.
                ulong mask=changes.Points[patch]&0x0055005500550055UL;
                while (mask!=0)
                {
                    int bit=Unity.Mathematics.math.tzcnt(mask);
                    mask&=mask-1;
                    int x=x0+(bit&7),z=z0+(bit>>3);
                    int i=x/2+N*(z/2);
                    ref Cell c=ref ground[i];
                    if (c.Heat.Temperature<=0 || c.Liquid>0) continue;
                    float h=basin.Ground[x+z*Basin.GroundSide];
                    if (Abs(h-c.MaterialHeight)<.29f) continue;
                    c.Crust=c.Quench=0;
                    if (!c.Active)
                    {
                        c.Heat=Initial(i,Position(i));
                        c.MaterialHeight=h;
                    }
                    c.Slow=false;
                    Paint(i,ref c);
                }
            }
        }

        public void Upload()
        {
            if (dirty.Count>0 || changed)
            {
                var pixels=state.GetRawTextureData<Color32>();
                foreach (int i in dirty)
                {
                    ref Cell c=ref ground[i];
                    c.Dirty=false;
                    // Keep resolution near boiling, then spend the upper
                    // half of the byte on the full incandescent range.
                    float scale=c.Skin-273;
                    float thermal=Min(scale*.139f,125+(scale-125/.139f)*.0866f);
                    var next=new Color32((byte)Clamp(thermal,0,255),
                        (byte)(c.Heat.Char*255),(byte)(c.Heat.Flame*255),
                        (byte)(c.Liquid>.001f ? 136+119*c.Exposed : 118*Clamp01(c.Crust)));
                    var prev=pixels[i];
                    if (next.r==prev.r && next.g==prev.g && next.b==prev.b && next.a==prev.a) continue;
                    pixels[i]=next;
                    changed=true;
                }
                dirty.Clear();
                if (changed) state.Apply(false,false);
                changed=false;
            }
            Shader.SetGlobalTexture("_ESHeat",state);
            float fade=skinHeat && world.Seconds-lastFlash<45 ? Cooling : 0;
            if (fade>0)
            {
                if (filmDirty) skinHeat.Apply(false,false);
                filmDirty=false;
                Shader.SetGlobalTexture("_ESFilmHeat",skinHeat);
            }
            Shader.SetGlobalFloat("_ESFilmFade",fade);
        }
    }
}
