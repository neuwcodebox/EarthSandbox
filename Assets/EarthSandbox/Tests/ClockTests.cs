using NUnit.Framework;

namespace EarthSandbox.Tests
{
    public sealed class ClockTests
    {
        [TestCase(24, 1f, 60)]
        [TestCase(60, 0.25f, 15)]
        [TestCase(90, 2f, 120)]
        [TestCase(144, 1f, 60)]
        public void SameTicksAcrossPresentationRates(int frames, float speed, int expected)
        {
            var clock = new SimulationClock { Speed = speed };
            long called = 0;
            for (var i = 0; i < frames; i++)
                clock.Advance(1.0 / frames, next => Assert.AreEqual(++called, next));
            Assert.AreEqual(expected, called);
            Assert.AreEqual(expected, clock.Tick);
        }

        [Test]
        public void SlowViewSpansEachPairWithoutAdvancingTheWorld()
        {
            var clock=new SimulationClock { Speed=1f/32 };
            int steps=0;
            for (int i=1;i<=96;i++)
            {
                clock.Advance(1.0/60,_=>steps++);
                Assert.AreEqual(i/32,steps);
                if (steps>0) Assert.That(clock.Tick-clock.DisplayBack,Is.EqualTo(i/32f-1).Within(.00001));
            }
            clock.Pause(true);
            Assert.That(clock.DisplayBack,Is.Zero);
            clock.SingleStep(_=>steps++);
            Assert.That(steps,Is.EqualTo(4));
            Assert.That(clock.DisplayBack,Is.Zero);
            clock.Pause(false);
            clock.Speed=1;
            clock.Advance(.5/60,_=>steps++);
            Assert.That(clock.DisplayBack,Is.Zero);
        }

        [Test]
        public void PausedTimeAndLimitedFramesCannotSkipContacts()
        {
            var clock = new SimulationClock();
            clock.Pause(true);
            clock.Advance(7, _ => Assert.Fail());
            clock.SingleStep(next => Assert.AreEqual(1, next));
            Assert.IsTrue(clock.Paused);
            clock.Pause(false);
            long last = 1;
            clock.Advance(1, next => Assert.AreEqual(++last, next));
            Assert.IsTrue(clock.Limited);
            var before = clock.Tick;
            clock.Advance(1.0 / 60, next => Assert.AreEqual(++last, next));
            Assert.AreEqual(before + 1, clock.Tick);
            Assert.IsFalse(clock.Limited);
        }
    }
}
