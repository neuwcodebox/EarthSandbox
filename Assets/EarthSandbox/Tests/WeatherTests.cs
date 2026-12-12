using NUnit.Framework;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class WeatherTests
    {
        [Test]
        public void ALocalGustReachesLeavesBeforeTheLongerWaves()
        {
            using var b = new Basin(WorldOptions.Default);
            using var air = new Weather(b);
            var lake = b.Lake;
            int cell = Weather.Index(lake.x,lake.z);
            float x = air.At(lake).x;
            air.Wind(lake,18,new Vector2(-32,1),4);
            for (int tick=1;tick<=8;++tick) air.Step(tick,SimulationClock.StepSeconds);
            float leaves = air.At(lake).x;
            float waves = air.WaterWind[cell].x;
            Assert.Less(leaves,0);
            Assert.Greater(waves,leaves);
            Assert.Greater(air.At(b.Mouth).x,0);
            for (int tick=9;tick<=90;++tick) air.Step(tick,SimulationClock.StepSeconds);
            Assert.Less(air.WaterWind[cell].x,0);
            TestContext.WriteLine($"background {x:F2}, 133ms air {leaves:F2}, waves {waves:F2}, 1500ms waves {air.WaterWind[cell].x:F2} m/s");
        }

        [Test]
        public void AShowerLeavesAWetFootprintAndAddsAccountedWater()
        {
            using var b = new Basin(WorldOptions.Default);
            using var air = new Weather(b);
            double initial = b.Water.Volume();
            var anchor = b.Height(b.Pier.x,b.Pier.z);
            air.Shower(b.Lake,23,1,4);
            for (int t=1;t<=135;t++) air.Step(t,SimulationClock.StepSeconds);
            Assert.Greater(air.At(b.Lake).w,.5);
            Assert.Greater(air.At(b.Lake).z,air.At(b.Mouth).z+.4f);
            Assert.AreEqual(0,air.At(b.Mouth).w);
            Assert.Greater(air.RainVolume,0);
            Assert.AreEqual(air.RainVolume,b.Water.Volume()-initial,.0001);
            Assert.AreEqual(anchor,b.Height(b.Pier.x,b.Pier.z));
            for (int t=136;t<=265;t++) air.Step(t,SimulationClock.StepSeconds);
            Assert.Zero(air.At(b.Lake).w);
            Assert.Greater(air.At(b.Lake).z,.5);
            TestContext.WriteLine($"water {air.RainVolume:F5} m3, residual film {air.At(b.Lake).z:F3}");
        }
    }
}
