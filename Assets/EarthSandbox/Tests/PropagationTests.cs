using NUnit.Framework;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class PropagationTests
    {
        Basin b;

        [OneTimeSetUp]
        public void SetUp()
        {
            b=new Basin(WorldOptions.Default);
            for (int k=0;k<b.Ground.Length;k++) b.Ground[k]=b.Original[k]=0;
        }

        [OneTimeTearDown] public void Close() => b.Dispose();

        [Test]
        public void RiverMouthAcceptsSideCoastButNotAnInlandSource()
        {
            var a=new Intervention(Tool.Tsunami,Vector3.zero,300,16)
                { Direction=Vector3.right,Duration=10 };
            var wave=Surge.Plan(b,a);
            Assert.IsTrue(wave.Active);
            Assert.AreEqual(-Basin.Radius,wave.Entry.x);
            Assert.LessOrEqual(wave.Entry.y,b.Shape.Mouth);
            a.Direction=Vector3.back;
            Assert.IsFalse(Surge.Plan(b,a).Active);
        }

        [Test]
        public void ObliqueTrainReachesSuccessivePointsAndThenEnds()
        {
            var a=new Intervention(Tool.Tsunami,Vector3.zero,420,14)
                { Direction=new Vector3(.4f,0,1),Duration=12,Count=3 };
            var wave=Surge.Plan(b,a);
            Assert.IsTrue(wave.Active);
            Assert.That(wave.Direction.x,Is.EqualTo(a.Direction.normalized.x).Within(.001f));
            Assert.Zero(wave.Level(wave.Entry));
            float first=wave.First;
            var ahead=wave.Entry+wave.Direction*wave.Speed*2;
            Assert.Less(wave.At(first-3).Level(wave.Entry),0);
            Assert.Greater(wave.At(first).Level(wave.Entry),wave.At(first).Level(ahead));
            Assert.That(wave.At(first+2).Level(ahead),Is.EqualTo(14*.82f).Within(.001f));
            Assert.That(wave.At(first+12).Level(wave.Entry),Is.EqualTo(14).Within(.001f));
            Assert.Zero(wave.At(first+36).Level(wave.Entry));
            Assert.IsFalse(wave.At(first+200).Active);
        }

        [Test]
        public void DirectArrivalUsesDistanceAndAlongPathWind()
        {
            float near=Travel.Seconds(Vector3.zero,Vector3.right*34,340);
            float far=Travel.Seconds(Vector3.zero,Vector3.right*374,340);
            Assert.AreEqual(.1f,near,1e-6f);
            Assert.AreEqual(1.1f,far,1e-6f);
            var wind=20*Vector3.right;
            Assert.Less(Travel.Seconds(Vector3.zero,Vector3.right*34,340,wind),near);
            Assert.Greater(Travel.Seconds(Vector3.zero,Vector3.left*34,340,wind),near);
            Assert.AreEqual(near,Travel.Seconds(Vector3.zero,Vector3.forward*34,340,wind),1e-6f);
        }

        static void Stripe(WaveField field,float x)
        {
            for (int j=1;j<field.N-1;j++)
            for (int i=1;i<field.N-1;i++)
            {
                float d=(i*field.Spacing-Basin.Radius-x)/12;
                field.Value[i+j*field.N]=Mathf.Pow(Mathf.Clamp01(1-d*d),2);
            }
        }

        [Test]
        public void RemovingTheCliffErasesTheReturnButNotTheDirectWave()
        {
            using var air=new WaveField(WaveField.Medium.Air);
            float[] returns=new float[2];
            for (int pass=0;pass<2;pass++)
            {
                for (int z=0;z<Basin.GroundSide;z++)
                for (int x=0;x<Basin.GroundSide;x++)
                    b.Ground[z*Basin.GroundSide+x]=pass==0 && x>=(Basin.Radius+52)*2 ? 6 : 0;
                air.MediumAt(b,pass,340);
                air.Clear();
                Stripe(air,-50);
                int direct=0,echo=0;
                float max=0,behind=0;
                for (int t=1;t<=33;t++)
                {
                    air.Step();
                    float value=air.Sample(-4,0);
                    if (t<16 && value>max) { direct=t;max=value; }
                    if (t>=21 && value>returns[pass]) { echo=t;returns[pass]=value; }
                    behind=Mathf.Max(behind,air.Sample(72,0));
                }
                TestContext.WriteLine($"wall {1-pass} direct {direct}/60s {max:F4}, echo {echo}/60s {returns[pass]:F4}, behind {behind:F4}");
                Assert.AreEqual(46/340f,direct/60f,.025f);
                Assert.Greater(max,.31f);
                if (pass==0)
                {
                    Assert.AreEqual(156/340f,echo/60f,.035f);
                    Assert.Greater(returns[0],.21f);
                    Assert.Less(behind,.09f);
                }
                else Assert.Greater(behind,.22f);
            }
            Assert.Less(returns[1],.14f*returns[0]);
        }

        [Test]
        public void TransverseFrontTrailsCompressionInTheSameBed()
        {
            int Arrival(WaveField.Medium type)
            {
                using var field=new WaveField(type);
                field.MediumAt(b,0,0);
                Stripe(field,-48);
                for (int i=1;i<=45;i++)
                {
                    field.Step();
                    if (field.Sample(48,0)>.06f) return i;
                }
                Assert.Fail("Missing "+type);
                return 0;
            }
            int p=Arrival(WaveField.Medium.Ground),s=Arrival(WaveField.Medium.Shear);
            Assert.Greater(p,1);
            Assert.Greater(s,p*1.3f);
        }

        [Test]
        public void HardExposedBedTransmitsTheSamePulseEarlier()
        {
            using var ground=new WaveField(WaveField.Medium.Ground);
            int[] peaks=new int[2];
            for (int pass=0;pass<2;pass++)
            {
                for (int k=0;k<b.Ground.Length;k++) b.Ground[k]=pass==0 ? -4 : .5f;
                ground.MediumAt(b,pass,340);
                ground.Clear();
                Stripe(ground,-45);
                float high=0;
                for (int t=1;t<=22;t++)
                {
                    ground.Step();
                    float sample=ground.Sample(45,0);
                    if (sample>high) {high=sample;peaks[pass]=t;}
                }
                TestContext.WriteLine($"pass {pass} peak at {peaks[pass]}/60s {high:F4}");
                Assert.Greater(high,.15f);
                if (pass==1)
                {
                    for (int i=0;i<140;i++) ground.Step();
                    Assert.Less(Mathf.Abs(ground.Sample(40,0)),.035f);
                }
            }
            Assert.Less(peaks[0],peaks[1]*.65f);
        }
    }
}
