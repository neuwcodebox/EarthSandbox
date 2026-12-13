using TMPro;
using UnityEngine;
using static EarthSandbox.Skin;

namespace EarthSandbox
{
    public sealed partial class Hud
    {
        float strength, heading;
        readonly string[] layers={"기본 화면","표면 온도","공기 압력파","지반 진동","수심과 물살","바람","지형 높이","침식과 퇴적"};
        readonly string[] hints={"자연색으로 보기","가열과 냉각","압축과 팽창","지표의 움직임","깊이와 흐름 방향","풍속과 방향","등고선 간격 10 m","깎인 곳과 쌓인 곳"};
        readonly string[] scales={"","저온|100 °C|600 °C|고온","팽창|약한 팽창|약한 압축|압축","정지|약함|중간|강함","얕음|2 m|8 m|깊음","잔잔함|5 m/s|12 m/s|강풍","해저|0 m|50 m|100 m","깊게 파임|깎임|쌓임|높게 쌓임"};
        readonly Color32[] palettes={
            new(66,146,206,255),new(211,88,174,255),new(255,121,43,255),new(255,246,147,255),
            new(39,183,251,255),new(96,219,219,255),new(244,177,82,255),new(255,87,42,255),
            new(82,104,139,255),new(60,221,181,255),new(241,216,73,255),new(251,76,32,255),
            new(94,236,209,255),new(35,167,200,255),new(57,93,213,255),new(56,46,126,255),
            new(82,104,139,255),new(70,216,193,255),new(255,206,95,255),new(255,91,53,255),
            new(48,102,173,255),new(114,207,169,255),new(215,174,111,255),new(250,242,225,255),
            new(243,66,38,255),new(250,175,68,255),new(59,195,165,255),new(74,208,252,255)
        };
        readonly UnityEngine.UI.Button[] layerKeys=new UnityEngine.UI.Button[8];
        readonly TextMeshProUGUI[] legendTicks=new TextMeshProUGUI[4];
        readonly UnityEngine.UI.Image[] bars=new UnityEngine.UI.Image[4];
        RectTransform legend;
        TextMeshProUGUI layerName,boundaryState,fieldLabel,fieldValue;
        static readonly string[] headings={"북쪽","북동쪽","동쪽","남동쪽","남쪽","남서쪽","서쪽","북서쪽"};
        bool boundary=true;
        Parameter fov;

        void BuildViews()
        {
            legend=Box(ui.Root,"Legend",0,-115,613,58,BC);
            ui.Fill(legend,Ink,13);
            layerName=ui.Label(legend,"",16,4,111,27,16,Paper,true);
            ui.Label(legend,"F2  기본 화면",16,28,110,22,13,Subtle);
            for(int i=0;i<4;i++)
            {
                bars[i]=ui.Fill(Box(legend,"Range",128+i*77,14,75,6),Sea,2);
                legendTicks[i]=ui.Label(legend,"",127+i*77,23,77,26,13,Paper,false,TextAlignmentOptions.Midline);
            }
            ui.Separator(legend,453,12,1,34);
            fieldLabel=ui.Label(legend,"",466,4,130,23,13,Subtle,false,TextAlignmentOptions.MidlineRight);
            fieldValue=ui.Label(legend,"",463,25,133,26,16,Sea,true,TextAlignmentOptions.MidlineRight);
            var panel=Panel(Page.Views,"화면 보기",272,84,350,568);
            for(int j=0;j<layers.Length;j++)
            {
                int index=j;
                var b=layerKeys[j]=ui.Press(panel,layers[j],12,65+j*47,326,43,()=>SelectLayer(index),Card);
                ui.Label(b.transform,layers[j],13,0,113,43,16,Paper,true);
                ui.Label(b.transform,hints[j],131,0,143,43,14,Subtle);
                ui.Label(b.transform,"F"+(j+2),273,0,39,43,14,Sea,true,TextAlignmentOptions.MidlineRight);
            }
            var border=ui.Press(panel,"Boundary",12,449,326,43,()=>
            {
                boundary=!boundary;
                game.View.ShowBoundary=boundary;
                boundaryState.text=boundary ? "켜짐" : "꺼짐";
            },Card);
            ui.Label(border.transform,"맵 경계선",13,0,136,43,15,Paper,true);
            boundaryState=ui.Label(border.transform,"켜짐",183,0,129,43,15,Sun,true,TextAlignmentOptions.MidlineRight);
            ui.Separator(panel,17,502,316,1);
            ui.Button(panel,"자유",16,516,100,35,()=>Mode(CameraMode.Free));
            ui.Button(panel,"지상",125,516,100,35,()=>Mode(CameraMode.Walk));
            ui.Button(panel,"고정",234,516,100,35,()=>Mode(CameraMode.Fixed));
            SelectLayer(0);
        }

