using Unity.Mathematics;
using UnityEngine;
using static System.Math;

namespace EarthSandbox
{
    /// <summary>Tangent frame at the basin, metres relative to mean sea level. All integration
    /// stays in double precision, including the distance to Earth's centre.</summary>
    public struct Flight
    {
        public const double Earth=6371000, Top=100000, Density=3250, Dust=.038;
        const double Latent=6.4e6, Drag=.96;
        internal double3 Centre,Velocity;
        internal int Splits,LastWake;
        public int Number, Parent;
        public double Mass, Pressure, Watts, Ablated, Work, Age, Born;
        public bool Submerged;
        public readonly bool Primary => Parent<0;
        public readonly Vector3 Position => Vector(Centre);
        public readonly Vector3 Motion => Vector(Velocity);
        public readonly double Speed => math.length(Velocity);
        public readonly double Energy => .5*Mass*math.lengthsq(Velocity);
        // Fraction of residual kinetic work available to a sharp compression.
        // Use excess specific energy above sonic speed, independent of launch size.
        public readonly float Compression(float sound)
        {
            double excess=Max(0,math.lengthsq(Velocity)-sound*sound);
            return (float)(excess/(excess+9*sound*sound));
        }

        // Proxy for incandescent material: specific work compared with the
        // heat needed for a large temperature rise in rock (~1 MJ/kg).
        public readonly float Glow => Mathf.SmoothStep(0,1,
            Mathf.InverseLerp(.42e6f,3.6e6f,(float)(.5*math.lengthsq(Velocity))));

        public readonly double Height => Altitude(Centre);
        public readonly double Radius => Size(Mass);
        public readonly double Strength => Splits==0 ? 1.45e6 : Splits==1 ? 8.7e6 : double.PositiveInfinity;

        internal static double3 Double(Vector3 v) => new double3(v.x,v.y,v.z);
        internal static Vector3 Vector(double3 v) => new Vector3((float)v.x,(float)v.y,(float)v.z);
        internal static double Altitude(double3 p) => math.length(p+new double3(0,Earth,0))-Earth;
        static double Size(double mass) => Pow(Max(0,mass)*(3/(4*PI*Density)),1.0/3);

        // Log-linear interpolation in 10 km layers, with a finite scale height above 80 km.
        static readonly double[] Profile={1.225,.414,.0889,.0184,.004,.00103,.00031,.000083,.0000185};
        public static double Air(double height)
        {
            double k=Max(0,height*.0001);
            int i=Min(7,(int)k);
            return Profile[i]*Pow(Profile[i+1]/Profile[i],k-i);
        }

        public static Vector3 Direction(Vector3 heading,float tilt)
        {
            heading.y=0;
            float angle=Mathf.Deg2Rad*Mathf.Clamp(tilt,1,90);
            return (heading.normalized*Mathf.Cos(angle)+Vector3.down*Mathf.Sin(angle)).normalized;
        }

        public static Flight Launch(Vector3 end,Vector3 direction,float radius,float kmPerSecond)
        {
            var aim=Double(end);
            var v=math.normalizesafe(Double(direction),new double3(0,-1,0));
            var origin=aim+new double3(0,Earth,0);
            double projection=math.dot(origin,v);
            double path=projection+Sqrt(projection*projection+(Earth+Top)*(Earth+Top)-math.lengthsq(origin));
            return new Flight
            {
                Parent=-1, Centre=aim-v*path, Velocity=v*(Max(.1,kmPerSecond)*1000),
                Mass=4*PI/3*radius*radius*radius*Density
            };
        }

