using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace EarthSandbox
{
    // Optional diagnostics sampled once per simulated second. Kept outside
    // normal play and the frame loop for release performance runs.
    internal sealed class LoadSample
    {
        struct Group
        {
            public int Live, Attached, Awake, Driven, Fragment, Heating, Wet, Out, Slow;
            public double Volume, Mass;
        }

        readonly StringBuilder rows=new StringBuilder(
            "tick,kind,live,attached,awake,fast,split,heated,wet,outside,slow,volume,mass,events,hot,flames,torches,heating,passive,liquid,steam,source,ash\n");
        readonly Group[] groups=new Group[Enum.GetNames(typeof(PieceKind)).Length+1];
        long next;

        public void Sample(Experiment w)
        {
            if (w.Tick<next) return;
            next=(w.Tick/60+1)*60;
            Array.Clear(groups,0,groups.Length);
            foreach (var p in w.Pieces.All)
            {
                if (p.Removed) continue;
                ref var group=ref groups[p.Bough ? groups.Length-1 : (int)p.Kind];
                group.Live++;
                if (p.Attached) group.Attached++;
                if (p.Heated) group.Heating++;
                if (p.Fragment) group.Fragment++;
                if (!p.Mobile || p.Body.IsSleeping()) continue;
                group.Awake++;
                var pos=p.Position;
                if (!Basin.Contains(pos.x,pos.z)) group.Out++;
                if (p.InWater || p.Submerged>0) group.Wet++;
                if (p.Body.linearVelocity.sqrMagnitude>4) group.Driven++;
                else if (p.Body.linearVelocity.sqrMagnitude<.09f) group.Slow++;
                group.Volume+=p.Volume;
                group.Mass+=p.Mass;
            }
            int passive=0,liquid=0,steam=0,source=0,ash=0;
            foreach (int k in w.Thermal.Marks)
            {
                var c=w.Thermal.Field(k);
                if (!c.Active) continue;
                if (c.Slow) passive++;
                if (c.Liquid>0) liquid++;
                if (c.Steam>0 || c.Vapour>0) steam++;
                if (c.Energy!=0) source++;
                if (c.Heat.Fuel<=0) ash++;
            }
            for (int i=0;i<groups.Length;i++)
            {
                var g=groups[i];
                if (g.Live==0) continue;
                string kind=i==groups.Length-1 ? "Bough" : ((PieceKind)i).ToString();
                rows.AppendFormat(CultureInfo.InvariantCulture,
                    "{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11:F2},{12:F1},{13},{14},{15},{16},{17},{18},{19},{20},{21},{22}\n",
                    w.Tick,kind,g.Live,g.Attached,g.Awake,g.Driven,g.Fragment,g.Heating,g.Wet,g.Out,g.Slow,g.Volume,g.Mass,
                    w.Events.Count,w.Thermal.Active,w.Thermal.Burning,w.Thermal.LitPieces,w.Thermal.Heated.Count,
                    passive,liquid,steam,source,ash);
            }
        }

        public override string ToString() => rows.ToString();
    }
}