        void SelectLayer(int index)
        {
            game.View.Layer=index;
            for(int i=0;i<layerKeys.Length;i++) Tint(layerKeys[i],i==index ? Hover : Card);
            legend.gameObject.SetActive(index!=0);
            if(index!=0)
            {
                welcome.gameObject.SetActive(false);
                layerName.text=layers[index];
                var labels=scales[index].Split('|');
                for(int i=0;i<4;i++)
                {
                    legendTicks[i].text=labels[i];
                    bars[i].color=palettes[4*(index-1)+i];
                }
            }
            Close();
        }

        // The cursor reuses the ray already resolved for the active tool.
        // No stations or extra physics queries are needed when changing layers.
        void ReadField()
        {
            var layer=game.View.Layer;
            if (layer==0 || !legend.gameObject.activeSelf) return;
            var hit=game.Input.Hover;
            if (!hit.Valid || Modal || hit.Part is { Removed:true })
            {
                fieldLabel.text="커서 위치";
                fieldValue.text="지형을 가리키세요";
                return;
            }
            var w=game.World;
            var p=hit.Point;
            switch (layer)
            {
                case 1:
                    fieldLabel.text=hit.Part!=null ? partNames[(int)hit.Part.Kind] : hit.Water ? "수면 온도" : "지표 온도";
                    float kelvin=hit.Part?.Temperature ?? w.Thermal.At(p).Temperature;
                    fieldValue.SetText("{0:0.0} °C",kelvin-273.15f);
                    break;
                case 2:
                    float air=w.Waves.Air.Sample(p.x,p.z);
                    fieldLabel.text=air>.05f ? "압축" : air<-.05f ? "팽창" : "기압차";
                    fieldValue.SetText("{0:0.0} Pa",Mathf.Abs(air)<.05f ? 0 : air);
                    break;
                case 3:
                    fieldLabel.text="P파 · S파 (m/s)";
                    fieldValue.SetText("{0:0.00}  /  {1:0.00}",w.Waves.Ground.Sample(p.x,p.z),w.Waves.Shear.Sample(p.x,p.z));
                    break;
                case 4:
                    var column=w.Basin.Sample(p);
                    fieldLabel.SetText("수심  {0:0.00} m",column.Depth);
                    fieldValue.SetText("유속  {0:0.00} m/s",column.Current.magnitude);
                    break;
                case 5:
                    var wind=w.Weather.At(p);
                    fieldLabel.text=headings[Mathf.RoundToInt(Mathf.Atan2(wind.x,wind.y)*Mathf.Rad2Deg/45)&7];
                    fieldValue.SetText("{0:0.0} m/s",Mathf.Sqrt(wind.x*wind.x+wind.y*wind.y));
                    break;
                case 6:
                    fieldLabel.text="바닥 표고";
                    fieldValue.SetText("{0:0.00} m",w.Basin.Height(p.x,p.z));
                    break;
                case 7:
                    float delta=w.Basin.Height(p.x,p.z)-Basin.TerrainAt(w.Basin.Original,p.x,p.z);
                    fieldLabel.text=delta<-.005f ? "깎인 깊이" : delta>.005f ? "쌓인 높이" : "변화량";
                    fieldValue.SetText("{0:0.00} m",Mathf.Abs(delta));
                    break;
            }
        }

        void Mode(CameraMode mode)
        {
            game.Eye.SetMode(mode);
            Close();
        }

