using NUnit.Framework;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class WeatherTests
    {
        [Test]
        public void AChangingGustReachesLeavesThenSuspendedDustThenOpenWater()
        {
            using var b = new Basin(WorldOptions.Default);
            using var air = new Weather(b);
            var lake = b.Lake;
            int cell = Weather.Index(lake.x,lake.z);
            float x = air.At(lake).x;
            var log=new Signals(b,air);
            log.Add(Occurrence.Excavate,lake,Vector3.zero,3,120);
            air.Wind(lake,18,new Vector2(-32,1),4);
            for (int tick=1;tick<=8;++tick) air.Step(tick,SimulationClock.StepSeconds);
            float leaves = air.At(lake).x;
            float waves = air.WaterWind[cell].x;
            float dust = air.DustVelocity(lake).x;
            Assert.Less(leaves,0);
            Assert.Greater(dust,leaves);
            Assert.Greater(waves,dust);
            Assert.Greater(log[0].Wind.x,0);
            Assert.Greater(air.Drift(log[0]).x,0);
            Assert.Greater(air.At(b.Mouth).x,0);
            for (int tick=9;tick<=90;++tick) air.Step(tick,SimulationClock.StepSeconds);
            Assert.Less(air.WaterWind[cell].x,0);
            Assert.Less(air.Drift(log[0]).x,-1);
            TestContext.WriteLine($"background {x:F2}, 133ms air {leaves:F2}, dust {dust:F2}, waves {waves:F2}, 1500ms waves {air.WaterWind[cell].x:F2} m/s, drift {air.Drift(log[0]).x:F3}m");
        }

        [TestCase(1729,1)]
        [TestCase(4283,-1)]
        public void APassingShowerLandsDownwindOfTheCloud(int seed,int sign)
        {
            var options=WorldOptions.Default;
            options.Seed=seed;
            using var b = new Basin(options);
            using var air = new Weather(b);
            air.Shower(b.Lake,28,1,5);
            air.Wind(b.Lake,68,new Vector2(sign*29,0),4);
            for (int tick=1;tick<=143;++tick) air.Step(tick,SimulationClock.StepSeconds);
            float sum=0,total=0;
            for (int i=0;i<air.Air.Length;i++)
            {
                sum+=(i%Weather.N*Weather.Interval-Basin.Radius)*air.Air[i].w;
                total+=air.Air[i].w;
            }
            Assert.Greater(total,1);
            float offset=sum/total-air.State.Cloud.x;
            Assert.Greater(sign*offset,5);
            TestContext.WriteLine($"seed {seed} cloud {air.State.Cloud.x:F2} m, rain {sum/total:F2} m, offset {offset:F2} m");
        }

        [TestCase(1)]
        [TestCase(-1)]
        public void ReversingTheWindChangesWhichSlopeIsSheltered(int sign)
        {
            using var b=new Basin(WorldOptions.Default);
            const int half=(Basin.GroundSide-1)/2;
            for (int z=-60;z<=60;z++)
            for (int x=-80;x<=80;x++)
                b.Ground[half+x+(half+z)*Basin.GroundSide]=Mathf.Max(0,12-.75f*Mathf.Abs(x));
            using var air=new Weather(b);
            air.Set(new Vector2(sign*15,0),.3f,0);
            for (int tick=1;tick<=240;++tick) air.Step(tick,SimulationClock.StepSeconds);
            float crest=sign*air.At(Vector3.zero).x;
            float lee=sign*air.At(Vector3.right*(8*sign)).x;
            float face=sign*air.At(Vector3.left*(8*sign)).x;
            Assert.Greater(crest,2*lee);
            Assert.Greater(face,2*lee);
            TestContext.WriteLine($"flow {sign} uphill {face:F2}, ridge {crest:F2}, lee {lee:F2} m/s");
        }

        [Test]
        public void ExtremeRainAddsWaterBeyondSaturatedAppearance()
        {
            using var b=new Basin(WorldOptions.Default);
            using var air=new Weather(b);
            var site=b.Lake;
            int k=Basin.Cell(site.x,site.z);
            float initial=b.Water.Cells[k].Depth;
            air.Shower(site,64,1,4);
            for(int t=1;t<=60;t++) air.Step(t,SimulationClock.StepSeconds);
            float normal=b.Water.Cells[k].Depth;
            air.Shower(site,64,24,4);
            for(int t=61;t<=120;t++) air.Step(t,SimulationClock.StepSeconds);
            Assert.AreEqual(1,air.At(site).w);
            Assert.That(b.Water.Cells[k].Depth-normal,Is.GreaterThan(20*(normal-initial)));
            Assert.That(normal,Is.GreaterThan(initial));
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
