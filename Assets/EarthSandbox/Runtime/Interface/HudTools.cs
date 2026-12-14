using TMPro;
using UnityEngine;
using static EarthSandbox.Skin;

namespace EarthSandbox
{
    public sealed partial class Hud
    {
        RectTransform controls,readout,station;
        TextMeshProUGUI headingText,advice,pointName,pointLocation,details,stationText;
        Glyph toolIcon;
        RectTransform flight;
        TextMeshProUGUI telemetry,followText,flightName;
        long flightTick=-1;
        int measuredFlight;
        UnityEngine.UI.Button follow,shapeLock;
        TextMeshProUGUI shapeText;
        int shownVariant=-1;
        bool heldShape,hasVelocity;
        readonly Parameter[] parameters=new Parameter[5];
        long measuredAt=-1;
        AimPoint observed;

        static readonly string[] help=
        {
            "지면이나 물체를 선택하세요",
            "물체를 잡고 당겼다 놓습니다. 휠로 거리 조절",
            "바위를 놓을 위치와 높이를 정하세요",
            "놓을 지점 위에서 기울기를 정하세요",
            "바닥을 따라 선을 그으세요. 물속도 가능",
            "지형 위에 드래그해 흙을 쌓습니다",
            "자를 부재를 가로질러 드래그하세요",
            "드래그로 유입 방향 설정   ·   X 중지",
            "드래그로 풍향 설정   ·   X 중지",
            "구름을 놓을 지점을 고르세요   ·   X 중지",
            "가열할 재료를 고르세요   ·   X 중지",
            "냉각할 재료를 고르세요   ·   X 중지",
            "드래그한 쪽이 솟고 반대쪽이 내려갑니다",
            "드래그로 진입 방향 설정",
            "클릭으로 한 지점에, 드래그로 여러 지점에",
            "클릭 자동 조준 · 드래그로 진행 방향 지정",
            "비탈의 지반 약화 · 평지는 유지",
            "이동 경로를 드래그 · 클릭하면 제자리",
            "분화구를 놓으세요 · X 분출 중지"
        };
        static readonly string[] partNames={"암괴","자갈","토사","통나무","기둥","보","판재","소나무","밑동","콘크리트","금속","유리","얼음"};
        static readonly string[] fixNames={"분리","접지","뿌리 고정","기초 고정","연결"};
        static readonly string[] strata={"모래","표토","자갈층","풍화암","기반암","퇴적층"};

        void BuildTools()
        {
            controls=ui.Panel(ui.Root,"Tool options",20,-117,316,300,BL);
            toolIcon=ui.Icon(controls,Mark.Inspect,20,14,24,Sun);
            headingText=ui.Label(controls,"",54,10,205,32,18,Paper,true);
            shapeLock=ui.Button(controls,"모양 고정",154,10,108,32,()=>game.Input.ToggleShape(),false,14);
            shapeText=shapeLock.GetComponentInChildren<TextMeshProUGUI>();
            ui.Symbol(controls,Mark.Close,266,8,38,()=>Choose(Tool.Inspect),out _);
            advice=ui.Label(controls,"",20,45,281,23,13,Subtle);
            for (int j=0;j<parameters.Length;j++) parameters[j]=new Parameter(ui,controls,20,79+54*j,276);

            readout=ui.Panel(ui.Root,"Observations",20,-117,322,300,BL);
            ui.Icon(readout,Mark.Pin,19,15,23,Sea);
            pointName=ui.Label(readout,"",51,10,222,34,18,Paper,true);
            ui.Symbol(readout,Mark.Close,274,9,37,game.Input.Deselect,out _);
            pointLocation=ui.Label(readout,"",21,45,274,22,13,Subtle);
            ui.Separator(readout,20,77,282,1);
            details=ui.Label(readout,"",21,89,280,158,15,Paper,false,TextAlignmentOptions.TopLeft);
            details.lineSpacing=8;
            var pin=ui.Button(readout,"고정   P",19,244,139,39,AddGauge,true);
            addCaption=pin.GetComponentInChildren<TextMeshProUGUI>();
            follow=ui.Button(readout,"물체 추적   T",165,244,138,39,Track);
            station=ui.Panel(ui.Root,"Lens",20,-23,228,46,BL);
            ui.Icon(station,Mark.Camera,13,12,22,Subtle);
            stationText=ui.Label(station,"",44,0,178,46,14);

            flight=ui.Panel(ui.Root,"Entry track",-20,87,327,99,TR);
            ui.Icon(flight,Mark.Entry,17,15,23,Sun);
            flightName=ui.Label(flight,"",48,10,142,34,16,Paper,true);
            var chase=ui.Button(flight,"천체 추적  F11",190,9,126,34,game.Eye.ToggleEntry);
            followText=chase.GetComponentInChildren<TextMeshProUGUI>();
            telemetry=ui.Label(flight,"",18,44,299,48,14,Subtle);
            telemetry.lineSpacing=4;
        }

