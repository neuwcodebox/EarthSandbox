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
        static readonly int[] Widths={1280,1920,2560,3840};
        static readonly int[] Framerates={60,30,15};
        int sizeIndex=1,rateIndex=1,observedExport;
        bool originalLens,binding;
        long startFrame,endFrame;
        Slider startControl,endControl;
        RectTransform outputBlock,progressFill,report,folderButton;
        TextMeshProUGUI startText,endText,planned,formatText,fpsText,cameraText,progressText,reportText;
        string savedFolder;

        void BuildOutput()
        {
            var panel=Panel(Page.Frames,"프레임 출력",0,0,508,486,true);
            ui.Label(panel,"시간 범위",24,66,150,30,16,Paper,true);
            planned=ui.Label(panel,"",140,66,343,30,14,Sea,true,TextAlignmentOptions.MidlineRight);
            startText=ui.Label(panel,"",24,99,180,28,15,Subtle);
            endText=ui.Label(panel,"",24,152,180,28,15,Subtle);
            startControl=ui.Slider(panel,"In",31,125,446,0,1,0,v=>Range(true,v));
            endControl=ui.Slider(panel,"Out",31,178,446,0,1,0,v=>Range(false,v));
            startControl.wholeNumbers=endControl.wholeNumbers=true;
            ui.Separator(panel,22,214,464,1);
            TextMeshProUGUI Option(string caption,int y,Action change)
            {
                ui.Label(panel,caption,24,y,156,39,15,Subtle);
                var button=ui.Press(panel,caption,183,y,300,39,()=> {change(); ShowRange();},Card);
                ui.Icon(button.transform,Mark.Next,267,11,17,Subtle);
                return ui.Label(button.transform,"",15,0,245,39,15,Paper,true);
            }
            formatText=Option("저장 크기",228,()=>sizeIndex=(sizeIndex+1)%Widths.Length);
            fpsText=Option("시간 간격",274,()=>rateIndex=(rateIndex+1)%Framerates.Length);
            cameraText=Option("촬영 시점",320,()=>originalLens=!originalLens);
            ui.Label(panel,"조작 화면을 제외한 PNG와 촬영 정보를 저장합니다.\n완료 후 저장 폴더를 열 수 있습니다.",24,366,464,51,14,Subtle);
            ui.Button(panel,"취소",23,425,134,40,Close);
            ui.Button(panel,"PNG 저장",166,425,317,40,BeginExport,true);

            outputBlock=Box(ui.Root,"Rendering",0,0,1,1);
            Stretch(outputBlock);
            ui.Fill(outputBlock,new Color(0,.013f,.027f,.35f),0,true);
            var busy=ui.Panel(outputBlock,"Progress",0,0,462,166,C);
            ui.Icon(busy,Mark.Camera,21,22,24,Sea);
            progressText=ui.Label(busy,"",56,13,388,40,18,Paper,true);
            ui.Fill(Box(busy,"Rail",24,67,414,6),Hover,3);
            progressFill=Box(busy,"Amount",24,67,0,6);
            ui.Fill(progressFill,Sea,3);
            ui.Button(busy,"출력 중지   Esc",24,100,414,41,game.Export.Cancel);
            outputBlock.gameObject.SetActive(false);

            report=ui.Panel(ui.Root,"Result",0,132,604,62,TC);
            reportText=ui.Label(report,"",18,4,530,54,15,Paper,true);
            var folder=ui.Button(report,"폴더 열기",416,12,124,38,()=>
            {
                if (!string.IsNullOrEmpty(savedFolder)) Application.OpenURL(new Uri(savedFolder).AbsoluteUri);
            });
            folderButton=(RectTransform)folder.transform;
            ui.Symbol(report,Mark.Close,551,11,40,()=>report.gameObject.SetActive(false),out _);
            report.gameObject.SetActive(false);
        }

        void OptionsForExport()
        {
            if (!game.Reviewing) return;
            game.Clock.Pause(true);
            var h=game.History;
            var at=game.World.Tick;
            startFrame=Math.Max(h.First,at-30);
            endFrame=Math.Min(h.Last,at+90);
            originalLens=followingCamera;
            binding=true;
            startControl.maxValue=endControl.maxValue=h.Last-h.First;
            binding=false;
            ShowRange();
            Toggle(Page.Frames);
        }

        void Range(bool first,float value)
        {
            if (binding || !game.Reviewing) return;
            long t=game.History.First+Mathf.RoundToInt(value);
            if (first) { startFrame=t; endFrame=Math.Max(t,endFrame); }
            else { endFrame=t; startFrame=Math.Min(t,startFrame); }
            ShowRange();
        }

        void ShowRange()
        {
            int width=Widths[sizeIndex],fps=Framerates[rateIndex];
            int skip=SimulationClock.Frequency/fps;
            int count=1+(int)((endFrame-startFrame)/skip);
            float estimate=(float)((double)count*width*(width/16*9)*3/1048576);
            startControl.SetValueWithoutNotify(startFrame-game.History.First);
            endControl.SetValueWithoutNotify(endFrame-game.History.First);
            startText.text="시작    "+Stamp(startFrame);
            endText.text="끝        "+Stamp(endFrame);
            planned.text=$"{count}장    ·    압축 전 {estimate:N0} MiB";
            formatText.text=$"{width} × {width/16*9}";
            fpsText.text=$"초당 {fps}장    ·    {skip}단계마다";
            cameraText.text=originalLens ? "기록 당시의 카메라" : "현재 위치에서 고정";
        }

        void BeginExport()
        {
            Close();
            report.gameObject.SetActive(false);
            game.Export.Begin(startFrame,endFrame,Framerates[rateIndex],Widths[sizeIndex],originalLens);
            RefreshOutput();
        }

        void RefreshOutput()
        {
            var output=game.Export;
            if (observedExport!=output.Revision)
            {
                observedExport=output.Revision;
                outputBlock.gameObject.SetActive(output.Active);
                if (output.Active) outputBlock.SetAsLastSibling();
                else if (output.Message!=null) Report(output.Message,output.Saved);
            }
            if (!output.Active) return;
            progressText.text=$"프레임 저장 중     {output.Written}  /  {output.Count}";
            progressFill.sizeDelta=new Vector2(414f*output.Written/output.Count,6);
        }

        void Report(string text,string folder=null)
        {
            savedFolder=folder;
            folderButton.gameObject.SetActive(folder!=null);
            reportText.text=folder==null ? text : text+"\n"+System.IO.Path.GetFileName(folder);
            report.gameObject.SetActive(true);
            report.SetAsLastSibling();
        }
    }
}
