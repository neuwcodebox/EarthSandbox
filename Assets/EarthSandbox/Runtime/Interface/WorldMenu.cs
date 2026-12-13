using System;
using TMPro;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;
using static EarthSandbox.Skin;
using Object=UnityEngine.Object;

namespace EarthSandbox
{
    /// <summary>Preview runs the same height function with an independent seed stream. No changes until Apply.</summary>
    sealed class WorldMenu : IDisposable
    {
        const int Size=320;
        readonly Skin skin;
        readonly SandboxGame game;
        readonly TMP_InputField seed;
        readonly TextMeshProUGUI hint, legend;
        static readonly string[] Regions={"산악 계곡","빙하 협곡","칼데라","삼각주","층상 고원","군도","쌍둥이 호수"};
        readonly Texture2D map;
        readonly Parameter[] rows = new Parameter[6];
        readonly UnityEngine.UI.Button create,plant;
        readonly Action dismiss;
        public readonly RectTransform Root;
        WorldOptions pending;
        bool redraw;

        public WorldMenu(Skin skin,SandboxGame game,Action dismiss)
        {
            this.skin=skin;
            this.game=game;
            this.dismiss=dismiss;
            Root=Box(skin.Root,"New Basin",0,0,1,1);
            Stretch(Root);
            skin.Fill(Root,new Color(0,.019f,.038f,.52f),0,true);
            var panel=skin.Panel(Root,"Basin Design",0,0,756,528,C);
            skin.Label(panel,"새 세계",28,18,300,36,25,Paper,true);
            skin.Symbol(panel,Mark.Close,699,14,40,dismiss,out _);
            skin.Separator(panel,24,67,708,1);
            map=new Texture2D(Size,Size,TextureFormat.RGBA32,false) {name="Basin relief",wrapMode=TextureWrapMode.Clamp};
            var picture=Box(panel,"Map",28,86,320,320).gameObject.AddComponent<UnityEngine.UI.RawImage>();
            picture.texture=map;
            picture.raycastTarget=false;
            legend=skin.Label(panel,"",28,411,320,24,14,Subtle);
            skin.Label(panel,"시드",384,84,65,37,16,Paper,true);
            var field=Box(panel,"Seed",461,84,213,37);
            var bg=skin.Fill(field,Card,8,true);
            var view=Box(field,"Value",12,0,188,37);
            view.gameObject.AddComponent<UnityEngine.UI.RectMask2D>();
            var value=skin.Label(view,"",0,0,188,37,17,Paper,true);
            seed=field.gameObject.AddComponent<TMP_InputField>();
            seed.targetGraphic=bg;
            seed.textViewport=view;
            seed.textComponent=value;
            seed.contentType=TMP_InputField.ContentType.IntegerNumber;
            seed.characterLimit=11;
            seed.lineType=TMP_InputField.LineType.SingleLine;
            seed.onValueChanged.AddListener(s=>redraw=true);
            skin.Symbol(panel,Mark.Shuffle,686,84,37,()=>seed.text=unchecked(Environment.TickCount*137+pending.Seed*397).ToString(),out _);
            for (int i=0;i<rows.Length;i++)
                rows[i]=new Parameter(skin,panel,384,134+52*i,338);
            skin.Separator(panel,24,455,708,1);
            hint=skin.Label(panel,"",28,466,287,46,14,Subtle);
            plant=skin.Button(panel,"식생만 적용",318,471,132,40,()=>
            {
                dismiss();
                game.Plant(pending.TreeCover);
            });
            skin.Button(panel,"기본값",462,471,110,40,()=>Set(WorldOptions.Default));
            create=skin.Button(panel,"세계 생성",584,471,144,40,Generate,true);
            Root.gameObject.SetActive(false);
        }

