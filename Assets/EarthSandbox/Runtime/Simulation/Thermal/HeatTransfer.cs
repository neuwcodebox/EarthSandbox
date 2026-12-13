using System;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    [Serializable]
    public struct HeatState
    {
        public float Temperature, Moisture, Fuel, Char, Flame;

        public HeatState(float kelvin,float wet,float fuel=1)
        {
            Temperature=kelvin;
            Moisture=wet;
            Fuel=fuel;
            Char=Flame=0;
        }

        public bool Burning => Flame>.025f;
    }

    public static class HeatTransfer
    {
        public const float Boiling=373.15f,Freezing=273.15f;
        public const float Evaporation=912, Ignition=532;
        public const float Hot=238, Cold=-248;

        /// <summary>Input is the temperature rise an inert dry reference mass would receive
        /// this step. Free water consumes a finite part of the heat before the solid warms.</summary>
        public static float Advance(ref HeatState s,float input,float dt,float ambient,float humidity,
            float wind,float rain,float immersed,float secondsToBurn,float conductivity=1)
        {
            float water=Clamp01(immersed);
            float supply=rain*.48f+water*3.7f;
            s.Moisture=Clamp01(s.Moisture+supply*dt);
            float flame=s.Flame;
            float ventilation=Clamp01(.69f+wind*.061f);
            float oxygen=ventilation*(1-water)*(1-.91f*rain);
            float exchange=.038f+.0067f*Min(16,wind)+.89f*rain+2.52f*water;
            float heat=(Min(1104,s.Temperature)-ambient)*exchange;
            float delta=input*conductivity+dt*(flame*oxygen*255-heat);
            float kelvin=Clamp(s.Temperature+delta,174,2670);
            float evaporated=0;
            if (kelvin>Boiling && s.Moisture>0)
            {
                evaporated=Min(s.Moisture,(kelvin-Boiling)/Evaporation);
                kelvin-=Evaporation*evaporated;
                s.Moisture=Max(0,s.Moisture-evaporated);
            }
            else if (supply<=0 && kelvin>=ambient-2 && kelvin<Boiling)
            {
                float rate=(.0018f+.00036f*wind)*(1-.59f*humidity);
                s.Moisture=MoveTowards(s.Moisture,.028f+.092f*humidity,rate*dt);
            }
            if (secondsToBurn>0)
            {
                float threshold=s.Flame>.11f ? 442 : Ignition;
                bool active=s.Fuel>.0001f && kelvin>=threshold && s.Moisture<.089f && oxygen>.22f;
                float target=active ? Clamp01(.22f+(kelvin-threshold)*.0056f)*Clamp01(s.Fuel*12) : 0;
                s.Flame=MoveTowards(s.Flame,target,dt*(active ? 2.15f : 3.65f));
                float burnt=Min(s.Fuel,s.Flame*(.72f+.43f*oxygen)*dt/secondsToBurn);
                s.Fuel=Max(0,s.Fuel-burnt);
                s.Char=Clamp01(s.Char+1.42f*burnt);
                kelvin=Min(kelvin,1164+42*ventilation);
            }
            else s.Flame=0;
            s.Temperature=kelvin;
            return evaporated;
        }

        public static float BurnTime(Piece p)
        {
            if (!p.Wood) return 0;
            if (p.Bough) return 8;
            if (p.Kind==PieceKind.Tree) return Clamp(17+38*p.Size.x,22,41);
            return Clamp(9+Min(p.Size.x,Min(p.Size.y,p.Size.z))*68,11,45);
        }

        public static float Fusion(PieceKind kind) => kind switch
        {
            PieceKind.Glass=>1233, PieceKind.Metal=>1710, PieceKind.Ice=>Freezing,
            PieceKind.Rock or PieceKind.Shingle or PieceKind.Clod or PieceKind.Concrete=>1495,
            _=>float.PositiveInfinity
        };

        // Passive neighbours only exchange a fraction of the remaining gradient.
        // Even when surrounded they cannot reach the source's internal temperature.
        public static float Incident(float supply,float hot,float cold,float pending)
        {
            float headroom=Min(1080,hot-16)-cold-Max(pending,0);
            return Min(supply,.27f*Max(0,headroom));
        }

        public static float Spread(Vector2 offset,Vector2 wind,float climb)
        {
            float speed=wind.magnitude;
            float flow=Vector2.Dot(offset,wind)/(1.7f+speed);
            return Spread(flow,climb);
        }

        internal static float Spread(float flow,float climb) =>
            Clamp(1+flow*.96f+Clamp(climb,-1,1)*.55f,.12f,2.27f);
    }
}
