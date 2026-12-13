using System;
using UnityEngine;
using static UnityEngine.Mathf;
using Random=Unity.Mathematics.Random;

namespace EarthSandbox
{
    public enum Sound
    {
        Birds,Stream,Bank,Rain,Hearth,Wind,Surf,Roar,Submerged,TinRoof,Tremor,
        Stones,Scree,Wood,Crack,Split,Plunge,Spread,Hiss,Bubbles,Thud,Metal,Glass,Shatter,Shard,Chink,Plate,Clatter,Plank,Snap,Pebbles,Knock,Low,Clap
    }

    /// <summary>Preloaded, mono PCM. Neither resource loading nor synthesis uses the audio callback.</summary>
    public sealed class Samples
    {
        public const int Rate=24000;
        public const int Loops=(int)Sound.Stones;
        readonly float[][] sounds=new float[(int)Sound.Clap+1][];
        public float[] this[Sound sound] => sounds[(int)sound];

        public Samples()
        {
            for (int i=0;i<sounds.Length;i++)
            {
                var id=(Sound)i;
                float[] data=id switch
                {
                    Sound.Tremor=>Broadband(6,.023f,.18f,780),
                    Sound.Wind=>Broadband(7,.014f,.22f,431),
                    Sound.Surf=>Broadband(8,.25f,.51f,421),
                    Sound.Roar=>Broadband(5,.031f,.16f,405),
                    Sound.TinRoof=>OnMetal(),
                    Sound.Submerged=>Broadband(6,.007f,.11f,890),
                    Sound.Thud=>Impact(.83f,53.2f,.27f,3.75f,.32f,false),
                    Sound.Metal=>Impact(1.73f,281.1f,.047f,6.7f,.38f,true),
                    Sound.Glass=>Impact(1.17f,1278.8f,.23f,8.84f,.21f,true),
                    Sound.Low=>Impact(5.4f,28,.84f,4.25f,.57f,false),
                    Sound.Clap=>Impact(1.16f,42,.61f,4.81f,.31f,false),
                    _=>Load(id)
                };
                Normalize(data);
                sounds[i]=i<Loops ? Join(data) : data;
            }
        }

        static float[] Load(Sound sound)
        {
            var clip=Resources.Load<AudioClip>("Audio/"+sound);
            if (!clip || clip.channels!=1) throw new InvalidOperationException("Missing mono recording: "+sound);
            var samples=new float[clip.samples];
            if (!clip.GetData(samples,0)) throw new InvalidOperationException("PCM not loaded: "+sound);
            if (clip.frequency==Rate) return samples;
            var converted=new float[(int)((long)samples.Length*Rate/clip.frequency)];
            for (int i=0;i<converted.Length;i++)
            {
                float at=i*(float)clip.frequency/Rate;
                int k=Min(samples.Length-2,(int)at);
                converted[i]=Lerp(samples[k],samples[k+1],at-k);
            }
            return converted;
        }

        // Fold the common ends together to avoid an audible loop boundary.
        static float[] Join(float[] signal)
        {
            int span=Min(signal.Length/6,Rate);
            var output=new float[signal.Length-span];
            Array.Copy(signal,span,output,0,output.Length);
            for (int i=0;i<span;i++)
            {
                float t=i/(float)span;
                float a=t*t*(3-2*t);
                int j=output.Length-span+i;
                output[j]=output[j]*Sqrt(1-a)+signal[i]*Sqrt(a);
            }
            return output;
        }

        static void Normalize(float[] signal)
        {
            float peak=0;
            double square=0;
            for (int i=0;i<signal.Length;i++)
            {
                float v=signal[i];
                square+=v*v;
                peak=Max(peak,Abs(v));
            }
            float factor=Min(.85f/Max(.0001f,peak),.143f/Max(.0001f,Sqrt((float)(square/signal.Length))));
            for (int j=0;j<signal.Length;j++) signal[j]*=factor;
        }

