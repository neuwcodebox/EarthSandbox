using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.TextCore.LowLevel;
using Object=UnityEngine.Object;

namespace EarthSandbox
{
    /// <summary>Shared type, colour and interactive surfaces for the observation instruments.</summary>
    sealed class Skin : IDisposable
    {
        public static readonly Color Ink = new Color32(12,24,32,237);
        public static readonly Color Card = new Color32(28,44,55,251);
        public static readonly Color Hover = new Color32(54,77,88,245);
        public static readonly Color Paper = new Color32(244,247,243,255);
        public static readonly Color Subtle = new Color32(179,198,204,255);
        public static readonly Color Edge = new Color32(176,209,221,61);
        public static readonly Color Sun = new Color32(255,201,120,255);
        public static readonly Color Sea = new Color32(116,223,207,255);
        public static readonly Color Clear = new Color32(15,29,37,1);
        public static readonly Vector2 TL=new Vector2(0,1),TR=Vector2.one,BL=Vector2.zero,
            BR=new Vector2(1,0),C=new Vector2(.5f,.5f),BC=new Vector2(.5f,0),TC=new Vector2(.5f,1);

        readonly TMP_FontAsset medium,bold;
        readonly Texture2D paper;
        readonly Sprite round;
        public readonly Canvas Canvas;
        public readonly RectTransform Root;
        readonly GameObject input;
        readonly UnityEngine.UI.GraphicRaycaster raycaster;
        readonly PointerEventData pointer;
        readonly List<RaycastResult> hits = new List<RaycastResult>(16);

