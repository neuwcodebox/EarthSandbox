using System;
using System.Threading;

namespace EarthSandbox
{
    public struct MixFrame
    {
        public int Epoch;
        public float When,Volume,Impacts,Ambient,Speed,Water;
        public float Birds,Stream,Bank,Rain,Hearth,Wind,Surf,Roar,Dive,Roof,Tremor;
        public float FlowPan,FirePan;

        public readonly float Level(Sound loop) => loop switch
        {
            Sound.Birds=>Birds, Sound.Stream=>Stream, Sound.Bank=>Bank, Sound.Rain=>Rain, Sound.Hearth=>Hearth,
            Sound.Wind=>Wind, Sound.Surf=>Surf, Sound.Roar=>Roar, Sound.Submerged=>Dive, Sound.TinRoof=>Roof, _=>0
        };

        public readonly float Pan(Sound loop) => loop switch
        {
            Sound.Stream or Sound.Bank or Sound.Surf=>FlowPan,
            Sound.Hearth or Sound.Roar=>FirePan, _=>0
        };
    }

    public struct Cue
    {
        public Sound Sample;
        public int Epoch,Sequence;
        public float Volume,Pitch,Pan,Brightness,Delay,Arrival;
        public bool Echo;
    }

    /// <summary>One producer (game) and one consumer (audio). A clock jump invalidates
    /// both queued impulses and active voices. DSP never touches Unity objects or allocates.</summary>
    public sealed class AudioBus
    {
        const int Slots=512,Voices=32;
        struct Voice
        {
            public float[] Samples;
            public double Position;
            public float GainL,GainR,Level,Pitch,Previous,Filter;
        }
        readonly Cue[] queue=new Cue[Slots];
        readonly Voice[] voices=new Voice[Voices];
        readonly float[] weight=new float[Samples.Loops];
        readonly double[] loop=new double[Samples.Loops];
        readonly Samples bank;
        int put,get,revision;
        MixFrame next,frame;
        float subL,subR,fade;
        public int Rejected { get; private set; }
        public int Playing { get; private set; }
        public int Epoch => frame.Epoch;

        public AudioBus(Samples samples) => bank=samples;

        public void Publish(in MixFrame mix)
        {
            Interlocked.Increment(ref revision);
            next=mix;
            Interlocked.Increment(ref revision);
        }

        public void Enqueue(in Cue cue)
        {
            if (put-Volatile.Read(ref get)>=Slots) { Rejected++;return; }
            queue[put&(Slots-1)]=cue;
            Volatile.Write(ref put,unchecked(put+1));
        }

        void StartVoice(in Cue cue,int rate)
        {
            int slot=-1;
            float lowest=cue.Volume;
            for (int i=0;i<voices.Length;i++)
            {
                ref Voice a=ref voices[i];
                if (a.Samples==null) { slot=i;break; }
                float level=a.Level*(1-(float)(a.Position/a.Samples.Length));
                if (level>=lowest) continue;
                slot=i;
                lowest=level;
            }
            if (slot<0) return;
            float pitch=cue.Pitch*(float)Math.Sqrt(Math.Clamp(frame.Speed,.12f,2.56f))*Samples.Rate/rate;
            voices[slot]=new Voice
            {
                Samples=bank[cue.Sample],Position=-pitch*rate*cue.Delay,
                Level=cue.Volume,Pitch=pitch,Filter=cue.Brightness,
                GainL=cue.Volume*(float)Math.Sqrt(.5-.48*cue.Pan),
                GainR=cue.Volume*(float)Math.Sqrt(.5+.48*cue.Pan)
            };
        }