        // Thousands of small impacts excite a few damped modes of a light
        // sheet. Precompute the responses once for the looping ambient bus.
        static float[] OnMetal()
        {
            var random=Random.CreateFromIndex(471);
            var data=new float[8*Rate];
            const int count=47,width=Rate/13;
            var responses=new float[count*width];
            for (int k=0;k<count;k++)
            {
                float tone=random.NextFloat(218,537);
                float decay=random.NextFloat(62,157);
                float bright=random.NextFloat(.21f,.82f);
                float phase=0;
                for (int i=0;i<width;i++)
                {
                    float t=(float)i/Rate;
                    phase+=random.NextFloat(-.023f,.023f);
                    float a=2*PI*t*tone;
                    float ping=.68f*Sin(a+phase)+.38f*Sin(a*1.71f)+.19f*Sin(a*2.86f+phase);
                    float tick=random.NextFloat(-1,1)*Exp(-t*440);
                    responses[k*width+i]=.73f*tick+Exp(-decay*t)*(ping*.29f+
                        bright*Exp(-206*t)*Sin(5.48f*a+phase));
                }
            }
            float drum=0;
            for (int i=0;i<data.Length;i++)
            {
                drum+=.31f*(random.NextFloat(-.24f,.24f)-drum);
                data[i]+=drum;
                if (random.NextFloat()>.029f) continue;
                int offset=random.NextInt(count)*width;
                float a=random.NextFloat();
                float energy=.036f+.373f*a*a*a*a;
                for (int k=0;k<width && k+i<data.Length;k++)
                    data[k+i]+=responses[offset+k]*energy;
            }
            return data;
        }

        static float[] Broadband(int seconds,float cutoff,float modulation,uint seed)
        {
            var random=new Random(seed);
            var signal=new float[Rate*seconds];
            float a=0,b=0,c=0,swirl=0,high=0;
            for (int i=0;i<signal.Length;i++)
            {
                float x=random.NextFloat(-1,1);
                a+=cutoff*(x-a);
                b+=cutoff*.38f*(a-b);
                c+=.0036f*(b-c);
                high+=.62f*(x-high);
                if (i%120==0) swirl=.914f*swirl+random.NextFloat(-.25f,.25f);
                signal[i]=(.67f*(a-b)+.94f*(b-c)+cutoff*.09f*high)*(1+modulation*swirl);
            }
            return signal;
        }

        // Damped inharmonic modes and correlated noise, mixed with material recordings
        // at contact. Generate once to avoid dozens of per-sample oscillator calls.
        static float[] Impact(float seconds,float fundamental,float noise,float falloff,float sustain,bool ringing)
        {
            var signal=new float[(int)(seconds*Rate)];
            var random=Random.CreateFromIndex((uint)fundamental);
            float f1=0,f2=0;
            float cutoff=ringing ? .79f : .052f;
            bool low=fundamental<50;
            float decay=Exp(-falloff/(Rate*seconds));
            float envelope=1;
            for (int i=0;i<signal.Length;i++)
            {
                float white=random.NextFloat(-1,1);
                f1+=cutoff*(white-f1);
                f2+=cutoff*.31f*(f1-f2);
                float tick=i/(float)Rate;
                float front=low ? Exp(-tick*22) : Exp(-tick*119);
                // A single crack gives way to an irregular, low rolling tail.
                float force=low ? .48f+.59f*Exp(-tick*3)+.19f*Sin(tick*4.1f+1.1f*Sin(tick*2.39f)) : .58f;
                signal[i]=noise*((f1-.57f*f2)*envelope*force+(.09f*white+.39f*f1)*front);
                envelope*=decay;
            }
            for (int j=0;j<10;j++)
            {
                float pitch=fundamental*(j==0 ? 1 : 1+j*random.NextFloat(.49f,1.23f));
                if (pitch>.42f*Rate) continue;
                float delta=2*PI*pitch/Rate;
                float step=2*Cos(delta),previous=-Sin(delta),sample=0;
                float weight=(ringing ? .57f : low ? .017f : .108f)/(1+.56f*j);
                float damping=Exp(-(falloff+.6f*j)/(Rate*seconds*(j==0 ? 1 : sustain)));
                int delay=j==0 ? 0 : random.NextInt(0,low ? Rate/6 : Rate/95);
                for (int i=delay;i<signal.Length;i++)
                {
                    float next=sample*step-previous;
                    previous=sample;
                    sample=next;
                    signal[i]+=sample*weight;
                    weight*=damping;
                }
            }
            for (int i=0;i<signal.Length;i++)
                signal[i]*=Min(1,i/19f)*Min(1,(signal.Length-i)/900f);
            return signal;
        }
    }
}
