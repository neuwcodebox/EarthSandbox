using TMPro;
using UnityEngine;
using static EarthSandbox.Skin;
using Button=UnityEngine.UI.Button;

namespace EarthSandbox
{
    public sealed partial class Hud
    {
        RectTransform scope,scopeData,graphs,cutaway;
        readonly RectTransform[] marks=new RectTransform[Instruments.Slots];
        readonly Button[] stations=new Button[Instruments.Slots];
        readonly MeterPlot[] curves=new MeterPlot[3];
        readonly TextMeshProUGUI[] latest=new TextMeshProUGUI[3],peaks=new TextMeshProUGUI[3];
        readonly TextMeshProUGUI[] stationLabels=new TextMeshProUGUI[Instruments.Slots];
        Button sectionKey,waveKey;
        TextMeshProUGUI measureHint,measureLocation,measureCaption,measureWindow,measureTitle;
        TextMeshProUGUI sectionLabel,sectionHigh,sectionLow,summary,addCaption;
        MeterPlot section;
        bool showingMeters,showSection,shortWindow;
        long lastChart=-1;
        int scopeRevision=-1;
        const int PaneWidth=398;

        void BuildMeters()
        {
            for (int i=0;i<marks.Length;i++)
            {
                var tint=MeterPlot.Traces[i];
                var m=marks[i]=Box(ui.Root,"Marker "+i,0,0,42,45);
                ui.Fill(Box(m,"Patch",6,0,30,29),Ink,10);
                ui.Label(m,((char)('A'+i)).ToString(),0,0,42,29,17,tint,true,TextAlignmentOptions.Midline);
                ui.Fill(Box(m,"Stem",20,29,2,13),tint,0);
                ui.Fill(Box(m,"Position",18,40,6,6),tint,3);
                m.gameObject.SetActive(false);
            }
            scope=ui.Panel(ui.Root,"Instruments",-20,86,PaneWidth,523,TR);
            ui.Icon(scope,Mark.Wave,19,18,23,Sea);
            ui.Label(scope,"현장 계측",51,10,156,38,19,Paper,true);
            ui.Symbol(scope,Mark.Close,350,10,36,()=>ShowMeters(false),out _);
            clearGauges=ui.Button(scope,"모두 지우기",224,14,114,30,()=>game.World.Gauges.Clear(),false,14);
            measureHint=ui.Label(scope,"관찰 도구로 지점을 선택한 뒤 P 키로 추가하세요.\n고정한 지점은 화면 밖에서도 계속 기록합니다.",
                21,54,364,62,15,Subtle);
            scopeData=Box(scope,"Measurements",0,0,PaneWidth,523);
            for (int i=0;i<stations.Length;i++)
            {
                int j=i;
                var b=ui.Press(scopeData,"Station "+i,19+i*121,60,113,36,()=>game.World.Gauges.Select(j),Card);
                stations[i]=b;
                stationLabels[i]=ui.Label(b.transform,"",0,0,113,36,14,Paper,true,TextAlignmentOptions.Midline);
            }
            measureLocation=ui.Label(scopeData,"",20,103,360,23,14,Subtle);
            measureTitle=ui.Label(scopeData,"",20,130,360,24,15,Paper,true);
            waveKey=ui.Button(scopeData,"파동",19,165,76,33,()=>ChartMode(false),false,15);
            sectionKey=ui.Button(scopeData,"지층 단면",101,165,102,33,()=>ChartMode(true),false,15);
            var span=ui.Press(scopeData,"Range",213,165,164,33,()=>{
                shortWindow=!shortWindow;
                lastChart=-1;
            },Card);
            measureWindow=ui.Label(span.transform,"",0,0,164,33,14,Paper,true,TextAlignmentOptions.Midline);
            graphs=Box(scopeData,"Waves",0,207,PaneWidth,307);
            string[] titles={"공기 압력","지반 속도","수면 변화"};
            for (int i=0;i<3;i++)
            {
                int y=i*93;
                ui.Label(graphs,titles[i],20,y,87,25,14,Subtle,true);
                latest[i]=ui.Label(graphs,"",106,y,131,25,14,Paper,true);
                peaks[i]=ui.Label(graphs,"",220,y,155,25,13,Subtle,false,TextAlignmentOptions.MidlineRight);
                ui.Fill(Box(graphs,"Grid",19,y+27,358,57),new Color32(7,17,24,239),6);
                curves[i]=MeterPlot.Add(graphs,24,y+27,348,57);
            }
            measureCaption=ui.Label(graphs,"",20,280,362,24,13,Subtle);
            cutaway=Box(scopeData,"Section",0,210,PaneWidth,303);
            sectionLabel=ui.Label(cutaway,"",20,0,358,26,14,Paper);
            ui.Fill(Box(cutaway,"Cross section",19,35,358,163),new Color32(7,17,24,239),6);
            section=MeterPlot.Add(cutaway,68,36,308,161);
            sectionHigh=ui.Label(cutaway,"",23,34,46,22,12,Subtle);
            sectionLow=ui.Label(cutaway,"",23,176,46,22,12,Subtle);
            ui.Label(cutaway,"수면",20,205,45,23,13,Sea,true);
            ui.Label(cutaway,"표토 · 퇴적",75,205,92,23,13,Sun,true);
            ui.Label(cutaway,"풍화암",180,205,73,23,13,new Color32(187,174,164,255),true);
            ui.Label(cutaway,"기반암",260,205,81,23,13,Subtle,true);
            summary=ui.Label(cutaway,"",20,233,361,61,15,Paper);
            ChartMode(false);
            ShowMeters(false);
        }