        void BuildWeather()
        {
            var panel=Panel(Page.Weather,"유역 전체 날씨",362,84,338,372);
            for (int i=0;i<weather.Length;++i)
                weather[i]=new Parameter(ui,panel,23,70+54*i,292);
            ui.Button(panel,"맑음",18,290,94,38,()=>Weather(2.7f,1.5f,.24f,0));
            ui.Button(panel,"흐림",122,290,94,38,()=>Weather(-4,2,.81f,.06f));
            ui.Button(panel,"폭우",226,290,94,38,()=>Weather(-12,5,.94f,.91f));
            ui.Label(panel,"지형을 유지하고 서서히 전환합니다.",23,331,297,30,13,Subtle);
        }

        void SyncWeather()
        {
            var w=game.World.Weather.State;
            strength=w.TargetWind.magnitude;
            heading=Mathf.Repeat(Mathf.Atan2(w.TargetWind.y,w.TargetWind.x)*Mathf.Rad2Deg,360);
            weather[0].Bind("풍속","m/s",0,34,strength,v=>{ strength=v; Wind(); });
            weather[1].Bind("방향  ·  동쪽 0°","°",0,360,heading,v=>{ heading=v; Wind(); });
            weather[2].Bind("구름","%",0,1,w.TargetCover,v=>game.World.Weather.State.TargetCover=v);
            weather[3].Bind("강수","%",0,1,w.TargetRain,v=>game.World.Weather.State.TargetRain=v);
        }

        void Wind()
        {
            var a=heading*Mathf.Deg2Rad;
            game.World.Weather.State.TargetWind=new Vector2(Mathf.Cos(a),Mathf.Sin(a))*strength;
        }

        void Weather(float x,float z,float cover,float rain)
        {
            game.World.Weather.Set(new Vector2(x,z),cover,rain);
            SyncWeather();
        }

        void BuildExamples()
        {
            var panel=Panel(Page.Examples,"바로 해보는 실험",452,84,362,108+Examples.Names.Length*59);
            for (int i=0;i<Examples.Names.Length;i++)
            {
                int index=i;
                var button=ui.Press(panel,"Example "+i,10,62+i*59,342,56,()=>
                {
                    Close();
                    Examples.Begin(game,(Example)index);
                });
                ui.Label(button.transform,Examples.Names[i],14,4,268,24,16,Paper,true);
                ui.Label(button.transform,Examples.Commands[i],14,28,293,23,13,Subtle);
                ui.Icon(button.transform,Mark.Play,303,18,18,Sun);
            }
            ui.Label(panel,"현재 세계에 적용합니다.  R 키로 처음부터",23,67+Examples.Names.Length*59,313,29,13,Sun);
        }

        void BuildHelp()
        {
            var box=Panel(Page.Help,"관찰과 조작",0,0,618,563,true);
            string[] commands={"오른쪽 버튼 드래그","W A S D   /   Q E","Shift   /   Ctrl","왼쪽 버튼","휠   /   Shift + 휠","Alt + 휠   /   Alt + 클릭",
                "Space   /   마침표","[   ]   /   \\","Tab   /   F2 – F9","G   /   F   /   T   /   F11","P   /   I","C","B   /   M   /   V","H   /   X   /   Esc","R   /   N"};
            string[] actions={"주변 둘러보기","이동   /   하강·상승","빠르게   /   정밀하게 이동","관찰점 선택 또는 드래그 후 놓아 적용",
                "도구 크기   /   높이 또는 세기","화각   /   물속의 대상 선택","정지·재개   /   한 단계 진행","시간 감속·가속   /   1배속",
                "보기 메뉴   /   온도·파동·물·바람·지형 비교","지상   /   고정   /   물체 추적   /   천체 추적","계측점 고정   /   파동과 지층 단면","선택한 곳에 접근   /   수면 위아래 전환","실험 목록   /   세계 생성   /   날씨 전환","화면 숨김   /   유입 중지   /   취소","같은 시드 초기화   /   다음 시드로 생성"};
            for (int i=0;i<commands.Length;i++)
            {
                ui.Label(box,commands[i],25,68+i*29,210,28,15,Sea,true);
                ui.Label(box,actions[i],236,68+i*29,375,28,15);
            }
            ui.Separator(box,22,514,574,1);
            ui.Label(box,"멈춘 동안에도 시점을 옮길 수 있습니다.  정지 중 확정한 조작은 다음 단계에 적용됩니다.",24,517,575,39,14,Subtle);
        }

