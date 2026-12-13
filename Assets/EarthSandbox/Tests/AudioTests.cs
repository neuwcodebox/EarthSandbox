using System;
using NUnit.Framework;

namespace EarthSandbox.Tests
{
    public sealed class AudioTests
    {
        Samples sounds;
        [OneTimeSetUp] public void Preload() => sounds=new Samples();

        [Test]
        public void EveryRecordingAndSynthesizedImpactHasSignal()
        {
            foreach (Sound id in Enum.GetValues(typeof(Sound)))
            {
                float peak=0;
                foreach (float v in sounds[id]) peak=Math.Max(peak,Math.Abs(v));
                Assert.That(peak,Is.InRange(.08f,1.21f),id.ToString());
            }
        }

        static MixFrame Run(int epoch) => new MixFrame { Epoch=epoch,Speed=1,Volume=1,Impacts=1 };
        static Cue Hit(int epoch) => new Cue
            { Epoch=epoch,Sample=Sound.Low,Pitch=1,Volume=1,Brightness=1,Pan=.91f };

        [Test]
        public void LocalTremorFollowsEffectsAndStopsWhenPaused()
        {
            var bus=new AudioBus(sounds);
            float[] pcm=new float[2048];
            var mix=Run(1);
            float Peak()
            {
                bus.Publish(mix);
                bus.Render(pcm,2,48000);
                float peak=0;
                foreach (float value in pcm) peak=Math.Max(peak,Math.Abs(value));
                return peak;
            }
            Assert.Zero(Peak());
            mix.Tremor=1;
            mix.Impacts=0;
            Assert.Zero(Peak());
            mix.Impacts=1;
            Assert.Greater(Peak(),.02f);
            mix.Speed=0;
            mix.Epoch++;
            Assert.Zero(Peak());
            mix=Run(3);
            Assert.Zero(Peak());
        }

        [TestCase(44100)]
        [TestCase(48000)]
        public void BurstOfContactsStaysOnSourceSideAndWithinOutputRange(int rate)
        {
            var bus=new AudioBus(sounds);
            bus.Publish(Run(1));
            for (int j=0;j<90;j++) bus.Enqueue(Hit(1));
            var samples=new float[4096];
            bus.Render(samples,2,rate);
            double left=0,right=0;
            for (int i=0;i<samples.Length;i+=2)
            {
                left+=Math.Abs(samples[i]);
                right+=Math.Abs(samples[i+1]);
                Assert.Less(Math.Max(Math.Abs(samples[i]),Math.Abs(samples[i+1])),1);
            }
            Assert.Greater(right,left);
            Assert.Greater(left,1);
        }

        [Test]
        public void PauseAndJumpCannotPlayOldOrUnheardTails()
        {
            var bus=new AudioBus(sounds);
            var buffer=new float[1024];
            bus.Publish(Run(1));
            bus.Enqueue(Hit(1));
            bus.Render(buffer,2,48000);
            Assert.Greater(bus.Playing,0);
            bus.Enqueue(Hit(1));
            bus.Publish(new MixFrame { Epoch=2 });
            bus.Render(buffer,2,48000);
            Assert.That(buffer,Is.All.Zero);
            bus.Enqueue(Hit(2));
            bus.Publish(Run(3));
            bus.Render(buffer,2,48000);
            Assert.That(buffer,Is.All.Zero);
            Assert.AreEqual(0,bus.Playing);
        }
    }
}
