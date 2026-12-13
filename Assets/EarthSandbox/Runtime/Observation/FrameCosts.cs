using System;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace EarthSandbox
{
    // Wall-clock time on the thread driving an instrumented Player. Includes waits
    // for jobs, never adds CPU and GPU time. One frame may contain several steps.
    internal enum Stage
    {
        Input, Weather, Entry, Heating, Aerosols, Heat, Erosion, Pressure, Waves, Roots, Tiles, Bed, Support,
        PreWater, Buoyancy, Crowns, PhysX, HullPose, Occupation, WetFace, Rest, Displacement, Contacts, Flow, Camera,
        Display, Hud,
        // A breakdown of Display. These columns are already in its total.
        Listener, Surface, Trees, Atmosphere, Bolide, Particles, GroundCover,
        // Components of the particle batch. Included in both Particles and Display.
        Ejecta, Fire, PlumeHits, Foam
    }

    internal sealed class FrameCosts
    {
        static readonly string[] Names=Enum.GetNames(typeof(Stage));
        readonly long[] ticks=new long[Names.Length];
        long then;
        public double UpdateStart,Rendering,Rendered;

        public void Begin()
        {
            Array.Clear(ticks,0,ticks.Length);
            then=Stopwatch.GetTimestamp();
        }

        public void Mark(Stage stage)
        {
            long now=Stopwatch.GetTimestamp();
            ticks[(int)stage]+=now-then;
            if (stage>=Stage.Listener) ticks[(int)Stage.Display]+=now-then;
            if (stage>=Stage.Ejecta) ticks[(int)Stage.Particles]+=now-then;
            then=now;
        }

        public void Header(StringBuilder csv)
        {
            foreach (string s in Names) csv.Append(',').Append(s).Append("Ms");
        }

        public void Append(StringBuilder csv)
        {
            for (int i=0;i<ticks.Length;i++)
                csv.Append(',').Append((ticks[i]*(1000.0/Stopwatch.Frequency)).ToString("F4",CultureInfo.InvariantCulture));
        }
    }
}