        // Presentation only. The sandbox still consumes its original
        // unitless art slider and never reads a physical yield.
        internal static string BurstLabel(float value)
        {
            float scale=8*Mathf.InverseLerp(1,Bursts.MaxSize,value);
            int unit=Mathf.FloorToInt(scale/3);
            float number=Mathf.Pow(10,scale-3*unit);
            string suffix=unit==0 ? "kg" : unit==1 ? "t" : "kt";
            return number>=10 ? $"{number:0} {suffix}" : $"{number:0.0} {suffix}";
        }

        void Configure()
        {
            var m=game.Input;
            var s=m.Settings;
            bool inspect=m.Current==Tool.Inspect;
            controls.gameObject.SetActive(!inspect);
            if (inspect) return;
            headingText.text=s.Name;
            advice.text=help[(int)m.Current];
            shapeLock.gameObject.SetActive(m.Current==Tool.Stone);
            shownVariant=-1;
            hasVelocity=false;
            toolIcon.Mark=(Mark)m.Current;
            int n=0;
            var kind=m.Current;
            bool placement=kind==Tool.Log || kind==Tool.Stone;
            if (kind==Tool.Tsunami)
            {
                parameters[n++].Bind("파면 폭","m",s.Min,s.Max,s.Radius,v=>s.Radius=v,false,v=>$"{2*v:0} m");
                parameters[n++].Bind("최대 파고","m",s.PowerMin,s.PowerMax,s.Power,v=>s.Power=v);
                parameters[n++].Bind("파도 간격","초",7,30,s.Seconds,v=>s.Seconds=v);
                parameters[n++].Bind("파도 수","회",1,5,s.Count,v=>s.Count=(int)v,true);
                parameters[n++].Bind("방향 · 동쪽 0°","°",-1,360,s.Yaw,v=>s.Yaw=v,true,
                    v=>v<0 ? "자동" : $"{v:0}°");
            }
            else if (kind==Tool.Blast)
            {
                parameters[n++].Bind("규모 · TNT","",s.Min,s.Max,s.Radius,v=>s.Radius=v,true,BurstLabel);
                parameters[n++].Bind("폭발 위치","m",s.PowerMin,s.PowerMax,s.Power,v=>s.Power=v,true,
                    v=>v<0 ? $"수중 {-v:0} m" : v==0 ? "지면 · 수면" : $"상공 {v:0} m");
                parameters[n++].Bind("개수","개",1,Bursts.MaxCount,s.Count,v=>s.Count=(int)v,true);
            }
            else if (kind==Tool.Quake)
            {
                parameters[n++].Bind("단층 길이","m",s.Min,s.Max,s.Radius,v=>s.Radius=v,false,v=>$"{2*v:0.#} m");
            }
            else if (kind!=Tool.Hand)
            {
                string name=kind==Tool.Log ? "반길이" : "반경";
                parameters[n++].Bind(name,"m",s.Min,s.Max,s.Radius,v=>s.Radius=v);
            }
            if (kind!=Tool.Cut && kind!=Tool.Blast && kind!=Tool.Tsunami)
            {
                string name=placement ? "낙하 높이" : kind switch
                {
                    Tool.Raise=>"높이",Tool.Dig=>"깊이",Tool.Wind=>"풍속",Tool.Pour=>"유량",
                    Tool.Eruption=>"용암 유량",Tool.Slide=>"약화 깊이",Tool.Tornado=>"회전 풍속",
                    Tool.Hand=>"당기는 힘",Tool.Quake=>"상하 변위",Tool.Entry=>"초기 속력",_=>"세기"
                };
                parameters[n++].Bind(name,s.Unit,s.PowerMin,s.PowerMax,s.Power,v=>s.Power=v);
            }
            if (placement || kind==Tool.Entry)
            {
                parameters[n++].Bind("회전","°",0,360,s.Yaw,v=>s.Yaw=v);
                parameters[n++].Bind("기울기","°",kind==Tool.Entry?16:0,kind==Tool.Entry?90:180,s.Tilt,v=>s.Tilt=v);
            }
            if (placement)
                parameters[n++].Bind("수평 속도","m/s",0,55,s.Speed,v=>s.Speed=v);
            if (kind>=Tool.Pour && kind<=Tool.Quake)
                parameters[n++].Bind(kind==Tool.Quake ? "미끄럼 시간" : "지속 시간","초",.25f,kind==Tool.Quake ? 12 : 120,s.Seconds,v=>s.Seconds=v);
            if (kind==Tool.Eruption)
            {
                parameters[n++].Bind("분출 높이","m",6,300,s.Tilt,v=>s.Tilt=v);
                parameters[n++].Bind("지속 시간","초",3,120,s.Seconds,v=>s.Seconds=v);
            }
            if (kind==Tool.Slide) parameters[n++].Bind("약화 시간","초",1,16,s.Seconds,v=>s.Seconds=v);
            if (kind==Tool.Tornado) parameters[n++].Bind("지속 시간","초",3,90,s.Seconds,v=>s.Seconds=v);
            if (kind==Tool.Quake)
            {
                parameters[n++].Bind("매몰 깊이","m",0,160,s.Burial,v=>s.Burial=v);
                parameters[n++].Bind("단층 유형","",0,1,s.NormalFault ? 1 : 0,v=>s.NormalFault=v>.5f,true,
                    v=>v>.5f ? "정단층 ↓" : "역단층 ↑");
            }
            controls.sizeDelta=new Vector2(316,88+n*54);
            for (int i=n;i<parameters.Length;i++) parameters[i].Hide();
        }