        void Set(WorldOptions options)
        {
            pending=options;
            seed.SetTextWithoutNotify(pending.Seed.ToString());
            rows[0].Bind("산지 기복","%",0,1,pending.Mountains,v=>{ pending.Mountains=v; redraw=true; });
            rows[1].Bind("해안 비율","%",0,1,pending.Coast,v=>{ pending.Coast=v; redraw=true; });
            rows[2].Bind("식생 밀도","%",0,1,pending.TreeCover,v=>{ pending.TreeCover=v; redraw=true; });
            rows[3].Bind("습도","%",0,1,pending.Climate,v=>{ pending.Climate=v; redraw=true; });
            rows[4].Bind("계절 진행","%",0,1,pending.Season,v=>{ pending.Season=v; redraw=true; });
            rows[5].Bind("개발 밀도","%",0,1,pending.Settlement,v=>{ pending.Settlement=v; redraw=true; });
            redraw=true;
        }

        public void Open()
        {
            Set(game.Options);
            Root.gameObject.SetActive(true);
            Update();
        }

        void Generate()
        {
            if (!int.TryParse(seed.text,out pending.Seed)) return;
            dismiss();
            game.Generate(pending);
        }

        public void Update()
        {
            if (!redraw || !Root.gameObject.activeInHierarchy) return;
            redraw=false;
            bool valid=int.TryParse(seed.text,out pending.Seed);
            bool thinning=valid && !Mathf.Approximately(pending.TreeCover,game.Options.TreeCover);
            plant.interactable=thinning;
            hint.text=!valid ? "시드에는 32비트 정수를 입력하세요." : thinning ?
                "식생만 적용하면 현재 지형과 실험이 유지됩니다." :
                "세계 생성 시 현재 실험이 초기화됩니다.";
            create.interactable=valid;
            if (!valid) return;
            var pixels=map.GetRawTextureData<Color32>();
            var model=new Geography(pending);
            legend.text=$"북쪽 ↑    {Regions[(int)model.Form]}    ·    {Basin.Span} × {Basin.Span} m";
            new Atlas { Model=model, Pixels=pixels }.Schedule(pixels.Length,256).Complete();
            foreach (var plot in Settlement.Plan(model))
            {
                int x=(int)round((plot.x+Basin.Radius)*(Size-1f)/Basin.Span);
                int z=(int)round((plot.z+Basin.Radius)*(Size-1f)/Basin.Span);
                for (int r=-2;r<=2;r++)
                for (int c=-2;c<=2;c++)
                    pixels[x+c+(z+r)*Size]=max(abs(r),abs(c))<2 ?
                        new Color32(255,210,129,255) : new Color32(84,57,37,255);
            }
            map.Apply(false,false);
        }

        public void Dispose() => Object.Destroy(map);

        [BurstCompile(CompileSynchronously = true)]
        struct Atlas : IJobParallelFor
        {
            public Geography Model;
            [WriteOnly] public NativeArray<Color32> Pixels;
            public void Execute(int index)
            {
                float2 q=new float2(index%Size,index/Size)*Basin.Span/(Size-1f)-Basin.Radius;
                float h=Model.Elevation(q);
                float depth=Model.Stage(q.y)-h;
                float n=Model.Elevation(q-float2(1,-1))-h;
                float shade=saturate(.56f+.26f*n);
                float3 land=lerp(float3(.71f,.66f,.43f),float3(.36f,.52f,.32f),saturate(-depth*.23f));
                float cover=noise.snoise(q*.015f+Model.Phase);
                land=lerp(land,float3(.13f,.29f,.24f),saturate(Model.Options.TreeCover+.33f*cover-.26f));
                land=lerp(land,float3(.61f,.58f,.52f),saturate(h*.013f+abs(n)*.31f));
                land*=.61f+shade*.84f;
                float3 lake=lerp(float3(.39f,.72f,.72f),float3(.042f,.20f,.28f),saturate(depth*.088f));
                float3 c=depth>0 ? lake : land;
                float2 grid=abs(frac(q/64+.5f)-.5f);
                if (min(grid.x,grid.y)<.007f) c=lerp(c,1,.11f);
                c=saturate(c)*255;
                Pixels[index]=new Color32((byte)c.x,(byte)c.y,(byte)c.z,255);
            }
        }
    }
}
