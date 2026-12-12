using System;
using TMPro;
using UnityEngine;
using static EarthSandbox.Skin;
using Button=UnityEngine.UI.Button;
using Slider=UnityEngine.UI.Slider;

namespace EarthSandbox
{
    public sealed partial class Hud
    {
        const int Bar=972,Lead=15;
        RectTransform timeline,branchBar;
        Slider slider;
        Button review,branch,previousMark,nextMark,home,weatherKey,exampleKey,clearGauges,pin;
        TextMeshProUGUI playhead,range,anchorTime,origin;
        readonly Button[] cues=new Button[16];
        readonly Signal[] incidents=new Signal[16];
        Button eventCamera;
        int lastIncident=-1;
        readonly RectTransform[] stems=new RectTransform[16];
        bool followingCamera;
        Button recordedCamera;
        TextMeshProUGUI recordedCaption;
        int cueCount;
        long lastHead=-1;
        int historyGeneration=-1;
        string warning;

        static string Stamp(long tick) =>
            $"{tick/(60*60):00}:{tick/60%60:00}.{tick*100/60%100:00}";

        void BuildHistory(RectTransform bar)
        {
            review=ui.Press(bar,"기록",366,6,84,42,Review);
            ui.Icon(review.transform,Mark.Clock,9,10,22,Sea);
            ui.Label(review.transform,"기록",39,0,41,42,15,Paper,true);

            branchBar=ui.Panel(ui.Root,"Branch",20,84,262,49);
            ui.Icon(branchBar,Mark.Shuffle,13,14,21,Sun);
            origin=ui.Label(branchBar,"",43,0,95,49,14,Sun,true);
            ui.Button(branchBar,"분기 종료 · 원본",137,7,117,35,game.ReturnToOriginal,false,14);
            timeline=ui.Panel(ui.Root,"Timeline",0,-20,1020,164,BC);
            ui.Icon(timeline,Mark.Clock,20,17,23,Sea);
            playhead=ui.Label(timeline,"",53,8,250,40,18,Paper,true);
            previousMark=ui.Symbol(timeline,Mark.Prev,248,9,38,()=>Jump(-1),out _);
            ui.Label(timeline,"사건",288,7,50,42,14,Subtle,true,TextAlignmentOptions.Midline);
            nextMark=ui.Symbol(timeline,Mark.Next,339,9,38,()=>Jump(1),out _);
            eventCamera=ui.Button(timeline,"사건 근접   C",387,10,125,37,CloseToEvent);
            recordedCamera=ui.Press(timeline,"Recorded lens",521,10,146,37,ReplayLens,Card);
            ui.Icon(recordedCamera.transform,Mark.Camera,12,8,21,Sea);
            recordedCaption=ui.Label(recordedCamera.transform,"",42,0,102,37,15,Paper,true);
            ui.Button(timeline,"프레임 출력",677,10,136,37,OptionsForExport);
            ui.Button(timeline,"현재로 복귀   L",823,10,179,37,Review,true);
            ui.Separator(timeline,20,54,980,1);
            slider=ui.Slider(timeline,"Seek",24,87,Bar,0,1,0,v=>
            {
                if (game.Reviewing) game.Seek(game.History.First+Mathf.RoundToInt(v));
            });
            slider.wholeNumbers=true;
            for (int i=0;i<cues.Length;i++)
            {
                int j=i;
                var stem=Box(timeline,"Tick",0,83,2,12);
                ui.Fill(stem,Sun,1);
                stems[i]=stem;
                var b=ui.Press(timeline,"Event "+i,0,58,58,27,()=>BeforeEvent(incidents[j].Tick),Card,6);
                ui.Label(b.transform,"",0,0,58,27,13,Sun,true,TextAlignmentOptions.Midline);
                cues[i]=b;
            }
            range=ui.Label(timeline,"",23,112,459,43,14,Subtle);
            anchorTime=ui.Label(timeline,"",472,112,336,43,14,Subtle,false,TextAlignmentOptions.MidlineRight);
            branch=ui.Button(timeline,"여기서 분기",825,115,177,37,()=>game.Branch());
            BuildOutput();
        }

        void Review()
        {
            Close();
            if (!Visible) SetVisible(true);
            if (game.Reviewing) { game.ReturnToLive(); return; }
            if (!game.Review())
            {
                Report(game.PlaybackError??"한 단계 이상 진행하면 최근 기록을 볼 수 있습니다.");
                return;
            }
            game.Seek(Math.Max(game.History.First,game.History.Last-180));
        }

        void CloseToEvent()
        {
            if (!game.Reviewing || cueCount==0) return;
            ReleaseLens();
            long tick=game.World.Tick;
            var best=incidents[0];
            for (int i=1;i<cueCount;i++)
                if (Math.Abs(incidents[i].Tick-tick)<Math.Abs(best.Tick-tick)) best=incidents[i];
            game.Eye.AtEvent(game.World,best,game.History.Marks,lastIncident==best.Sequence);
            lastIncident=best.Sequence;
        }

        void ReplayLens()
        {
            followingCamera=!followingCamera;
            SyncCamera();
            if (followingCamera) game.Eye.Restore(game.History.RecordedEye);
        }

        void SyncCamera()
        {
            recordedCaption.text=followingCamera ? "시점 따라가는 중" : "당시 시점";
            recordedCaption.fontSize=followingCamera ? 13 : 15;
            Tint(recordedCamera,followingCamera ? Hover : Card);
        }

        internal bool LockedToRecord => game.Reviewing && followingCamera && !game.Export.Active;
        internal void ReleaseLens()
        {
            if (!followingCamera) return;
            followingCamera=false;
            SyncCamera();
        }

