using System;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using static EarthSandbox.Skin;

namespace EarthSandbox
{
    public sealed partial class Hud : IDisposable
    {
        enum Page { None, World, Views, Weather, Examples, Help, Settings }
        readonly SandboxGame game;
        readonly Skin ui;
        readonly WorldMenu worldMenu;
        readonly TextMeshProUGUI seed,clock,rate,notice;
        readonly Glyph pause;
        readonly RectTransform status, shade, welcome;
        readonly RectTransform[] pages=new RectTransform[(int)Page.Settings+1];
        readonly UnityEngine.UI.Button[] choices;
        readonly TextMeshProUGUI[] names;
        readonly Glyph[] icons;
        readonly Parameter[] weather=new Parameter[4];
        static Color Highlight(Tool tool) => tool is Tool.Inspect or Tool.Hand or Tool.Pour or
            Tool.Wind or Tool.Rain or Tool.Cool or Tool.Tsunami or Tool.Tornado ? Sea : Sun;
        Tool selected=(Tool)(-1);
        Page open;
        int generation;
        bool pausedBeforeMenu;
        public bool Modal => open==Page.World || open==Page.Help || open==Page.Settings;
        public bool Visible => ui.Root.gameObject.activeSelf;
        public bool PointerBlocked => Modal || Mouse.current==null || ui.Over(Mouse.current.position.ReadValue());

        public Hud(SandboxGame game)
        {
            this.game=game;
            ui=new Skin();
            var top=ui.Panel(ui.Root,"World",20,20,242,54);
            var home=ui.Press(top,"New world",5,5,232,44,()=>Toggle(Page.World));
            ui.Icon(home.transform,Mark.World,7,4,36,Sun);
            ui.Label(home.transform,"EarthSandbox",53,2,151,24,19,Paper,true);
            seed=ui.Label(home.transform,"",54,25,150,17,12.5f,Subtle);
            ui.Icon(home.transform,Mark.Down,201,13,18,Subtle);

            var controls=ui.Panel(ui.Root,"Explore",271,20,440,54);
            MenuKey(controls,"보기",Mark.Compass,6,Page.Views);
            MenuKey(controls,"날씨",Mark.Weather,96,Page.Weather);
            MenuKey(controls,"실험",Mark.Lab,186,Page.Examples);
            var meter=ui.Press(controls,"계측",276,6,84,42,()=>{ Close(); ShowMeters(!showingMeters); });
            ui.Icon(meter.transform,Mark.Wave,9,10,22,Subtle);
            ui.Label(meter.transform,"계측",39,0,41,42,15,Paper,true);
            ui.Separator(controls,365,13,1,28);
            ui.Symbol(controls,Mark.Help,383,7,40,()=>Toggle(Page.Help),out _);

            var timing=ui.Panel(ui.Root,"Time",-20,20,427,54,TR);
            ui.Symbol(timing,Mark.Pause,7,7,40,game.TogglePause,out pause,true);
            ui.Symbol(timing,Mark.Step,50,7,40,game.AdvanceOne,out _);
            ui.Separator(timing,94,13,1,28);
            ui.Symbol(timing,Mark.Prev,100,9,36,()=>SetRate(.5f),out _);
            var normal=ui.Press(timing,"Normal speed",138,8,71,38,()=>game.Clock.Speed=1);
            rate=ui.Label(normal.transform,"1×",0,0,71,38,16,Paper,true,TextAlignmentOptions.Midline);
            ui.Symbol(timing,Mark.Next,211,9,36,()=>SetRate(2),out _);
            ui.Separator(timing,252,13,1,28);
            clock=ui.Label(timing,"",256,7,117,40,17,Sea,true,TextAlignmentOptions.Midline);
            ui.Symbol(timing,Mark.Reset,379,7,40,Restart,out _);

            status=ui.Panel(ui.Root,"Activity",0,82,342,35,TC);
            notice=ui.Label(status,"",0,0,342,35,14,Sun,true,TextAlignmentOptions.Midline);
            status.gameObject.SetActive(false);

            int count=(int)Tool.Eruption+1;
            choices=new UnityEngine.UI.Button[count];
            names=new TextMeshProUGUI[count];
            icons=new Glyph[count];
            float width=count*53+16+36;
            var dock=ui.Panel(ui.Root,"Tools",0,-21,width,82,BC);
            float x=9;
            for (int j=0;j<count;++j)
            {
                if (j==2 || j==7 || j==10)
                {
                    ui.Separator(dock,x+4,18,1,46);
                    x+=12;
                }
                Tool command=(Tool)j;
                var tool=game.Input.For(command);
                var button=ui.Press(dock,command.ToString(),x,8,51,66,()=>Choose(command),Clear,10);
                choices[j]=button;
                icons[j]=ui.Icon(button.transform,(Mark)j,12.5f,8,26);
                names[j]=ui.Label(button.transform,tool.Name,0,37,51,24,14,Paper,true,TextAlignmentOptions.Midline);
                x+=53;
            }
            welcome=Box(ui.Root,"First controls",0,-115,463,38,BC);
            ui.Fill(welcome,Ink,12);
            ui.Label(welcome,"WASD",17,0,52,38,14,Sea,true);
            ui.Label(welcome,"이동",65,0,45,38,14);
            ui.Separator(welcome,105,11,1,16);
            ui.Label(welcome,"우클릭 드래그",121,0,91,38,14,Sea,true);
            ui.Label(welcome,"둘러보기",209,0,62,38,14);
            ui.Separator(welcome,275,11,1,16);
            ui.Label(welcome,"B",292,0,16,38,14,Sun,true);
            ui.Label(welcome,"실험",309,0,36,38,14);
            ui.Separator(welcome,350,11,1,16);
            ui.Label(welcome,"F1",366,0,30,38,14,Sea,true);
            ui.Label(welcome,"조작법",391,0,58,38,14);

            var gear=ui.Panel(ui.Root,"Preferences",-20,-21,54,54,BR);
            ui.Symbol(gear,Mark.Settings,6,6,42,()=>Toggle(Page.Settings),out _);
            shade=Box(ui.Root,"Modal backdrop",0,0,1,1);
            Stretch(shade);
            ui.Fill(shade,new Color(0,.019f,.038f,.5f),0,true);
            shade.gameObject.SetActive(false);
            BuildTools();
            BuildMeters();
            BuildViews();
            BuildWeather();
            BuildExamples();
            BuildHelp();
            BuildSettings();
            worldMenu=new WorldMenu(ui,game,Close);
            pages[(int)Page.World]=worldMenu.Root;
            generation=game.World.Generation;
            Update();
        }

