using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class EntryTests
    {
        [Test]
        public void AShallowEntryStartsOnTheUpperSphere()
        {
            var f=Flight.Launch(Vector3.zero,Flight.Direction(Vector3.right,16),2,16);
            Assert.That(f.Height,Is.EqualTo(100000).Within(.001));
            Assert.That(f.Position.y,Is.LessThan(95000));
            double initial=f.Energy;
            for (int i=0;i<100;i++) f.Advance(.01,Vector3.zero);
            Assert.That(f.Height,Is.LessThan(100000));
            Assert.That(f.Work,Is.GreaterThan(0));
            Assert.That(f.Energy+f.Work,Is.GreaterThan(initial));
            Assert.That(Flight.Air(20000),Is.LessThan(Flight.Air(3000)));
        }

        static List<Crossing> Follow(Basin b,Weather w,Intervention action,float raise=0)
        {
            var path=new FlightPath(b,w);
            var changes=new List<Crossing>();
            path.Launch(action,0);
            for (int i=1;i<=1800 && path.Active.Count>0;i++)
            {
                if (raise!=0 && i==20) new Earthworks(b).Stroke(action.Point,null,18,raise);
                path.Step(i/60d);
                changes.AddRange(path.Changes);
                Assert.That(path.Error,Is.EqualTo(0).Within(.00001));
                Assert.That(path.Orbiting,Is.GreaterThanOrEqualTo(0));
            }
            Assert.That(path.AirWork,Is.GreaterThan(0));
            Assert.That(path.WakeCount,Is.GreaterThan(0));
            Assert.That(path.Heads,Is.Zero);
            return changes;
        }

        [Test]
        public void ReleasedTrailDriftsContinuouslyThroughTheJetAndWindChange()
        {
            using var basin=new Basin(WorldOptions.Default);
            using var air=new Weather(basin);
            var path=new FlightPath(basin,air);
            path.Launch(new Intervention(Tool.Entry,basin.Lake,2,13)
                { Direction=Flight.Direction(new Vector3(1,0,-.25f),53) },0);
            int next=0,joins=0;
            var tail=new Dictionary<int,TrainPoint>();
            float upper=0,jet=0,lower=0;
            for (int tick=1;tick<=655;tick++)
            {
                if (tick==505) air.Set(new Vector2(-6,3),.41f,0);
                air.Step(tick,1/60f);
                path.Step(tick/60d);
                for (;next<path.WakeCount;next++)
                {
                    var q=path.Wake(next);
                    if (tail.TryGetValue(q.Body,out var a) && a.Time==q.A.Time)
                    {
                        // At 20 s of drift an initially small wind jump can leave a large tear.
                        var p=a.Position+20*a.Wind;
                        var b=q.A.Position+20*q.A.Wind;
                        Assert.That(Vector3.Distance(p,b),Is.LessThan(.002f));
                        joins++;
                    }
                    tail[q.Body]=q.B;
                    if (q.Body!=1) continue;
                    if (q.B.Position.y<=38000 && q.A.Position.y>38000) upper=q.B.Wind.x;
                    if (q.B.Position.y<=11000 && q.A.Position.y>11000) jet=q.B.Wind.x;
                    if (q.B.Position.y<=1000 && q.A.Position.y>1000) lower=q.B.Wind.x;
                }
            }
            Assert.That(joins,Is.GreaterThan(100));
            Assert.That(upper,Is.Positive);
            Assert.That(jet,Is.GreaterThan(upper));
            Assert.That(lower,Is.Negative);
        }

        [Test]
        public void DeceleratedStoneKeepsContactEnergyWithoutAnExplosiveFlash()
        {
            using var basin=new Basin(WorldOptions.Default);
            using var air=new Weather(basin);
            var events=Follow(basin,air,new Intervention(Tool.Entry,basin.Lake,.5f,13)
                { Direction=Flight.Direction(Vector3.right,53) });
            var wet=events.Find(c=>c.Body.Primary && c.Kind==Arrival.Water);
            Assert.That(wet.Body.Energy,Is.GreaterThan(1e6));
            Assert.That(wet.Body.Compression(Travel.Sound(air.Ambient(wet.At))),Is.Zero);
            Assert.That(wet.Body.Glow,Is.Zero);
        }

        [Test]
        public void CompressionAndGlowFollowImpactSpeedAcrossRadii()
        {
            float last=0;
            foreach(float v in new[]{.4f,.8f,1.4f,2f,3f,6f})
            {
                Flight a=Flight.Launch(Vector3.zero,Vector3.down,.25f,v);
                Flight b=Flight.Launch(Vector3.zero,Vector3.down,6,v);
                Assert.That(a.Compression(340),Is.EqualTo(b.Compression(340)));
                Assert.That(a.Glow,Is.EqualTo(b.Glow));
                Assert.That(a.Compression(340),Is.GreaterThan(last));
                last=a.Compression(340);
                if(v<=.8f) Assert.Zero(a.Glow);
                if(v>=3) Assert.AreEqual(1,a.Glow);
            }
        }

        [Test]
        public void SmallFastStoneLeavesNoGroundOrWaterContact()
        {
            using var basin=new Basin(WorldOptions.Default);
            using var air=new Weather(basin);
            var events=Follow(basin,air,new Intervention(Tool.Entry,basin.Lake,.13f,26)
                { Direction=Flight.Direction(Vector3.right,46) });
            Assert.That(events.Exists(c=>c.Kind==Arrival.Dispersed),Is.True);
            Assert.That(events.TrueForAll(c=>c.Kind==Arrival.Dispersed || c.Kind==Arrival.Split),Is.True);
        }

        [TestCase(1729)]
        [TestCase(4283)]
        public void CrossesWaterBeforeBedAndSlowsInBothMedia(int seed)
        {
            var opts=WorldOptions.Default;
            opts.Seed=seed;
            using var basin=new Basin(opts);
            using var air=new Weather(basin);
            var events=Follow(basin,air,new Intervention(Tool.Entry,basin.Lake,2,13)
                { Direction=Flight.Direction(Vector3.right,53) });
            events.RemoveAll(c=>!c.Body.Primary);
            Assert.That(events.Exists(c=>c.Kind==Arrival.Split),Is.True);
            var water=events.Find(c=>c.Kind==Arrival.Water);
            var land=events.Find(c=>c.Kind==Arrival.Ground);
            Assert.That(water.Body.Mass,Is.GreaterThan(0));
            Assert.That(water.Body.Speed,Is.LessThan(13000));
            Assert.That(land.Time,Is.GreaterThan(water.Time));
            Assert.That(land.Body.Speed,Is.LessThan(water.Body.Speed));
            Assert.That((water.At-basin.Lake).magnitude,Is.LessThan(4));
            Assert.That(land.At.y,Is.EqualTo(basin.Height(land.At.x,land.At.z)).Within(.001));
            Assert.That(Vector3.Distance(land.At,water.At),Is.GreaterThan(5));
        }

        [TestCase(1729)]
        [TestCase(4283)]
        public void ShallowPassFindsTheSameWaterAndBedAtFinerTimeSteps(int seed)
        {
            var opts=WorldOptions.Default;
            opts.Seed=seed;
            using var basin=new Basin(opts);
            using var air=new Weather(basin);
            var launch=new Intervention(Tool.Entry,basin.Lake,.72f,13)
                { Direction=Flight.Direction(new Vector3(1,0,-.25f),16) };
            Crossing Contact(int hz)
            {
                var path=new FlightPath(basin,air);
                path.Launch(launch,0);
                double water=0;
                for (int tick=1;tick<=100*hz && path.Active.Count>0;tick++)
                {
                    path.Step(tick/(double)hz);
                    foreach (var c in path.Changes)
                    {
                        if (!c.Body.Primary) continue;
                        if (c.Kind==Arrival.Water) water=c.Time;
                        if (c.Kind!=Arrival.Ground) continue;
                        Assert.That(water,Is.Positive.And.LessThan(c.Time));
                        return c;
                    }
                }
                Assert.Fail("Primary did not reach the lake bed");
                return default;
            }
            var normal=Contact(60);
            var fine=Contact(240);
            Assert.That(normal.Time,Is.EqualTo(fine.Time).Within(1/60d));
            Assert.That(Vector3.Distance(normal.At,fine.At),Is.LessThan(Basin.Interval));
        }

        [Test]
        public void RaisingGroundAfterLaunchInterceptsTheFlightEarlier()
        {
            using var basin=new Basin(WorldOptions.Default);
            using var air=new Weather(basin);
            var p=new Vector3(123,basin.Height(123,85),85);
            var launch=new Intervention(Tool.Entry,p,2,13) { Direction=Flight.Direction(Vector3.right,53) };
            bool Leading(Crossing c) => c.Body.Primary && c.Kind==Arrival.Ground;
            var before=Follow(basin,air,launch).Find(Leading);
            var after=Follow(basin,air,launch,8).Find(Leading);
            Assert.That(after.Time,Is.GreaterThan(0));
            Assert.That(after.Time,Is.LessThan(before.Time));
            Assert.That(after.At.x,Is.LessThan(before.At.x-2));
            Assert.That(after.At.y-before.At.y,Is.GreaterThan(4));
        }
    }
}