        void Track()
        {
            var p=game.Input.Selection.Part;
            if (game.Eye.Mode==CameraMode.Follow || p==null || p.Removed) game.Eye.SetMode(CameraMode.Free);
            else game.Eye.SetMode(CameraMode.Follow,p);
        }

        void FlightPanel()
        {
            var w=game.World;
            var entry=w.Entry;
            bool follow=game.Eye.Mode==CameraMode.Entry;
            bool active=entry.Lead(out var f);
            bool show=!showingMeters && (follow || active ||
                entry.Path.Launched>0 && w.Seconds-entry.Last.Time<5);
            if (flight.gameObject.activeSelf!=show) flight.gameObject.SetActive(show);
            if (!show) return;
            followText.text=follow ? "복귀  F11" : "천체 추적  F11";
            if (flightTick==w.Tick && measuredFlight==w.Generation) return;
            measuredFlight=w.Generation;
            flightTick=w.Tick;
            if (active)
            {
                flightName.text=f.Submerged ? "수중 이동" : f.Speed>1200 ? "대기 진입" : "잔여물 낙하";
                telemetry.text=$"고도 {f.Height/1000:0.00} km     속력 {f.Speed/1000:0.00} km/s\n주 파편 {f.Mass:N1} kg     비행 중 {entry.Path.Active.Count}개";
                return;
            }
            var last=entry.Last;
            flightName.text=entry.Path.Launched==0 ? "천체 대기 중" : last.Kind switch
            {
                Arrival.Dispersed=>"공중 소실", Arrival.Outside=>"유역 밖으로",
                Arrival.Ground=>last.Body.Submerged ? "바닥 접촉" : "지면 접촉",
                _=>"진입 종료"
            };
            telemetry.text=entry.Path.Launched==0 ? "천체 도구 또는 실험 메뉴에서 진입을 시작하세요." :
                $"시각 {last.Time:0.000} s     고도 {last.Body.Height/1000:0.00} km\n마지막 질량 {last.Body.Mass:N2} kg     비행 중 {entry.Path.Active.Count}개";
        }