        void MenuKey(RectTransform group,string name,Mark mark,float x,Page page)
        {
            var button=ui.Press(group,name,x,6,84,42,()=>Toggle(page));
            ui.Icon(button.transform,mark,9,10,22,Subtle);
            ui.Label(button.transform,name,39,0,41,42,15,Paper,true);
        }

        RectTransform Panel(Page page,string name,float x,float y,float w,float h,bool modal=false)
        {
            var panel=ui.Panel(ui.Root,page.ToString(),x,y,w,h,modal?C:TL);
            pages[(int)page]=panel;
            ui.Label(panel,name,20,11,w-65,36,20,Paper,true);
            ui.Symbol(panel,Mark.Close,w-50,9,38,Close,out _);
            ui.Separator(panel,18,55,w-36,1);
            panel.gameObject.SetActive(false);
            return panel;
        }

        void Toggle(Page page)
        {
            if (open==page) { Close(); return; }
            Close();
            if (!Visible) SetVisible(true);
            open=page;
            if (Modal && page!=Page.World)
            {
                shade.SetAsLastSibling();
                shade.gameObject.SetActive(true);
            }
            if (page==Page.Settings) fov.Set(game.Eye.Lens.fieldOfView);
            var rt=pages[(int)page];
            rt.SetAsLastSibling();
            rt.gameObject.SetActive(true);
            if (Modal)
            {
                pausedBeforeMenu=game.Clock.Paused;
                game.Clock.Pause(true);
            }
            if (open==Page.World) worldMenu.Open();
            if (open==Page.Weather) SyncWeather();
            game.Input.Cancel();
        }

        public void Close()
        {
            if (open==Page.None) return;
            pages[(int)open].gameObject.SetActive(false);
            shade.gameObject.SetActive(false);
            if (Modal) game.Clock.Pause(pausedBeforeMenu);
            open=Page.None;
        }

        void Choose(Tool command)
        {
            Close();
            game.Input.Select(command);
            game.Input.Deselect();
        }

        void Restart()
        {
            Close();
            game.Restart();
        }

        void SetRate(float factor) => game.Clock.Speed=Mathf.Clamp(game.Clock.Speed*factor,1f/32,4);

