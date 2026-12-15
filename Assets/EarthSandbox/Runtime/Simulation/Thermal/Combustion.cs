using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    public sealed partial class Thermal
    {
        public struct Cinder
        {
            public Vector3 Position,Velocity;
            public float Temperature,Age;
            public int Source;
        }
        readonly List<Cinder> embers=new List<Cinder>();
        public IReadOnlyList<Cinder> Embers => embers;
        public int Landed { get; private set; }

        static int SpreadKey(int id,long tick,int divisor) => (int)((tick/Groups+(uint)id*31)%divisor);

        public static Vector3 FireCentre(Piece p) => FireCentre(p,p.HotFace);

        static Vector3 FireCentre(Piece p,Vector3 face)
        {
            var centre=p.Support==Fixing.Rooted ? p.Origin : p.Position;
            if (p.Kind!=PieceKind.Tree) return Vector3.Lerp(face,centre,.24f*p.Char);
            Vector3 axis=p.Attached ? p.Basis*Vector3.up : p.Node.up;
            return Vector3.Lerp(face,centre+axis*(p.Size.y*.23f),Clamp01(p.Char*2+.04f));
        }

        public static float PlumeSize(Piece p)
        {
            if (p.Kind==PieceKind.Tree) return Clamp(p.Size.y*.14f,.39f,2.14f)*Lerp(.43f,1,Clamp01(p.Char*4));
            return Clamp(.18f+Pow(p.Volume,1f/3f)*.74f,.19f,1.34f);
        }

        // Keep the same 15 Hz cadence for each body while distributing neighbours,
        // collisions and property changes across all four physics steps.
        readonly int[] litByGroup=new int[Groups];

        void MaterialStep(int group)
        {
            LitPieces-=litByGroup[group];
            int count=0;
            for (int i=pieces.Count-1;i>=0;i--)
            {
                var p=pieces[i];
                if ((p.Id&(Groups-1))!=group) continue;
                if (!p.Removed && UpdatePiece(p))
                {
                    if (p.Heat.Burning) count++;
                    continue;
                }
                p.Heated=false;
                pieces[i]=pieces[^1];
                pieces.RemoveAt(pieces.Count-1);
            }
            litByGroup[group]=count;
            LitPieces+=count;
        }

        // Needle loss need not break the core. Thin or poorly supported trunks,
        // lean and wind can combine to bring down a heat-weakened stem. A sound
        // blackened snag can remain standing until a gust or another impact.
        static bool Fails(Piece p,float before,Vector3 wind)
        {
            if (!p.Attached || p.Char<.51f) return false;
            if (p.Kind!=PieceKind.Tree) return before<.64f && p.Char>=.64f;
            float slender=Clamp01((p.Size.y/Max(.055f,p.Size.x)-26)*.065f);
            float thin=Clamp01((.42f-p.Size.x)*3.7f);
            Vector3 up=p.Basis*Vector3.up;
            float lean=Sqrt(up.x*up.x+up.z*up.z);
            float baseHeat=Clamp01(.48f-p.ContactLocal.y);
            float load=thin*.26f+slender*.19f+baseHeat*.15f+lean*1.15f+
                wind.magnitude*.024f+.57f*p.WindLoad+.46f*p.Damage+.38f*(1-p.SupportedFraction);
            return p.Char>=Max(.51f,1.46f-.76f*load);
        }

        // Approximate a moving hot patch by its centre and second moment in
        // the original material frame. No extra thermal mesh or local lights.
        // Quenching lowers the temperature without moving the hot centre.
        static void Conduct(Piece p,float amount)
        {
            if (p.Temperature<341 && amount<=0 && !p.Wood) { p.HotArea=default; return; }
            var patch=p.HotArea;
            float width=patch.w;
            Vector3 centre=patch;
            if (amount>0 && !p.Heat.Burning || width<=0)
            {
                Vector3 face=Vector3.Scale(p.ContactLocal,p.Size)+p.TextureOffset;
                float incoming=width<=0 ? 1 : Clamp01(amount/Max(22,p.Temperature-303));
                float source=Max(.052f,p.HeatReach*p.HeatReach*.71f);
                width=Lerp(width,source,incoming)+(face-centre).sqrMagnitude*incoming*(1-incoming);
                centre=Vector3.Lerp(centre,face,incoming);
            }
            float conduction=p.Kind==PieceKind.Metal ? 1.74f : p.Wood ? .19f : .62f;
            width+=Dt*conduction*Clamp01((p.Temperature-407)*.002f);
            p.HotArea=new Vector4(centre.x,centre.y,centre.z,Min(width,p.InitialSize.sqrMagnitude*2+.12f));
        }

        bool UpdatePiece(Piece p)
        {
            float amount=p.Flux;
            p.Flux=0;
            Vector3 pos=p.HotFace;
            float ambient=weather.Ambient(pos);
            var air=weather.At(pos);
            Vector3 wind=new Vector3(air.x,0,air.y);
            bool under=basin.SubmergedAt(pos);
            float immersed=under ? 1 : Clamp01(p.Submerged/Max(.00001f,p.Volume));
            if (p.Kind==PieceKind.Ice)
            {
                Thaw(p,amount,ambient,immersed);
                return !p.Removed;
            }
            bool before=p.Heat.Burning;
            float previousChar=p.Char;
            if (air.w>0 && weather.Roofs.Overhead(pos)) air.w=0;
            float coefficient=p.Wood ? 1 : p.Kind==PieceKind.Metal ? .91f : .78f;
            float steam=HeatTransfer.Advance(ref p.Heat,amount,Dt,ambient,weather.State.Humidity,
                wind.magnitude,air.w,immersed,HeatTransfer.BurnTime(p),coefficient);
            Conduct(p,amount);
            p.Steam=Clamp01(p.Steam+steam*12-Dt*1.64f);
            if (p.Temperature>=HeatTransfer.Fusion(p.Kind))
            {
                Liquefy(p);
                return !p.Removed;
            }

            if (before!=p.Heat.Burning)
                world.Events.Add(p.Heat.Burning ? Occurrence.Flame : Occurrence.Extinguish,pos,wind,
                    Max(.13f,Pow(p.Volume,1f/3f)),p.Temperature,p.Id,Vector3.up);
            Vector3 origin=pos;
            if (p.Heat.Burning)
            {
                origin=FireCentre(p,pos);
                bool canopy=p.Kind==PieceKind.Tree;
                int period=LitPieces>=720 ? 11 : LitPieces>=400 ? 7 : LitPieces>=160 ? 5 : 3;
                if (SpreadKey(p.Id,world.Tick,period)==0)
                {
                    float radius=canopy ? Min(6.4f,p.Size.y*.39f) : Clamp(Pow(p.Volume,1f/3f)*1.55f,.45f,2.33f);
                    float power=Dt*period*p.Heat.Flame;
                    Transfer(origin,radius,power*(canopy ? 231 : 158),wind,p,p.Temperature);
                    Vector3 root=canopy ? (p.Attached ? p.Origin-p.Basis*Vector3.up*(p.Size.y*.48f)
                        : p.Position-p.Node.up*(p.Size.y*.48f)) : origin;
                    Surface(root+Vector3.ClampMagnitude(wind*.058f,.79f),canopy ? 1.92f : radius,
                        power*(canopy ? 201 : 137),p.Temperature);
                }
                int interval=canopy ? 7 : 16;
                if (SpreadKey(p.Id,world.Tick,interval)==0 && p.Heat.Flame>.39f)
                    Lift(origin,wind,p.Id,p.Temperature,canopy);
                if (Fails(p,previousChar,wind))
                {
                    float collapse=p.Mass*9.81f;
                    if (!world.Fracture.Split(p,p.HotFace,p.Node.up,wind.normalized*1.54f,collapse))
                        world.Dynamics.Release(p);
                    return !p.Removed;
                }
            }
            else if (p.Temperature>480 && SpreadKey(p.Id,world.Tick,5)==0)
            {
                float power=(p.Temperature-450)*Dt*.37f;
                Neighbours(pos,.68f,power,p,p.Temperature);
                Surface(pos,.86f,power,p.Temperature);
            }
            if (p.Char!=previousChar && p.Support==Fixing.Supported) world.Dynamics.Supports.Invalidate();
            if (!under && smoke.Length<MaxSmoke && (p.Heat.Burning || p.Char>0 || p.Steam>0))
            {
                if (!p.Heat.Burning) origin=FireCentre(p,pos);
                Emit(origin,p.Id,PlumeSize(p),p.Heat.Flame,p.Char,p.Temperature,p.Steam,p.Kind==PieceKind.Tree);
            }
            if (p.HeatChanged) world.Pieces.Redraw(p);
            return p.Heat.Burning || Abs(p.Temperature-ambient)>.95f || p.Steam>0;
        }

        void Transfer(Vector3 origin,float radius,float amount,Vector3 wind,Piece parent,float source)
        {
            var shift=Vector3.ClampMagnitude(wind*.11f,radius*.44f);
            Neighbours(origin+shift,radius,amount,parent,source);
        }

        void Radiate(int i,Vector3 p,in Cell c,Vector2 wind,float speed,float elapsed)
        {
            long start=world.Costs?.Sample()??0;
            float rate=Max(c.Heat.Flame,Clamp01(c.Liquid*5));
            // Integrate spread less often inside a large continuous fire.
            // Individual temperatures, rain and extinction are still local.
            int cadence=c.Liquid>.01f || elapsed>Dt ? 1 : Burning>=2200 ? 3 : Burning>=800 ? 2 : 1;
            float energy=rate*elapsed;
            if (cadence==1 || SpreadKey(i,world.Tick,cadence)==0)
                Spread(i,p,in c,wind,speed,energy*cadence);
            world.Costs?.Add(Stage.Spread,start);
            int period=Active>2500 && c.Liquid>.01f ? 13 : Burning>=1600 ? 17 :
                Burning>=700 || LitPieces>=720 ? 11 : 6;
            if (SpreadKey(i,world.Tick,period)==0)
            {
                Vector3 flow=new Vector3(wind.x,0,wind.y);
                Transfer(p+Vector3.up*.65f,1.39f,energy*period*148,flow,null,c.Heat.Temperature);
            }
            if (c.Heat.Flame>.53f && SpreadKey(i,world.Tick,32)==0)
                Lift(p+Vector3.up*.38f,new Vector3(wind.x,0,wind.y),-1,c.Heat.Temperature,false);
        }

        void Spread(int i,Vector3 p,in Cell c,Vector2 wind,float speed,float energy)
        {
            Vector2 drift=wind/(1.7f+speed);
            int x=i%N,z=i/N;
            for (int v=-1;v<=1;v++)
            for (int u=-1;u<=1;u++)
            {
                if ((u|v)==0 || x+u<1 || z+v<1 || x+u>N-2 || z+v>N-2) continue;
                int n=i+v*N+u;
                ref var neighbour=ref ground.ElementAt(n);
                if (neighbour.Heat.Temperature+Max(0,neighbour.Energy)>=Min(1080,c.Heat.Temperature-16)) continue;
                float rise=Floor(n)-p.y;
                if (Abs(rise)>1.96f) continue;
                bool diagonal=u*v!=0;
                float share=diagonal ? .264f : 1;
                float alignment=(u*drift.x+v*drift.y)*(diagonal ? .70710678f : 1);
                float gain=HeatTransfer.Spread(alignment,rise);
                ref Cell r=ref Wake(n);
                r.Energy+=HeatTransfer.Incident(energy*share*gain*120,c.Heat.Temperature,r.Heat.Temperature,r.Energy);
            }
        }

        void Lift(Vector3 at,Vector3 wind,int source,float heat,bool canopy)
        {
            if (embers.Count>=420) return;
            uint key=unchecked((uint)(world.Tick*2381+source*37+embers.Count*471));
            var r=Geography.Stream(key);
            float lift=canopy ? 4.03f : 2.3f;
            embers.Add(new Cinder {
                Position=at,
                Velocity=wind*r.NextFloat(.21f,.58f)+new Vector3(r.NextFloat(-.87f,.87f),r.NextFloat(.68f,1.62f)*lift,
                    r.NextFloat(-.87f,.87f)),
                Temperature=heat*r.NextFloat(.96f,1.2f),Source=source
            });
        }

        void Airborne()
        {
            Drift();
            CarrySmoke();
            for (int i=embers.Count-1;i>=0;i--)
            {
                var c=embers[i];
                var old=c.Position;
                Vector3 wind=weather.WindAt(old);
                c.Age+=Dt;
                c.Velocity=Vector3.Lerp(c.Velocity,wind+Vector3.down*1.88f,Dt*.76f);
                c.Position+=c.Velocity*Dt;
                var film=weather.At(c.Position);
                c.Temperature-=Dt*(71+390*film.w+11*film.z);
                bool outside=!Basin.Contains(c.Position.x,c.Position.z);
                if (!outside && c.Temperature>392 && c.Age<11)
                {
                    var surface=basin.Sample(c.Position);
                    bool landed=c.Position.y<=surface.Level;
                    Piece target=null;
                    if (!landed && c.Age>.22f && world.Physics.Raycast(old,c.Velocity.normalized,
                        out var hit,c.Velocity.magnitude*Dt,Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                    {
                        target=world.Pieces.Find(hit.collider);
                        if (target!=null && target.Id!=c.Source)
                        {
                            c.Position=hit.point;
                            landed=true;
                        }
                    }
                    if (!landed)
                    {
                        embers[i]=c;
                        continue;
                    }
                    Landed++;
                    if (target!=null) Receive(target,c.Position,HeatTransfer.Incident((c.Temperature-380)*.49f,
                        c.Temperature,target.Temperature,target.Flux));
                    else if (surface.Depth<.009f)
                    {
                        ref var cell=ref Wake(Basin.Cell(c.Position.x,c.Position.z));
                        cell.Energy+=HeatTransfer.Incident((c.Temperature-380)*.53f,c.Temperature,cell.Heat.Temperature,cell.Energy);
                    }
                }
                embers[i]=embers[^1];
                embers.RemoveAt(embers.Count-1);
            }
        }
    }
}
