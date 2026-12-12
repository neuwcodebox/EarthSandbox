using System;
using System.Threading;
using UnityEngine;

namespace EarthSandbox
{
    [DisallowMultipleComponent,RequireComponent(typeof(AudioSource))]
    public sealed class Soundscape : MonoBehaviour
    {
        AudioBus bus;
        int sampleRate;
        int callbacks,peak;
        bool silent;
        public Samples Library { get; private set; }
        public Hearing Field { get; private set; }
        public int Blocks => Volatile.Read(ref callbacks);
        public float Peak => Volatile.Read(ref peak)/1000000f;
        public bool Silent => silent;

        public static Soundscape Create(Transform parent)
        {
            var go=new GameObject("Observer audio");
            go.transform.SetParent(parent,false);
            var source=go.AddComponent<AudioSource>();
            source.playOnAwake=false;
            source.loop=true;
            source.spatialBlend=0;
            source.priority=0;
            source.dopplerLevel=0;
            var monitor=go.AddComponent<Soundscape>();
            monitor.Library=new Samples();
            monitor.sampleRate=AudioSettings.outputSampleRate;
            monitor.silent=Array.IndexOf(Environment.GetCommandLineArgs(),"-earth-verify")>=0;
#if UNITY_EDITOR
            monitor.silent|=UnityEditor.SessionState.GetBool("EarthSandbox.MuteCheck",false);
#endif
            var target=new AudioBus(monitor.Library);
            monitor.Field=new Hearing(target);
            Volatile.Write(ref monitor.bus,target);
            source.Play();
            return monitor;
        }

        void OnEnable() => AudioSettings.OnAudioConfigurationChanged+=Refresh;
        void OnDisable()
        {
            AudioSettings.OnAudioConfigurationChanged-=Refresh;
            Field?.Reset();
        }
        void Refresh(bool deviceChanged)
        {
            Volatile.Write(ref sampleRate,AudioSettings.outputSampleRate);
            GetComponent<AudioSource>().Play();
        }

        void OnAudioFilterRead(float[] data,int channels)
        {
            var player=Volatile.Read(ref bus);
            if (player==null)
            {
                Array.Clear(data,0,data.Length);
                return;
            }
            player.Render(data,channels,Volatile.Read(ref sampleRate));
            if (silent)
            {
                float highest=0;
                for (int j=0;j<data.Length;j++) highest=Math.Max(highest,Math.Abs(data[j]));
                Volatile.Write(ref peak,(int)(highest*1000000));
                Array.Clear(data,0,data.Length);
            }
            Interlocked.Increment(ref callbacks);
        }
    }
}
