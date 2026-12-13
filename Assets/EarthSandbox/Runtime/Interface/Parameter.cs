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

        void OnChange(float value)
        {
            if (change==null) return;
            change(value);
            Refresh(value);
        }

        public void Set(float value)
        {
            if (Mathf.Approximately(value,shown)) return;
            slider.SetValueWithoutNotify(value);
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
