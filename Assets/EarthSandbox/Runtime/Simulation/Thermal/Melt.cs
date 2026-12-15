using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    public sealed partial class Thermal
    {
        public double PouredRock { get; private set; }
        public double FusedBed { get; private set; }
        public double Flowing { get; private set; }
        public double Hardened { get; private set; }
        // One active vent. The bed retains the erupted material even when
        // the player moves the source or shuts it off mid-pulse.
        internal Vector3 Vent;
        internal float Opened,Closed,Jet,Rate,Width;
        float fedUntil;
        // Preserve the medium of each plume after the vent emerges.
        readonly float[] exposure=new float[128];
        int fed;
        internal float DryAt(float age)
        {
            if (fed==0) return 0;
            float index=Clamp(age*6,Max(0,fed-128),fed-1);
            int i=(int)index;
            return Lerp(exposure[i%128],exposure[(i+1)%128],index-i);
        }
        float OpenFraction()
        {
            float dry=0;
            for (int j=-1;j<=1;j++)
            for (int i=-1;i<=1;i++)
            {
                float depth=basin.Sample(Vent+new Vector3(i,0,j)*(Width*.27f)).Depth;
                dry+=1-SmoothStep(0,1,depth/.64f);
            }
            return dry/9;
        }
        internal static float VentWidth(Intervention a) => Max(a.Radius,Sqrt(a.Strength*.65f));

        internal void Erupt(Intervention a)
        {
            Seal();
            Vent=a.Point;
            Opened=fedUntil=world.Seconds;
            fed=0;
            Closed=Opened+a.Duration;
            Rate=a.Strength;
            Jet=Clamp(a.Direction.y,6,300);
            Width=VentWidth(a);
            Vent.y=basin.Height(Vent.x,Vent.z);
        }

        internal void Seal()
        {
            Closed=Min(Closed,world.Seconds);
            FeedVent();
        }

        // Ejected spatter is part of the supplied volume. It stays in flight
        // independently of the active vent, including after stopping or moving it.
        internal struct Clot
        {
            public Vector3 Origin,Velocity;
            public float Born,Volume,Seed;
            internal Vector3 At(float age) => Origin+Velocity*age-Vector3.up*(4.905f*age*age);
        }
        internal struct Landing
        {
            public Vector3 Point,Velocity;
            public float Time,Volume,Seed;
            public bool Wet;
        }
        internal readonly List<Clot> Flight=new List<Clot>(768);
        internal readonly Landing[] Spatter=new Landing[128];
        internal int Impacts;
        public double Supplied { get; private set; }
        public double FlyingLava { get; private set; }
        public double Escaped { get; private set; }
        public double Fallout { get; private set; }
        int volley;

        // The throat swells and narrows, changing the relative proportion of
        // overflow and ballistics without changing the chosen feed rate.
        internal static float Pulse(float age) =>
            .76f+.13f*Sin(age*2.92f)+.075f*Sin(age*7.34f)+.035f*Sin(age*15.1f);

        void FeedVent()
        {
            float end=Min(Closed,world.Seconds);
            if (end<=fedUntil || end<Closed && end-fedUntil<.157f) return;
            float amount=(end-fedUntil)*Rate;
            Supplied+=amount;
            fedUntil=end;
            float pulse=Pulse(end-Opened);
            int count=Min(5,768-Flight.Count);
            float open=OpenFraction();
            if (fed>0) open=Lerp(exposure[(fed-1)%128],open,.27f);
            exposure[fed++%128]=open;
            float eject=count>0 ? amount*open*(.14f+.41f*pulse)*Clamp01(Jet/29) : 0;
            var rand=Unity.Mathematics.Random.CreateFromIndex((uint)(++volley*7919));
            var air=weather.WindAt(Vent);
            float rise=Sqrt(19.62f*Jet);
            for (int j=0;j<count && eject>0;j++)
            {
                float seed=rand.NextFloat(),angle=rand.NextFloat(0,2*PI);
                var radial=new Vector3(Cos(angle),0,Sin(angle));
                var p=Vent+radial*(Width*rand.NextFloat(.14f,.62f));
                p.y=basin.Height(p.x,p.z)+.32f;
                if (basin.Sample(p).Depth>.32f)
                {
                    DepositLava(p,eject/count,Max(1.5f,Width*.39f),1450);
                    continue;
                }
                float lift=rise*(.43f+.57f*pulse)*(.56f+.44f*seed);
                float outward=rand.NextFloat(.27f,1.64f)+Width*2.7f/Max(6,lift);
                var speed=radial*outward+Vector3.ClampMagnitude(air,12)*(.08f+.24f*seed);
                speed.y=lift;
                var clot=new Clot { Born=end,Origin=p,Velocity=speed,Seed=seed,Volume=eject/count };
                FlyingLava+=clot.Volume;
                Flight.Add(clot);
            }
            DepositLava(Vent,amount-eject,Width,1470,1-open);
            Vent.y=basin.Height(Vent.x,Vent.z);
        }

        void Fall()
        {
            for (int j=Flight.Count-1;j>=0;j--)
            {
                var c=Flight[j];
                float age=world.Seconds-c.Born;
                var p=c.At(age);
                bool outside=!Basin.Contains(p.x,p.z);
                if (!outside && p.y>basin.Height(p.x,p.z) &&
                    (c.Velocity.y>9.81f*age || p.y>basin.Sample(p).Level)) continue;
                FlyingLava-=c.Volume;
                Flight[j]=Flight[^1];
                Flight.RemoveAt(Flight.Count-1);
                if (outside) { Escaped+=c.Volume; continue; }
                var contact=basin.Sample(p);
                p.y=contact.Level;
                float radius=Clamp(1.07f+Sqrt(c.Volume)*.94f,1.1f,5.5f);
                float heat=Max(1135,1455-age*18/(.67f+Pow(c.Volume,.333f)));
                Fallout+=DepositLava(p,c.Volume,radius,heat);
                Spatter[Impacts%Spatter.Length]=new Landing { Point=p,Time=world.Seconds,
                    Velocity=c.Velocity-Vector3.up*(9.81f*age),Volume=c.Volume,
                    Seed=c.Seed,Wet=contact.Depth>.05f };
                Impacts++;
                if (contact.Depth>.05f) world.Aeration.Deposit(p,radius,.64f);
            }
        }

        float DepositLava(Vector3 point,float amount,float width,float heat,float submerged=0)
        {
            int cx=RoundToInt(point.x)+Edge,cz=RoundToInt(point.z)+Edge;
            int r=CeilToInt(width);
            float weight=0,total=0;
            for (int pass=0;pass<2;pass++)
            for (int z=Max(1,cz-r);z<=Min(N-2,cz+r);z++)
            for (int x=Max(1,cx-r);x<=Min(N-2,cx+r);x++)
            {
                float w=DistanceWeight((x-cx)*(x-cx)+(z-cz)*(z-cz),width);
                if (w<=0) continue;
                // Uneven lobes on a chilled bed. Slowly migrate the feed
                // through the crust, with identical weights on both passes.
                if (submerged>0)
                {
                    float u=x*.27f+fed*.005f,v=z*.27f-fed*.003f;
                    w*=1+submerged*(PerlinNoise(u,v)-.5f)*1.3f;
                }
                int i=x+z*N;
                if (pass==0) { weight+=w; continue; }
                ref var c=ref Wake(i);
                float added=Max(0,Shift(i,amount*w/weight));
                if (added<=0) continue;
                total+=added;
                PouredRock+=added;
                Flowing+=added;
                c.Liquid+=added;
                c.Heat.Fuel=0;
                if (Chill(i,ref c,added)) continue;
                c.Heat.Temperature=Max(c.Heat.Temperature,heat);
                c.Heat.Moisture=0;
                c.Exposed=1;
                QueueFlow(i,ref c);
            }
            Escaped+=Max(0,amount-total);
            return total;
        }

        // Surface glass forms on contact, including at the leading edge
        // of a flow entering water between two thermal updates.
        bool Chill(int i,ref Cell c,float added)
        {
            if (added<=0 || basin.Water.Cells[i].Depth<=.019f) return false;
            c.Quench=Min(1,c.Quench+Min(.47f,8*added));
            c.Energy+=added*1670;
            c.Steam=1;
            Solidify(i,Position(i),ref c);
            TrackLight(i,ref c);
            Paint(i,ref c);
            c.Slow=false;
            return true;
        }

        int moved;
        Vector2 low,high;

        // One downhill transfer per third second. All cells of an 8 m patch
        // share a phase so the moving bed changes the contact mesh once.
        const int Period=Groups*5;
        readonly List<int>[] liquid=new List<int>[Period];

        void QueueFlow(int i,ref Cell c)
        {
            TrackLight(i,ref c);
            Paint(i,ref c);
            c.Slow=false;
            if (c.Pending || c.Liquid<=0) return;
            c.Pending=true;
            int patch=(i%N>>3)+(i/N>>3)*17;
            (liquid[patch%Period]??=new List<int>()).Add(i);
        }

        void FlowStep()
        {
            var group=liquid[world.Tick%Period];
            if (group==null) return;
            for (int j=group.Count-1;j>=0;j--)
            {
                int i=group[j];
                ref Cell c=ref ground.ElementAt(i);
                if (c.Liquid>=.001f && c.Heat.Temperature>=1120 && basin.Water.Cells[i].Depth<=.019f)
                {
                    Spill(i,ref c);
                    continue;
                }
                c.Pending=false;
                group[j]=group[^1];
                group.RemoveAt(group.Count-1);
            }
        }

        // Molten rock remains part of the physical bed. Only the mobile surface
        // fraction can transfer to a neighbouring column. Solidification stops that flux.
        float Shift(int i,float height)
        {
            int x=i%N,z=i/N;
            if (x<=0 || z<=0 || x>=N-1 || z>=N-1) return 0;
            float amount=world.Terrain.Exchange(x,z,height);
            if (amount==0) return 0;
            var p=Location(i);
            low=moved==0 ? p : Vector2.Min(low,p);
            high=moved==0 ? p : Vector2.Max(high,p);
            moved++;
            ground.ElementAt(i).MaterialHeight=Floor(i);
            return amount;
        }

        void FinishMelt()
        {
            if (moved<=0) return;
            world.Terrain.Include(new EditRegion(low-Vector2.one,high+Vector2.one,moved,0));
            moved=0;
        }

        void Liquefy(Piece p)
        {
            var at=p.Position;
            if (p.Mobile && at.y-basin.Sample(at).Level>Max(p.Size.y*.66f,.46f))
            {
                world.Pieces.Redraw(p);
                return;
            }
            float length=Pow(p.OriginalVolume,1f/3);
            // A brief excursion above the transition can melt only a
            // fraction. Charge the phase change as material leaves the
            // solid, keeping the remaining core and the liquid distinct.
            float fusion=HeatTransfer.Fusion(p.Kind);
            float latent=p.Kind==PieceKind.Metal ? 358 : p.Kind==PieceKind.Glass ? 240 : 570;
            float possible=p.OriginalVolume*Max(0,p.Temperature-fusion)/latent;
            float rate=p.OriginalVolume*Dt/(.24f+.28f*length);
            float amount=Min(Min(p.Volume,rate),possible);
            float last=Min(p.OriginalVolume,Max(.001f,p.OriginalVolume*.024f));
            if (p.Volume-amount<last)
                amount=possible>=p.Volume ? p.Volume : Max(0,p.Volume-last);
            if (amount<1e-7f)
            {
                if (p.HeatChanged) world.Pieces.Redraw(p);
                return;
            }
            float outlet=Max(fusion,p.Temperature-latent*amount/p.OriginalVolume);
            // Pour from the heated face. An intense point source leaves
            // a narrower tongue than a uniformly heated boulder.
            var offset=p.Rotation*((Vector3)p.HotArea-p.TextureOffset);
            float full=Clamp01(Sqrt(p.HotArea.w)/Max(.1f,length));
            var face=Vector3.ClampMagnitude(offset,length*.57f)*(1-.76f*full);
            at.x+=face.x;
            at.z+=face.z;
            float spread=Clamp(Sqrt(p.OriginalVolume/3.91f)*Lerp(.62f,1,full),.93f,17);
            int radius=CeilToInt(spread);
            int cx=RoundToInt(at.x)+Edge,cz=RoundToInt(at.z)+Edge;
            float weight=0;
            for (int pass=0;pass<2;pass++)
            for (int dz=-radius;dz<=radius;dz++)
            for (int dx=-radius;dx<=radius;dx++)
            {
                if (cx+dx<=0 || cx+dx>=N-1 || cz+dz<=0 || cz+dz>=N-1) continue;
                float w=DistanceWeight(dx*dx+dz*dz,spread);
                if (w<=0) continue;
                int i=cx+dx+(cz+dz)*N;
                // The centre of each column is unmodified until its own pass.
                // Deposit only below the source and favour the lower side of the slope.
                float h=basin.Height(cx+dx-Edge,cz+dz-Edge);
                float drop=at.y-h;
                w*=Clamp01((drop+.21f)/Max(.41f,p.Size.y*.49f))*
                    Clamp01(1.33f-Max(0,drop-p.Size.y)*.93f/spread);
                if (w<=0) continue;
                if (pass==0) { weight+=w; continue; }
                ref Cell c=ref Wake(i);
                float volume=Max(0,Shift(i,amount*(w/weight)));
                c.Liquid+=volume;
                PouredRock+=volume;
                Flowing+=volume;
                if (Chill(i,ref c,volume)) continue;
                QueueFlow(i,ref c);
                c.Exposed=Clamp01(c.Exposed+volume*7);
                float mixed=Lerp(c.Heat.Temperature,outlet,Clamp01(volume/(.006f+c.Liquid)));
                c.Heat.Temperature=Max(c.Heat.Temperature,mixed);
                c.Heat.Fuel=0;
                c.Heat.Moisture=0;
            }
            if (weight<=0)
            {
                if (p.Attached) world.Dynamics.Release(p);
                return;
            }
            if (p.OriginalVolume==p.Volume)
                world.Events.Add(Occurrence.Melt,at,Vector3.down,spread,p.Temperature,p.Id,Vector3.up);
            p.Temperature=outlet;
            p.Steam=0;
            if (amount>=p.Volume) world.Dynamics.Remove(p);
            else
            {
                if (p.Attached) world.Dynamics.Release(p);
                p.Shrink(amount);
                world.Pieces.Redraw(p);
            }
        }

        void Solidify(int i,Vector3 at,ref Cell c)
        {
            float volume=c.Liquid;
            c.Crust=Clamp01(c.Crust+volume*17);
            c.Liquid=0;
            c.Exposed=0;
            c.MaterialHeight=Floor(i);
            Flowing-=volume;
            Hardened+=volume;
            if (volume>.019f)
                world.Events.Add(Occurrence.Harden,at,default,.62f,volume*430);
        }

        void Pool(int i,Vector3 p,ref Cell c,float dt)
        {
            if (c.Heat.Temperature>1495)
            {
                float energy=c.Heat.Temperature-1495;
                float volume=Min(Max(0,.41f-c.Liquid),energy*.0012f);
                if (volume>0)
                {
                    c.Heat.Temperature-=volume*710;
                    if (c.Liquid==0) world.Events.Add(Occurrence.Melt,p,Vector3.zero,.59f,energy*21);
                    c.Liquid+=volume;
                    FusedBed+=volume;
                    c.Exposed=Clamp01(c.Exposed+volume*8);
                    c.Heat.Moisture=0;
                    c.Heat.Fuel=0;
                    Flowing+=volume;
                }
            }
            if (c.Liquid<=0) return;
            if (c.Heat.Temperature<1120 || c.Liquid<.001f)
            {
                Solidify(i,p,ref c);
                return;
            }
            c.Exposed*=Max(0,1-.93f*dt);
            QueueFlow(i,ref c);
        }

        void Spill(int i,ref Cell c)
        {
            float height=Floor(i);
            int dest=-1;
            float difference=.016f;
            int x=i%N,z=i/N;
            for (int d=0;d<4;d++)
            {
                int nx=x+(d==0 ? -1 : d==1 ? 1 : 0);
                int nz=z+(d==2 ? -1 : d==3 ? 1 : 0);
                if (nx<=0 || nz<=0 || nx>=N-1 || nz>=N-1) continue;
                float dh=height-Floor(nx+nz*N);
                if (dh<=difference) continue;
                difference=dh;
                dest=nx+nz*N;
            }
            if (dest<0) return;
            float flux=Min(Min(c.Liquid*.41f,difference*.27f),.28f);
            if (flux<.0045f) return;
            float removed=Clamp(-Shift(i,-flux),0,c.Liquid);
            if (removed<=0) return;
            float deposit=Max(0,Shift(dest,removed));
            if (removed>deposit+.00001f) Shift(i,removed-deposit);
            deposit=Min(removed,deposit);
            if (deposit<=0) return;
            ref Cell other=ref Wake(dest);
            c.Liquid-=deposit;
            TrackLight(i,ref c);
            Paint(i,ref c);
            c.Crust=Clamp01(c.Crust+deposit*4);
            float t=other.Liquid;
            other.Liquid+=deposit;
            if (Chill(dest,ref other,deposit)) return;
            QueueFlow(dest,ref other);
            other.Exposed=Clamp01(other.Exposed+deposit*3.6f);
            // Mix liquid with liquid. A thin edge loses more heat to the
            // bed, without repeatedly diluting the front with cold rock.
            float loss=14+58/(1+24*deposit);
            other.Heat.Temperature=Lerp(other.Heat.Temperature,Max(1020,c.Heat.Temperature-loss),
                deposit/other.Liquid);
            other.Heat.Fuel=0;
            if (t==0 && other.Heat.Moisture>.32f) other.Steam=1;
            other.Heat.Moisture=0;
        }
    }
}