        void ChartMode(bool cross)
        {
            showSection=cross;
            graphs.gameObject.SetActive(!cross);
            cutaway.gameObject.SetActive(cross);
            Tint(sectionKey,cross ? Hover : Card);
            Tint(waveKey,cross ? Card : Hover);
            lastChart=-1;
        }

        public void ShowMeters(bool show)
        {
            showingMeters=show;
            scope.gameObject.SetActive(show);
            if (!show)
                foreach (var m in marks) m.gameObject.SetActive(false);
            lastChart=-1;
        }

        void AddGauge()
        {
            if (game.Reviewing) return;
            var m=game.Input;
            if (!m.Selection.Valid) { ShowMeters(true); return; }
            var w=game.World;
            w.Gauges.Place(w,m.Focus,game.Eye.Lens.transform.right);
            ShowMeters(true);
        }

        void RefreshMeters()
        {
            var w=game.World;
            var gauges=w.Gauges;
            if (addCaption!=null && readout.gameObject.activeSelf)
                addCaption.text=((char)('A'+gauges.Next))+(gauges[gauges.Next]==null ? "에 고정   P" : " 교체   P");
            if (!showingMeters) return;
            var s=gauges[gauges.Selected];
            bool empty=s==null;
            scope.sizeDelta=new Vector2(PaneWidth,empty ? 135 : 523);
            scopeData.gameObject.SetActive(!empty);
            measureHint.gameObject.SetActive(empty);
            var lens=game.Eye.Lens;
            float factor=ui.Canvas.scaleFactor;
            for (int i=0;i<marks.Length;i++)
            {
                var t=gauges[i];
                Vector3 point=default;
                if (t!=null)
                {
                    point=t.Anchor;
                    point.y=t.Latest.Level+.1f;
                    point=lens.WorldToScreenPoint(point);
                }
                bool visible=point.z>0 && point.x>0 && point.x<Screen.width && point.y>=0 && point.y<Screen.height;
                marks[i].gameObject.SetActive(visible);
                if (visible) marks[i].anchoredPosition=new Vector2(point.x/factor-21,(point.y-Screen.height)/factor+43);
            }
            if (empty || lastChart==w.Tick && scopeRevision==gauges.Revision) return;
            lastChart=w.Tick;
            scopeRevision=gauges.Revision;
            for (int i=0;i<stations.Length;i++)
            {
                var station=gauges[i];
                string name=((char)('A'+i)).ToString();
                bool selected=i==gauges.Selected;
                bool valid=station!=null;
                var tint=MeterPlot.Traces[i];
                stations[i].interactable=valid;
                Tint(stations[i],selected ? tint : Card);
                stationLabels[i].color=selected ? Ink : valid ? tint : Subtle;
                stationLabels[i].text=!valid ? name+"   ·   비어 있음" : name+"    "+station.Latest.Depth.ToString("0.00")+" m";
            }

            var p=s.Anchor;
            var r=s.Latest;
            var c=MeterPlot.Traces[gauges.Selected];
            measureLocation.text=$"X  {p.x:0.0}      Z  {p.z:0.0} m      ·      수심 {r.Depth:0.00} m";
            measureTitle.text=$"유속 {r.Current:0.00} m/s      표면 {r.Celsius:0.0} °C      지표 {r.Bed:0.00} m";
            if (showSection)
            {
                int span=shortWindow ? 16 : 64;
                section.Section(w,s,span);
                measureWindow.text="가로 "+span+" m   ↔";
                string material=strata[(int)w.Terrain.Stratum(p.x,p.z,r.Bed)];
                sectionLabel.text=$"중심    {material}      ·      바닥 변화  {r.Bed-s.Initial.Bed:+0.00;-0.00;0.00} m";
                sectionHigh.text=$"{section.Ceiling:0} m";
                sectionLow.text=$"{section.Floor:0} m";
                summary.text=$"수면 변화  {Station.WaterChange(r,s.Initial):+0.000;-0.000;0.000} m      기압차  {r.Air:0.0} Pa\n지반 속도  {r.Ground:0.000} m/s      ·      중앙 점선은 관측점";
            }
            else
            {
                int seconds=shortWindow ? 2 : 12;
                measureWindow.text=shortWindow ? "최근 2초   ↔" : "최근 12초   ↔";
                measureCaption.text=$"{(char)('A'+gauges.Selected)}의 최대 절댓값 시각   ·   오른쪽 끝이 현재   ·   자동 눈금";
                for (int j=0;j<3;j++)
                {
                    curves[j].Graph(w,j,seconds*SimulationClock.Frequency,out float value,out float peak,out long at);
                    latest[j].color=c;
                    latest[j].text=j==0 ? $"{value:0.0} Pa" : j==1 ? $"{value:0.000} m/s" : $"{value:0.000} m";
                    peaks[j].text=at<0 ? "—" : $"{peak:0.###}  /  {at/60.0:0.000}초";
                }
            }
        }
    }
}