        public bool Keys(Keyboard keyboard)
        {
            if (welcome.gameObject.activeSelf && Application.isFocused &&
                (keyboard?.anyKey.wasPressedThisFrame==true || Mouse.current?.leftButton.wasPressedThisFrame==true ||
                 Mouse.current?.rightButton.wasPressedThisFrame==true))
                welcome.gameObject.SetActive(false);
            if (keyboard==null) return Modal;
            if (keyboard.escapeKey.wasPressedThisFrame && open!=Page.None)
            {
                Close();
                return true;
            }
            if (open==Page.World) return true;
            if (keyboard.f1Key.wasPressedThisFrame) { Toggle(Page.Help); return true; }
            if (!Modal)
            {
                if (keyboard.cKey.wasPressedThisFrame && game.Input.Selection.Valid)
                    game.Eye.Approach(game.World,game.Input.Selection);
                if (keyboard.hKey.wasPressedThisFrame) SetVisible(!Visible);
                if (keyboard.tabKey.wasPressedThisFrame) Toggle(Page.Views);
                for (int i=0;i<layers.Length;i++)
                    if (keyboard[(Key)((int)Key.F2+i)].wasPressedThisFrame) SelectLayer(i);
                if (keyboard.mKey.wasPressedThisFrame) Toggle(Page.World);
                if (keyboard.xKey.wasPressedThisFrame) game.World.Actions.StopSources();
                if (keyboard.tKey.wasPressedThisFrame) Track();
                if (keyboard.iKey.wasPressedThisFrame) ShowMeters(!showingMeters);
                if (keyboard.pKey.wasPressedThisFrame) AddGauge();
                if (keyboard.bKey.wasPressedThisFrame) Toggle(Page.Examples);
            }
            return Modal;
        }

        public void SetVisible(bool visible)
        {
            if (!visible)
            {
                Close();
                welcome.gameObject.SetActive(false);
            }
            game.Input.Hidden=!visible;
            game.View.ShowBoundary=visible && boundary;
            ui.Root.gameObject.SetActive(visible);
        }

        public void Update()
        {
            if (!Visible) return;
            if (generation!=game.World.Generation)
            {
                generation=game.World.Generation;
                selected=(Tool)(-1);
                // A new world can use the same clock tick as the previous one.
                lastChart=measuredAt=-1;
            }
            if (open==Page.Settings) RefreshDisplay();
            worldMenu.Update();
            var time=game.Clock;
            long tick=time.Tick;
            long hundredths=tick*100/SimulationClock.Frequency;
            clock.SetText("{0:00}:{1:00}.{2:00}",hundredths/6000,hundredths/100%60,hundredths%100);
            pause.Mark=time.Paused ? Mark.Play : Mark.Pause;
            int queue=game.World.Actions.Pending;
            bool blastFull=game.Input.Current==Tool.Blast && !game.World.Actions.CanDrop(game.Input.Settings.Count);
            bool full=blastFull || game.World.Actions.SkyFull;
            bool note=queue>0 || time.Paused || time.Limited || full;
            if (note!=status.gameObject.activeSelf) status.gameObject.SetActive(note);
            if (note) notice.text=blastFull ? "폭발 대기열이 가득 찼습니다   ·   X 중지" : full ? "천체 경로가 가득 찼습니다   ·   진행 후 추가" : queue>0 ? $"입력 {queue}건 대기 중   ·   진행 시 적용   /   Esc 취소" :
                time.Paused ? "일시정지   ·   Space 재개   /   마침표로 한 단계" : "처리량 한도   ·   모의 속도 조절 중";
            if (shownSpeed!=time.Speed)
            {
                shownSpeed=time.Speed;
                rate.text=time.Speed<1 ? $"1/{Mathf.RoundToInt(1/time.Speed)}×" : $"{time.Speed:0.#}×";
            }
            if (shownSeed!=game.Options.Seed)
            {
                shownSeed=game.Options.Seed;
                seed.text="시드  "+shownSeed;
            }
            if (selected!=game.Input.Current)
            {
                selected=game.Input.Current;
                for (int i=0;i<choices.Length;i++)
                {
                    bool active=(int)selected==i;
                    Tint(choices[i],active ? Highlight(selected) : Clear);
                    icons[i].color=active ? Ink : Paper;
                    names[i].color=active ? Ink : Paper;
                }
                Configure();
            }
            RefreshTools();
            ReadField();
            RefreshMeters();
        }

        float shownSpeed;
        int? shownSeed;

        public void Dispose()
        {
            worldMenu.Dispose();
            ui.Dispose();
        }
    }
}