        void BeforeEvent(long eventTick) => game.Seek(Math.Max(game.History.First,eventTick-Lead));

        void Jump(int direction)
        {
            long tick=game.World.Tick;
            for (int i=0;i<cueCount;i++)
            {
                long value=incidents[direction>0 ? i : cueCount-i-1].Tick;
                long adjusted=Math.Max(game.History.First,value-Lead);
                if ((adjusted-tick)*direction<=0) continue;
                BeforeEvent(value);
                return;
            }
            game.Seek(direction>0 ? game.History.Last : game.History.First);
        }

        static int Weight(Occurrence kind) => kind switch
        {
            Occurrence.Entry or Occurrence.Strike or Occurrence.BedHit=>5,
            Occurrence.Break or Occurrence.Slip or Occurrence.Flash=>4,
            Occurrence.Flame or Occurrence.Freeze=>3,
            Occurrence.Release=>2,
            _=>1
        };

        static string Name(Occurrence kind) => kind switch
        {
            Occurrence.Entry=>"입수", Occurrence.BedHit=>"바닥", Occurrence.Break=>"파단",
            Occurrence.Slip=>"지진", Occurrence.Flame=>"발화", Occurrence.Freeze=>"결빙",
            Occurrence.Flash=>"발광", Occurrence.Strike=>"충돌", Occurrence.Release=>"이탈",_=>"접촉"
        };

        void IndexEvents()
        {
            var h=game.History;
            float scale=Bar/(float)(h.Last-h.First);
            cueCount=0;
            var sorted=new System.Collections.Generic.List<Signal>(h.Marks);
            sorted.Sort((a,b)=>
            {
                int priority=Weight(b.Kind)-Weight(a.Kind);
                return priority!=0 ? priority : a.Sequence.CompareTo(b.Sequence);
            });
            // Keep the first significant contact in a cluster. Tick locations
            // stay exact even when the end labels need to shift inwards.
            var visible=new System.Collections.Generic.List<Signal>();
            float Label(long tick) => Mathf.Clamp((tick-h.First)*scale+24,42,978);
            foreach (var mark in sorted)
            {
                if (mark.Tick<h.First || mark.Tick>h.Last) continue;
                bool busy=false;
                foreach (var other in visible)
                    if (Mathf.Abs(Label(mark.Tick)-Label(other.Tick))<62) { busy=true;break; }
                if (busy) continue;
                visible.Add(mark);
                if (visible.Count==cues.Length) break;
            }
            visible.Sort((a,b)=>a.Tick.CompareTo(b.Tick));
            foreach (var mark in visible)
            {
                int i=cueCount++;
                incidents[i]=mark;
                stems[i].anchoredPosition=new Vector2((mark.Tick-h.First)*scale+23,-83);
                ((RectTransform)cues[i].transform).anchoredPosition=new Vector2(Label(mark.Tick)-29,-58);
                cues[i].GetComponentInChildren<TextMeshProUGUI>(true).text=Name(mark.Kind);
            }
            for (int i=0;i<cues.Length;i++)
            {
                cues[i].gameObject.SetActive(i<cueCount);
                stems[i].gameObject.SetActive(i<cueCount);
            }
            lastIncident=-1;
            eventCamera.interactable=previousMark.interactable=nextMark.interactable=cueCount!=0;
            slider.maxValue=h.Last-h.First;
            range.text=$"{Stamp(h.First)}  –  {Stamp(h.Last)}     "+(h.Trimmed?"이전 기록 만료":"표식을 누르면 사건 직전으로 이동");
        }

        void RefreshHistory()
        {
            bool reading=game.Reviewing;
            if (historyGeneration!=game.World.Generation || timeline.gameObject.activeSelf!=reading)
            {
                historyGeneration=game.World.Generation;
                lastHead=-1;
                followingCamera=false;
                SyncCamera();
                Tint(review,reading ? Hover : Clear);
                dock.gameObject.SetActive(!reading);
                timeline.gameObject.SetActive(reading);
                branchBar.gameObject.SetActive(game.InBranch && !reading);
                home.interactable=weatherKey.interactable=exampleKey.interactable=!reading;
                clearGauges.gameObject.SetActive(!reading);
                pin.gameObject.SetActive(!reading);
                readout.anchoredPosition=new Vector2(20,reading?195:117);
                station.anchoredPosition=new Vector2(20,reading?195:23);
                measureHint.text=reading ? "이 시각에 기록된 계측점이 없습니다." :
                    "관찰 도구로 지점을 선택한 뒤 P 키로 추가하세요.\n고정한 지점은 화면 밖에서도 계속 기록합니다.";
                if (game.InBranch) origin.text="분기  "+Stamp(game.BranchPoint);
                if (reading) IndexEvents();
            }
            if (reading && lastHead!=game.World.Tick)
            {
                long tick=lastHead=game.World.Tick;
                playhead.text=$"{(game.InBranch?"분기 기록":"기록 재생")}    {Stamp(tick)}";
                slider.SetValueWithoutNotify(tick-game.History.First);
                branch.gameObject.SetActive(game.CanBranch);
                anchorTime.text=game.CanBranch ? "복원 시각   "+Stamp(game.RestoreTick) : "분기 안에서는 새 분기를 만들 수 없습니다.";
                for (int j=0;j<cueCount;j++)
                    Tint(cues[j],Math.Abs(incidents[j].Tick-tick)<=Lead ? Hover : Card);
            }
            string error=game.PlaybackError??game.History.Error;
            if (error!=null && error!=warning) Report(error);
            warning=error;
            RefreshOutput();
        }
    }
}