        // Small parcels heat through more readily. The hot boundary layer and stripped,
        // entrained debris are lumped into the work deposited in the surrounding medium.
        public void Advance(double dt,Vector3 wind)
        {
            double3 radial=Centre+new double3(0,Earth,0);
            double distance=math.length(radial);
            double3 gravity=radial*(-9.80665*Earth*Earth/(distance*distance*distance));
            double3 relative=Velocity-Double(wind)+gravity*(.5*dt);
            double speed=math.length(relative);
            double radius=Radius;
            // Density varies markedly over a long path. Use the middle of
            // this interval for drag and its end for the fracture criterion.
            double halfHeight=distance-Earth+math.dot(radial,Velocity)*(.5*dt/distance);
            double density=Submerged ? 998 : Air(halfHeight);
            double thrust=.5*density*speed*speed*PI*radius*radius;
            double ratio=thrust*Drag*dt/Max(.0001,Mass*speed);
            double after=speed/(1+ratio);
            double transfer=Submerged ? .035 : .034+.18/(1+radius*radius*9);
            if (!Submerged && ratio>1e-7)
            {
                // With erosion, area/mass grows as the inverse of radius.
                // Estimate it halfway through the step from the trial loss.
                double loss=transfer*(speed*speed-after*after)/(2*Latent*Drag);
                double midRadius=radius*Exp(-loss/6);
                ratio*=radius/midRadius;
                after=speed/(1+ratio);
                transfer=.034+.18/(1+midRadius*midRadius*9);
            }
            double mass=Mass*Exp(-transfer*(speed*speed-after*after)/(2*Latent*Drag));
            double power=.5*Max(0,Mass*speed*speed-mass*after*after);
            Watts=power/Max(1e-12,dt);
            Work+=power;
            Ablated+=Mass-mass;
            Mass=mass;
            double3 next=relative/(1+ratio)+gravity*(.5*dt)+Double(wind);
            Centre+=(Velocity+next)*(.5*dt);
            Velocity=next;
            Pressure=.5*(Submerged ? 998 : Air(Height))*math.lengthsq(Velocity-Double(wind));
            Age+=dt;
        }

        // Locate the first change of regime inside this step. The caller
        // continues the unspent time with the smaller body or its children.
        internal void AdvanceToChange(ref double step,Vector3 wind)
        {
            var start=this;
            Advance(step,wind);
            if (Submerged || !CanBreak && Mass>Dust) return;
            double low=0,high=step;
            for (int i=0;i<14;i++)
            {
                var trial=start;
                double mid=(low+high)*.5;
                trial.Advance(mid,wind);
                if (trial.CanBreak || trial.Mass<=Dust) { high=mid; this=trial; }
                else low=mid;
            }
            step=high;
        }

        internal bool CanBreak => Primary && !Submerged && Mass>.8 && Pressure>Strength;
        internal double Shed()
        {
            double each=Mass*(Splits==0 ? .102 : .071);
            Mass-=2*each;
            Splits++;
            return each;
        }

        internal readonly Flight Chip(double amount,int id,int side)
        {
            var right=math.normalizesafe(math.cross(Velocity,new double3(0,1,0)),new double3(1,0,0));
            var tangent=math.normalize(math.cross(Velocity,right));
            double yaw=Number*1.654+Splits*1.07;
            double3 away=(right*Cos(yaw)+tangent*Sin(yaw))*side;
            double spread=Min(67,Sqrt(Pressure/Density)*.75);
            return new Flight
            {
                Number=id,Parent=Number,Mass=amount,Centre=Centre+away*(Radius+Size(amount)),
                Velocity=Velocity+away*spread,Watts=Watts*.12,Born=Born+Age
            };
        }

        // A launch sight solves the entry line only. Aiming has no effect on an existing body.
        // Integrate the predicted leading fragment over a mean wind, without sampling future terrain.
        internal static Flight Sight(Intervention a,Weather weather)
        {
            Vector3 ray=a.Direction.normalized;
            if (ray.y>-.01f) ray=Vector3.down;
            Vector3 target=a.Point+Vector3.up*a.Radius;
            Vector3 end=target;
            for (int pass=0;pass<2;pass++)
            {
                Flight f=Launch(end,ray,a.Radius,a.Strength);
                while (f.Centre.y>target.y && f.Mass>Dust && f.Age<160)
                {
                    double dt=Min(.05,95/Max(5,f.Speed));
                    f.AdvanceToChange(ref dt,weather.WindAt(f.Position));
                    if (f.CanBreak) f.Shed();
                }
                if (f.Mass<=Dust || f.Centre.y>target.y) break;
                var actual=f.Position+f.Motion*((target.y-f.Position.y)/(float)Min(-.1,f.Velocity.y));
                end.x+=target.x-actual.x;
                end.z+=target.z-actual.z;
            }
            return Launch(end,ray,a.Radius,a.Strength);
        }
    }
}