        public Skin()
        {
            medium=Font("Medium");
            bold=Font("Bold");
            const int n=56, r=24;
            paper=new Texture2D(n,n,TextureFormat.RGBA32,false) { name="Corner",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp };
            for (int y=0;y<n;y++)
            for (int x=0;x<n;x++)
            {
                float a=Mathf.Max(0,r-Mathf.Min(x+.5f,n-.5f-x));
                float b=Mathf.Max(0,r-Mathf.Min(y+.5f,n-.5f-y));
                paper.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(r+.5f-Mathf.Sqrt(a*a+b*b))));
            }
            paper.Apply(false,true);
            round=Sprite.Create(paper,new Rect(0,0,n,n),C,100,0,SpriteMeshType.FullRect,new Vector4(r,r,r,r));
            if (!EventSystem.current)
            {
                input=new GameObject("Controls",typeof(EventSystem),typeof(InputSystemUIInputModule));
                var module=input.GetComponent<InputSystemUIInputModule>();
                if (module.actionsAsset==null) module.AssignDefaultActions();
            }
            var system=EventSystem.current;
            system.sendNavigationEvents=false;
            pointer=new PointerEventData(system);
            var go=new GameObject("Observation",typeof(RectTransform),typeof(Canvas));
            Canvas=go.GetComponent<Canvas>();
            Root=(RectTransform)go.transform;
            Canvas.renderMode=RenderMode.ScreenSpaceOverlay;
            Canvas.sortingOrder=50;
            var scale=go.AddComponent<UnityEngine.UI.CanvasScaler>();
            scale.uiScaleMode=UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize;
            // Keep the bottom tools clear of the lens indicator and leave room
            // for the timeline below the instruments even in a panoramic window.
            scale.referenceResolution=new Vector2(1600,840);
            scale.screenMatchMode=UnityEngine.UI.CanvasScaler.ScreenMatchMode.Expand;
            raycaster=go.AddComponent<UnityEngine.UI.GraphicRaycaster>();
        }

        static TMP_FontAsset Font(string weight)
        {
            var source=Resources.Load<UnityEngine.Font>("Type/Pretendard-"+weight);
            var face=TMP_FontAsset.CreateFontAsset(source,58,6,GlyphRenderMode.SDFAA,2048,2048);
            face.name="Watershed "+weight;
            return face;
        }

        public bool Over(Vector2 point)
        {
            if (!Root.gameObject.activeSelf) return false;
            hits.Clear();
            pointer.Reset();
            pointer.position=point;
            raycaster.Raycast(pointer,hits);
            return hits.Count!=0;
        }

        public static RectTransform Box(Transform parent,string name,float x,float y,float width,float height,Vector2? anchor=null)
        {
            var child=new GameObject(name,typeof(RectTransform));
            var r=(RectTransform)child.transform;
            r.SetParent(parent,false);
            r.anchorMin=r.anchorMax=anchor ?? TL;
            r.pivot=anchor ?? TL;
            r.anchoredPosition=new Vector2(x,-y);
            r.sizeDelta=new Vector2(width,height);
            return r;
        }

        public static void Stretch(RectTransform r,float margin=0)
        {
            r.anchorMin=Vector2.zero;
            r.anchorMax=Vector2.one;
            r.offsetMin=new Vector2(margin,margin);
            r.offsetMax=new Vector2(-margin,-margin);
        }

        public UnityEngine.UI.Image Fill(RectTransform r,Color colour,float radius=9,bool hit=false)
        {
            var image=r.gameObject.AddComponent<UnityEngine.UI.Image>();
            image.color=colour;
            image.raycastTarget=hit;
            if (radius>0)
            {
                image.sprite=round;
                image.type=UnityEngine.UI.Image.Type.Sliced;
                image.pixelsPerUnitMultiplier=24/radius;
            }
            return image;
        }

        public RectTransform Panel(Transform parent,string title,float x,float y,float w,float h,Vector2? anchor=null)
        {
            var panel=Box(parent,title,x,y,w,h,anchor);
            Fill(panel,Ink,14,true);
            return panel;
        }

        public TextMeshProUGUI Label(Transform parent,string text,float x,float y,float w,float h,float pt=15,
            Color? tint=null,bool strong=false,TextAlignmentOptions align=TextAlignmentOptions.MidlineLeft)
        {
            var rt=Box(parent,"Type",x,y,w,h);
            var label=rt.gameObject.AddComponent<TextMeshProUGUI>();
            label.font=strong ? bold : medium;
            label.fontSize=pt;
            label.textWrappingMode=TextWrappingModes.NoWrap;
            label.overflowMode=TextOverflowModes.Overflow;
            label.richText=false;
            label.alignment=align;
            label.raycastTarget=false;
            label.color=tint??Paper;
            label.text=text;
            return label;
        }

        public Glyph Icon(Transform parent,Mark icon,float x,float y,float size,Color? tint=null)
        {
            var rt=Box(parent,"Icon",x,y,size,size);
            var glyph=rt.gameObject.AddComponent<Glyph>();
            glyph.color=tint??Paper;
            glyph.Mark=icon;
            glyph.raycastTarget=false;
            return glyph;
        }

        public UnityEngine.UI.Button Press(Transform parent,string name,float x,float y,float w,float h,
            Action action,Color? colour=null,float radius=8)
        {
            var rect=Box(parent,name,x,y,w,h);
            var image=Fill(rect,Color.white,radius,true);
            var button=rect.gameObject.AddComponent<UnityEngine.UI.Button>();
            button.targetGraphic=image;
            Tint(button,colour??Clear);
            button.navigation=new UnityEngine.UI.Navigation { mode=UnityEngine.UI.Navigation.Mode.None };
            button.onClick.AddListener(()=>action());
            return button;
        }

        public static void Tint(UnityEngine.UI.Button button,Color normal)
        {
            var c=button.colors;
            c.normalColor=normal;
            c.selectedColor=normal;
            c.highlightedColor=normal==Sun || normal==Sea ? Color.Lerp(normal,Paper,.38f) : Hover;
            c.pressedColor=normal==Sun || normal==Sea ? Color.Lerp(normal,Ink,.2f) : new Color32(69,109,125,255);
            c.disabledColor=Card;
            c.fadeDuration=.085f;
            button.colors=c;
        }

        public UnityEngine.UI.Button Button(Transform parent,string text,float x,float y,float w,float h,Action action,
            bool primary=false,float pt=15)
        {
            var b=Press(parent,text,x,y,w,h,action,primary?Sun:Card);
            Label(b.transform,text,0,0,w,h,pt,primary?Ink:Paper,true,TextAlignmentOptions.Midline);
            return b;
        }

        public UnityEngine.UI.Button Symbol(Transform parent,Mark mark,float x,float y,float length,
            Action action,out Glyph glyph,bool primary=false)
        {
            var b=Press(parent,mark.ToString(),x,y,length,length,action,primary ? Sun : Clear);
            float size=length*.56f;
            glyph=Icon(b.transform,mark,(length-size)*.5f,(length-size)*.5f,size,primary?Ink:Paper);
            return b;
        }

        public void Separator(Transform parent,float x,float y,float w,float h) =>
            Fill(Box(parent,"Divider",x,y,w,h),Edge,0);

        public UnityEngine.UI.Slider Slider(Transform parent,string name,float x,float y,float w,float min,float max,float initial,Action<float> change)
        {
            var row=Box(parent,name,x,y,w,24);
            Fill(row,Clear,0,true);
            Fill(Box(row,"Track",0,10,w,4),Hover,2);
            var area=Box(row,"Progress",0,0,w,24);
            var fill=Box(area,"Value",0,0,w,4);
            Fill(fill,Sea,2);
            fill.anchorMin=new Vector2(0,.5f); fill.anchorMax=new Vector2(1,.5f);
            fill.pivot=C;
            fill.anchoredPosition=Vector2.zero;
            fill.sizeDelta=new Vector2(0,-20);
            var handle=Box(row,"Grip",0,0,14,14);
            var knob=Fill(handle,Paper,7,true);
            handle.pivot=C;
            handle.anchorMin=handle.anchorMax=C;
            handle.anchoredPosition=Vector2.zero;
            handle.sizeDelta=new Vector2(14,-10);
            var slider=row.gameObject.AddComponent<UnityEngine.UI.Slider>();
            slider.fillRect=fill;
            slider.handleRect=handle;
            slider.targetGraphic=knob;
            slider.navigation=new UnityEngine.UI.Navigation {mode=UnityEngine.UI.Navigation.Mode.None};
            slider.minValue=min;
            slider.maxValue=max;
            slider.SetValueWithoutNotify(initial);
            slider.onValueChanged.AddListener(v=>change(v));
            return slider;
        }

        void Release(TMP_FontAsset face)
        {
            if (!face) return;
            foreach (var texture in face.atlasTextures) if (texture) Object.Destroy(texture);
            Object.Destroy(face.material);
            Object.Destroy(face);
        }

        public void Dispose()
        {
            if (Root) Object.Destroy(Root.gameObject);
            if (input) Object.Destroy(input);
            Object.Destroy(round);
            Object.Destroy(paper);
            Release(medium);
            Release(bold);
        }
    }
}