        void ReadFrame(int rate)
        {
            // If interrupted during publication, retain the preceding complete mix for a block.
            int serial=Volatile.Read(ref revision);
            if ((serial&1)!=0) return;
            var copy=next;
            Thread.MemoryBarrier();
            if (serial!=Volatile.Read(ref revision)) return;
            if (copy.Epoch!=frame.Epoch)
            {
                Array.Clear(voices,0,voices.Length);
                Array.Clear(weight,0,weight.Length);
                for (int j=0;j<loop.Length;j++) loop[j]=(copy.When*Samples.Rate)%bank[(Sound)j].Length;
                subL=subR=fade=0;
            }
            frame=copy;
            int until=Volatile.Read(ref put);
            int position=get;
            while (position!=until)
            {
                Cue q=queue[position&(Slots-1)];
                if (q.Epoch>frame.Epoch) break;
                if (q.Epoch==frame.Epoch && frame.Speed>0 && frame.Volume>=.0001f) StartVoice(q,rate);
                position=unchecked(position+1);
            }
            Volatile.Write(ref get,position);
        }

        static float Sample(float[] signal,double at)
        {
            int index=(int)at;
            int nextIndex=index+1<signal.Length ? index+1 : 0;
            return signal[index]+(float)(at-index)*(signal[nextIndex]-signal[index]);
        }

        void Atmosphere(float[] dst,int channels,int rate)
        {
            double step=Math.Clamp(Math.Sqrt(frame.Speed),.42,1.52)*Samples.Rate/rate;
            int length=dst.Length;
            for (int j=0;j<loop.Length;j++)
            {
                var sound=(Sound)j;
                var signal=bank[sound];
                float gain=weight[j];
                bool local=sound==Sound.Tremor;
                float desired=local ? frame.Tremor*frame.Impacts : frame.Ambient*frame.Level(sound);
                float slew=local ? .0028f : .00021f;
                if (desired<.00001f && gain<.00001f) continue;
                float distance=frame.Pan(sound);
                float left=1-.57f*distance,right=1+.57f*distance;
                int separation=(int)(signal.Length*(.271+j*.038));
                double time=loop[j];
                for (int i=0;i<length;i+=channels)
                {
                    double other=time+separation;
                    if (other>=signal.Length) other-=signal.Length;
                    float a=Sample(signal,time),b=Sample(signal,other);
                    gain+=(desired-gain)*slew;
                    dst[i]+=gain*left*(a+.35f*b);
                    if (channels>1) dst[i+1]+=gain*right*(b+.35f*a);
                    time+=step;
                    if (time>=signal.Length) time-=signal.Length;
                }
                weight[j]=gain;
                loop[j]=time;
            }
        }

        public void Render(float[] dst,int channels,int rate)
        {
            Array.Clear(dst,0,dst.Length);
            if (rate<=0 || channels<=0) return;
            ReadFrame(rate);
            Playing=0;
            if (frame.Speed<=0 || frame.Volume<.0001f) return;
            Atmosphere(dst,channels,rate);
            for (int j=0;j<Voices;j++)
            {
                ref Voice v=ref voices[j];
                if (v.Samples==null) continue;
                Playing++;
                double p=v.Position;
                float l=v.GainL*frame.Impacts,r=v.GainR*frame.Impacts;
                for (int i=0;i<dst.Length;i+=channels,p+=v.Pitch)
                {
                    if (p<0) continue;
                    if (p>=v.Samples.Length-1) { v.Samples=null;break; }
                    v.Previous+=v.Filter*(Sample(v.Samples,p)-v.Previous);
                    dst[i]+=l*v.Previous;
                    if (channels>1) dst[i+1]+=r*v.Previous;
                }
                v.Position=p;
            }
            float filter=1-.932f*frame.Water;
            for (int i=0;i<dst.Length;i+=channels)
            {
                fade+=(frame.Volume-fade)*.004f;
                subL+=(dst[i]-subL)*filter;
                dst[i]=Limit(subL*fade);
                if (channels==1) continue;
                subR+=(dst[i+1]-subR)*filter;
                dst[i+1]=Limit(subR*fade);
            }
        }

        static float Limit(float x) => x/(1+Math.Abs(x)*1.12f);
    }
}
