using TMPro;
using UnityEngine;
using static EarthSandbox.Skin;

namespace EarthSandbox
{
    public sealed partial class Hud
    {
        float strength, heading;
        LensPose? saved;
        Parameter fov;

        void BuildViews()
        {
            var panel=Panel(Page.Views,"관측 시점",272,84,333,493);
            for (int j=0;j<sites.Length;j++)
            {
                int index=j;
                var b=ui.Press(panel,sites[j],10,65+j*35,313,34,()=>
                {
                    ReleaseLens();
                    game.Eye.Visit(game.World,(Lookout)index);
                    Close();
                });
                ui.Label(b.transform,sites[j],12,0,200,34,15);
                ui.Label(b.transform,"F"+(j+2),216,0,84,34,14,Subtle,false,TextAlignmentOptions.MidlineRight);
            }
            ui.Separator(panel,18,386,297,1);
            ui.Button(panel,"자유",16,399,94,33,()=>Mode(CameraMode.Free));
            ui.Button(panel,"지상",118,399,94,33,()=>Mode(CameraMode.Walk));
            ui.Button(panel,"고정",220,399,94,33,()=>Mode(CameraMode.Fixed));
            var restore=ui.Button(panel,"저장한 곳으로",170,440,145,35,()=>
            {
                ReleaseLens();
                if (saved.HasValue) game.Eye.Restore(saved.Value);
                Close();
            });
            restore.interactable=saved.HasValue;
            ui.Button(panel,"이 시점 저장",16,440,145,35,()=>
            {
                saved=game.Eye.Pose;
                restore.interactable=true;
                Close();
            });
        }

        void Mode(CameraMode mode)
        {
            ReleaseLens();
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
                "Space   /   마침표","[   ]   /   \\","F2 – F10   /   T   /   F11","G   /   F","P   /   I","L   /   C","B   /   M   /   V","H   /   X   /   Esc","R   /   N"};
            string[] actions={"주변 둘러보기","이동   /   하강·상승","빠르게   /   정밀하게 이동","관찰점 선택 또는 드래그 후 놓아 적용",
                "도구 크기   /   높이 또는 세기","화각   /   물속의 대상 선택","정지·재개   /   한 단계 진행","시간 감속·가속   /   1배속",
                "관측점 이동   /   물체 추적   /   천체 추적","지상 걷기   /   카메라 고정","계측점 고정   /   파동과 지층 단면","기록 보기·복귀   /   기록 속 사건에 접근","실험 목록   /   세계 생성   /   날씨 전환","화면 숨김   /   유입 중지   /   취소","같은 시드 초기화   /   다음 시드로 생성"};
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
            fov=new Parameter(ui,box,24,72,340);
            fov.Bind("수직 화각","°",16,95,eye.Lens.fieldOfView,v=>eye.Lens.fieldOfView=v);
            var movement=new Parameter(ui,box,24,129,340);
            movement.Bind("이동 속도","배",.25f,3,1,v=>eye.MoveScale=v);
            var turn=new Parameter(ui,box,24,186,340);
            turn.Bind("감도","배",.12f,2.5f,eye.Sensitivity,v=>eye.Sensitivity=v);
            var sound=game.Sounds.Field;
            var volume=new Parameter(ui,box,24,243,340);
            volume.Bind("전체 음량","%",0,1,sound.Master,v=>sound.Master=v);
            var background=new Parameter(ui,box,24,300,340);
            background.Bind("주변음","%",0,1,sound.Background,v=>sound.Background=v);
            var impacts=new Parameter(ui,box,24,357,340);
            impacts.Bind("충돌·파손음","%",0,1,sound.Effects,v=>sound.Effects=v);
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