        void RefreshTools()
        {
            var m=game.Input;
            var s=m.Settings;
            if (m.Current!=Tool.Inspect)
            {
                if (m.Current==Tool.Stone && (shownVariant!=m.PlacementVariant || heldShape!=(s.FixedVariant>=0)))
                {
                    shownVariant=m.PlacementVariant;
                    heldShape=s.FixedVariant>=0;
                    headingText.text=$"바위   {shownVariant-3:00}";
                    shapeText.text=heldShape ? "고정 해제" : "모양 고정";
                    shapeText.color=heldShape ? Ink : Paper;
                    Tint(shapeLock,heldShape ? Sea : Card);
                }
                if ((m.Current==Tool.Stone || m.Current==Tool.Log) && hasVelocity!=(s.Speed>0))
                {
                    hasVelocity=s.Speed>0;
                    advice.text=hasVelocity ? "드래그로 이동 방향 지정   ·   점선은 예상 경로" : help[(int)m.Current];
                }
                if (m.Current==Tool.Tsunami)
                {
                    var train=game.World.Incoming;
                    var front=train.B.Active ? train.B : train.A;
                    if (game.World.Actions.SeaFull) advice.text="해일 두 개 진행 중 · X 유입 중지";
                    else if (m.Hover.Valid && !m.Route.Active)
                        advice.text=s.Yaw<0 && !m.Dragging ? "외해와 연결된 해안이 없습니다" : "이 방향에는 열린 바다가 없습니다";
                    else if (m.Dragging && m.Route.Active)
                        advice.SetText("진행 {0:0}°   ·   첫 마루 약 {1:0.0}초 후",Mathf.Repeat(
                            Mathf.Atan2(m.Route.Direction.y,m.Route.Direction.x)*Mathf.Rad2Deg,360),m.Route.First);
                    else if (front.Active && front.First>0)
                        advice.SetText("경계까지 약 {0:0.0}초   ·   X 중지",front.First);
                    else advice.text=front.Active ? "해일 진행 중 · X 유입 중지" : help[(int)Tool.Tsunami];
                }
                if (m.Current==Tool.Eruption)
            {
                float span=Thermal.VentWidth(m.Proposed);
                advice.text=span>s.Radius+.01f ? $"분산 반경 {span:0.0} m · X 분출 중지" : help[(int)Tool.Eruption];
            }
            if (m.Current==Tool.Slide)
                    advice.text=game.World.Actions.SlideFull ? "토사 이동 중 · X 추가 붕괴 중지" : help[(int)Tool.Slide];
                if (m.Current==Tool.Quake)
                    advice.text=s.NormalFault ? "드래그한 쪽이 내려가고 반대쪽이 솟습니다" : help[(int)Tool.Quake];
                if (m.Current==Tool.Pour)
                {
                    float effective=m.Proposed.PourRadius;
                    advice.text=effective>s.Radius+.01f ?
                        $"대유량 분산 반경 {effective:0.0} m   ·   총 {s.Seconds*s.Power:N0} m³" : help[(int)Tool.Pour];
                }
                if (m.Current==Tool.Blast)
                {
                    if (s.Power>=0 || !m.Hover.Valid) advice.text=help[(int)Tool.Blast];
                    else
                    {
                        var b=game.World.Basin;
                        float surfaceY=b.Sample(m.Hover.Point).Level;
                        float below=surfaceY-Bursts.Position(b,m.Hover.Point,s.Power).y;
                        advice.text=below<.04f ? "물이 없어 지면에서 발생합니다" :
                            $"이 지점에서 수중 {below:0.#} m   ·   바닥까지 제한";
                    }
                }
                bool hand=m.Current==Tool.Hand;
                if (!hand) parameters[0].Set(s.Radius);
                if (m.Current!=Tool.Cut) parameters[hand?0:1].Set(s.Power);
            }
            FlightPanel();
            var eye=game.Eye;
            bool special=eye.Mode!=CameraMode.Free || game.View.Submerged;
            station.gameObject.SetActive(special);
            if (special)
            {
                stationText.text=eye.Mode switch
                {
                    CameraMode.Fixed=>"고정 시점   ·   F 해제",
                    CameraMode.Walk=>"지상 시점   ·   G 해제",
                    CameraMode.Follow=>"추적 중   ·   T 해제",
                    CameraMode.Entry=>"천체 시점   ·   F11 복귀",
                    _=>"수중   ·   E 상승"
                };
            }
            var selection=m.Selection;
            bool inspect=m.Current==Tool.Inspect && selection.Valid;
            readout.gameObject.SetActive(inspect);
            if (!inspect) return;
            var w=game.World;
            var item=selection.Part;
            follow.gameObject.SetActive(item!=null && !item.Removed);
            if (measuredAt==w.Tick && selection.Point==observed.Point && item==observed.Part) return;
            measuredAt=w.Tick;
            observed=selection;
            var p=m.Focus;
            var water=w.Basin.Sample(p);
            float bed=w.Basin.Height(p.x,p.z);
            var wind=w.Weather.WindAt(p);
            if (item==null) p.y=selection.Water ? water.Level : bed;
            pointLocation.text=$"X  {p.x:0.0}      Y  {p.y:0.0}      Z  {p.z:0.0} m";
            if (item!=null)
            {
                pointName.text=partNames[(int)item.Kind]+(item.Removed ? "  ·  소실" : item.Heat.Burning ? "  ·  연소 중" :
                    item.Char>.025f ? $"  ·  탄화 {item.Char*100:0}%" : "   #"+item.Id);
                float speed=item.Mobile ? item.Body.linearVelocity.magnitude : 0;
                details.text=$"지지    {fixNames[(int)item.Support]}    {item.SupportedFraction*100:0} %\n질량    {item.Mass:0.#} kg\n속력    {speed:0.00} m/s\n잠김    {item.Submerged/item.Volume*100:0.#} %\n온도    {item.Temperature-273.15f:0.#} °C\n수분    {item.Moisture*100:0}%      손상    {Mathf.Min(1,item.Damage)*100:0}%";
            }
            else
            {
                pointName.text=selection.Water ? "수면 관측점" : "지표 관측점";
                string layer=strata[(int)w.Terrain.Stratum(p.x,p.z,bed)];
                details.text=$"지층    {layer}\n바닥 높이    {bed:0.00} m\n수심    {water.Depth:0.00} m\n유속    {water.Current.magnitude:0.00} m/s\n부유 토사    {water.Silt*100:0.00} %\n풍속    {wind.magnitude:0.0} m/s\n표면    {w.Thermal.At(p).Temperature-273.15f:0.0} °C     대기    {w.Weather.Ambient(p)-273.15f:0.0} °C";
            }
        }
    }
}
