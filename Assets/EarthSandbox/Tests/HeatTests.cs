using NUnit.Framework;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class HeatTests
    {
        static void Run(ref HeatState s,int steps,float power=0,float rain=0,float immersion=0)
        {
            const float dt=1f/15;
            for (int i=0;i<steps;i++)
                HeatTransfer.Advance(ref s,dt*power,dt,290,.5f,2.5f,rain,immersion,20);
        }

        [Test]
        public void WaterDelaysIgnitionAtTheSameFlux()
        {
            var dry=new HeatState(290,.06f);
            var wet=new HeatState(290,.95f);
            Run(ref dry,52,HeatTransfer.Hot);
            Run(ref wet,52,HeatTransfer.Hot);
            Assert.IsTrue(dry.Burning);
            Assert.Greater(dry.Char,0);
            Assert.IsFalse(wet.Burning);
            Assert.Greater(wet.Moisture,0);
            Assert.AreEqual(HeatTransfer.Boiling,wet.Temperature,.03f);
            Run(ref wet,60,HeatTransfer.Hot);
            Assert.IsTrue(wet.Burning);
        }

        [Test]
        public void DryHotRockCannotSupplyItsOwnSteam()
        {
            var rock=new HeatState(830,0,0);
            float steam=0;
            for (int i=0;i<30;i++)
                steam+=HeatTransfer.Advance(ref rock,0,1f/15,290,.6f,1.2f,0,0,0);
            Assert.Greater(rock.Temperature,HeatTransfer.Boiling);
            Assert.AreEqual(0,steam);
            Assert.AreEqual(0,rock.Moisture);
            steam=HeatTransfer.Advance(ref rock,0,1f/15,290,.6f,1.2f,.5f,0,0);
            Assert.Greater(steam,0);
        }

        [TestCase(1,0)]
        [TestCase(0,1)]
        public void QuenchRetainsCharAndResidualHeat(float rain,float immersion)
        {
            var hot=new HeatState(290,.12f);
            Run(ref hot,64,HeatTransfer.Hot);
            float initial=hot.Char;
            Assert.IsTrue(hot.Burning);
            Run(ref hot,9,0,rain,immersion);
            Assert.IsFalse(hot.Burning);
            Assert.GreaterOrEqual(hot.Char,initial);
            Assert.Greater(hot.Temperature,300);
            float warm=hot.Temperature;
            Run(ref hot,100,0,rain,immersion);
            Assert.Less(hot.Temperature,warm);
            Assert.IsFalse(hot.Burning);
        }

        [Test]
        public void ConsumedFuelCannotReignite()
        {
            var s=new HeatState(290,.12f);
            Run(ref s,63,HeatTransfer.Hot);
            Run(ref s,1000);
            Assert.AreEqual(0,s.Fuel,.001f);
            Assert.AreEqual(1,s.Char,.001f);
            Assert.IsFalse(s.Burning);
            float cold=s.Temperature;
            Run(ref s,100,HeatTransfer.Hot);
            Assert.Greater(s.Temperature,cold);
            Assert.IsFalse(s.Burning);
        }

        [Test]
        public void PassiveHeatingCannotStartASelfSustainingMelt()
        {
            const float t=876;
            float received=0;
            for (int i=0;i<40;i++) received+=HeatTransfer.Incident(212,1850,t,received);
            Assert.Less(t+received,HeatTransfer.Fusion(PieceKind.Glass));
            Assert.AreEqual(0,HeatTransfer.Incident(80,820,t,0));
            Assert.AreEqual(0,HeatTransfer.Incident(80,t,t,0));
        }

        [Test]
        public void WindAndSlopeChangeSpreadWithoutCreatingHeat()
        {
            var calm=new HeatState(290,.16f);
            for (int i=0;i<450;i++)
                HeatTransfer.Advance(ref calm,0,1f/15,290,.34f,34,0,0,22);
            Assert.AreEqual(290,calm.Temperature);
            Assert.IsFalse(calm.Burning);
            float downwind=HeatTransfer.Spread(Vector2.right,Vector2.right*6,0);
            float upwind=HeatTransfer.Spread(Vector2.left,Vector2.right*6,0);
            Assert.Greater(downwind,upwind);
            Assert.Greater(HeatTransfer.Spread(Vector2.up,Vector2.zero,.4f),
                HeatTransfer.Spread(Vector2.up,Vector2.zero,-.4f));
        }
    }
}
