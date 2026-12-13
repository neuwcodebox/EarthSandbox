using System;
using TMPro;
using UnityEngine;
using static EarthSandbox.Skin;

namespace EarthSandbox
{
    sealed class Parameter
    {
        readonly TextMeshProUGUI title,readout;
        readonly UnityEngine.UI.Slider slider;
        readonly RectTransform row;
        Action<float> change;
        string units;
        Func<float,string> format;
        float shown = float.NaN;

        public Parameter(Skin skin,Transform parent,float x,float y,float width)
        {
            row=Box(parent,"Parameter",x,y,width,52);
            title=skin.Label(row,"",0,0,width*.58f,22,15,Subtle);
            readout=skin.Label(row,"",width*.52f,0,width*.48f,22,15,Paper,true,TextAlignmentOptions.MidlineRight);
            slider=skin.Slider(row,"Level",6,24,width-12,0,1,0,OnChange);
        }

        public void Bind(string label,string unit,float low,float high,float value,Action<float> onChange,bool integers=false,
            Func<float,string> display=null)
        {
            row.gameObject.SetActive(true);
            title.text=label;
            units=unit;
            format=display;
            change=null;
            slider.wholeNumbers=integers;
            slider.minValue=low;
            slider.maxValue=high;
            change=onChange;
            shown=float.NaN;
            Set(value);
        }

        // Keep enough travel for the small end of wide positive ranges.
        // Separate integer and angular controls remain linear.
        static bool Wide(UnityEngine.UI.Slider s) =>
            !s.wholeNumbers && s.minValue>0 && s.maxValue>=100*s.minValue;

        internal static float Position(UnityEngine.UI.Slider s,float value)
        {
            if (!Wide(s)) return value;
            float x=Mathf.Log(Mathf.Max(value,s.minValue)/s.minValue)/Mathf.Log(s.maxValue/s.minValue);
            return Mathf.Lerp(s.minValue,s.maxValue,x);
        }

        void OnChange(float value)
        {
            if (change==null) return;
            if (Wide(slider) && value<slider.maxValue)
                value=slider.minValue*Mathf.Pow(slider.maxValue/slider.minValue,slider.normalizedValue);
            change(value);
            Refresh(value);
        }

        public void Set(float value)
        {
            if (Mathf.Approximately(value,shown)) return;
            slider.SetValueWithoutNotify(Position(slider,value));
            Refresh(value);
        }

        void Refresh(float value)
        {
            shown=value;
            readout.text=format!=null ? format(value) : units=="%" ? $"{value*100:0} %" :
                units=="°" ? $"{value:0}°" : $"{value:0.##} {units}";
        }

        public void Hide() => row.gameObject.SetActive(false);
    }
}