        TextMeshProUGUI displayInfo,modeName;
        Vector2Int measuredResolution;
        bool measuredFull;

        void RefreshDisplay()
        {
            var size=new Vector2Int(Screen.width,Screen.height);
            if (size==measuredResolution && measuredFull==Screen.fullScreen) return;
            measuredResolution=size;
            measuredFull=Screen.fullScreen;
            displayInfo.text=Application.isEditor ? "게임 뷰   "+size.x+" × "+size.y :
                (measuredFull ? "전체 화면   " : "창 모드   ")+size.x+" × "+size.y;
            modeName.text=measuredFull ? "창 모드로" : "전체 화면으로";
        }

        static void Resolution(int height,bool toggle=false)
        {
            if (Application.isEditor) return;
            bool full=toggle ? !Screen.fullScreen : Screen.fullScreen;
            int w=Display.main.systemWidth,h=Display.main.systemHeight;
            bool fit=height<=0;
            if (fit) height=h;
            float aspect=(float)w/Mathf.Max(1,h);
            if (!full)
            {
                // Leave room for the taskbar and title bar on small desktops.
                if (fit || toggle) height=Mathf.Min(height,Mathf.RoundToInt(.86f*h));
                aspect=Mathf.Min(16f/9,aspect);
            }
            int width=Mathf.RoundToInt(height*aspect*.5f)*2;
            Screen.SetResolution(width,height,full ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed);
        }

        void BuildSettings()
        {
            var box=Panel(Page.Settings,"환경 설정",0,0,388,625,true);
            var eye=game.Eye;
            fov=new Parameter(ui,box,24,64,340);
            fov.Bind("수직 화각","°",16,95,eye.Lens.fieldOfView,v=>eye.Lens.fieldOfView=v);
            var movement=new Parameter(ui,box,24,113,340);
            movement.Bind("이동 속도","배",.25f,3,1,v=>eye.MoveScale=v);
            var turn=new Parameter(ui,box,24,162,340);
            turn.Bind("감도","배",.12f,2.5f,eye.Sensitivity,v=>eye.Sensitivity=v);
            var sound=game.Sounds.Field;
            var volume=new Parameter(ui,box,24,211,340);
            volume.Bind("전체 음량","%",0,1,sound.Master,v=>sound.Master=v);
            var background=new Parameter(ui,box,24,260,340);
            background.Bind("주변음","%",0,1,sound.Background,v=>sound.Background=v);
            var impacts=new Parameter(ui,box,24,309,340);
            impacts.Bind("충돌·파손·지진음","%",0,1,sound.Effects,v=>sound.Effects=v);
            var shake=new Parameter(ui,box,24,358,340);
            shake.Bind("화면 흔들림","%",0,1,eye.ShakeScale,v=>eye.ShakeScale=v);
            displayInfo=ui.Label(box,"",24,413,201,35,16,Sea,true);
            var mode=ui.Button(box,"화면 전환",230,412,135,36,()=>Resolution(Screen.height,true));
            mode.interactable=!Application.isEditor;
            modeName=mode.GetComponentInChildren<TextMeshProUGUI>();
            ui.Button(box,"720p",21,456,78,36,()=>Resolution(720)).interactable=!Application.isEditor;
            ui.Button(box,"1080p",105,456,78,36,()=>Resolution(1080)).interactable=!Application.isEditor;
            ui.Button(box,"1440p",189,456,78,36,()=>Resolution(1440)).interactable=!Application.isEditor;
            ui.Button(box,"화면 맞춤",273,456,92,36,()=>Resolution(0)).interactable=!Application.isEditor;
            ui.Separator(box,23,504,342,1);
            ui.Button(box,"화면 숨기기   H",21,517,168,38,()=>SetVisible(false));
            ui.Button(box,"조작법   F1",198,517,167,38,()=>Toggle(Page.Help));
            ui.Button(box,"게임 종료",21,567,344,38,()=>
            {
                if (Application.isEditor) { Close(); return; }
                Application.Quit();
            });
        }
    }
}
