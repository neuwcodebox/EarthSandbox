using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace EarthSandbox
{
    /// <summary>The opt-in test process queues Unity device events locally.
    /// The system pointer, keyboard and foreground window are never operated.</summary>
    internal sealed partial class PlayerCheck
    {
        Keyboard keys;
        Mouse pointer;

        IEnumerator Interact()
        {
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            keys=InputSystem.AddDevice<Keyboard>();
            pointer=InputSystem.AddDevice<Mouse>();
            InputSystem.QueueStateEvent(pointer,new MouseState { position=new Vector2(Screen.width*.5f,Screen.height*.5f) });
            yield return null;
            Note($"focused={Application.isFocused} frames={rendered} pointer={Mouse.current==pointer} keyboard={Keyboard.current==keys}");
            yield return Checked(mode switch
            {
                "disasterUI"=>DisasterUI(), "faultUI"=>FaultTrial(), "blastUI"=>BurstTrial(), "basin"=>Survey(), "works" or "away"=>Works(), "climate"=>Materials(),
                "rapid"=>Fast(), "pose"=>Placement(), "focus"=>FocusTrial(), "grip"=>GripTrial(), "slow"=>SlowTrial(),
                "cycles"=>Cycles(), "live"=>LiveTrial(), "display"=>DisplayTrial(), _=>Window()
            });
            InputSystem.RemoveDevice(pointer);
            InputSystem.RemoveDevice(keys);
        }

        // Report a failed nested check rather than stranding the player before quit.
        IEnumerator Checked(IEnumerator scenario)
        {
            var todo=new Stack<IEnumerator>();
            todo.Push(scenario);
            while (todo.Count!=0)
            {
                object wait;
                try
                {
                    var task=todo.Peek();
                    if (!task.MoveNext()) { todo.Pop(); continue; }
                    wait=task.Current;
                    if (wait is IEnumerator next) { todo.Push(next); continue; }
                }
                catch (Exception e)
                {
                    Note($"failed={e.Message} tick={game.World.Tick} step={todo.Peek().GetType().Name}");
                    Debug.LogException(e);
                    break;
                }
                yield return wait;
            }
            if (errors!=0 && rendered!=0) yield return Shot("Failure");
        }

        static void Require(bool valid,string message)
        {
            if (!valid) throw new InvalidOperationException(message);
        }

        IEnumerator Tap(Key key)
        {
            InputSystem.QueueStateEvent(keys,new KeyboardState(key));
            yield return null;
            InputSystem.QueueStateEvent(keys,default(KeyboardState));
            yield return null;
        }

        static GameObject Control(string name) => GameObject.Find("Observation/"+name)
            ?? throw new InvalidOperationException("Missing control "+name);

        IEnumerator Press(string name)
        {
            var r=(RectTransform)Control(name).transform;
            Vector2 where=RectTransformUtility.WorldToScreenPoint(null,r.TransformPoint(r.rect.center));
            yield return Click(where);
            yield return null;
        }

        IEnumerator Click(Vector2 position)
        {
            yield return Stroke(position,position);
        }

        IEnumerator Stroke(Vector2 from,Vector2 to,bool cancel=false)
        {
            InputSystem.QueueStateEvent(pointer,new MouseState { position=from });
            yield return null;
            InputSystem.QueueStateEvent(pointer,new MouseState { position=from }.WithButton(MouseButton.Left));
            yield return null;
            if (from!=to)
            {
                InputSystem.QueueStateEvent(pointer,new MouseState { position=to,delta=to-from }.WithButton(MouseButton.Left));
                yield return null;
            }
            if (mode=="disasterUI" && from!=to && game.Input.Dragging) yield return Shot("Drag"+game.Input.Current);
            if (mode=="faultUI" && from!=to) yield return Shot("Drag");
            if (cancel) yield return Tap(Key.Escape);
            InputSystem.QueueStateEvent(pointer,new MouseState { position=to });
            yield return null;
        }

        Vector2 Project(Vector3 point)
        {
            var p=game.Eye.Lens.WorldToScreenPoint(point);
            Require(p.z>0 && p.x>=0 && p.y>=0 && p.x<Screen.width && p.y<Screen.height,"Outside view "+point+" -> "+p);
            return p;
        }

        IEnumerator Point(Tool tool,Vector3 a,Vector3? end=null,bool cancel=false)
        {
            if (game.Input.Current!=tool) yield return Press("Tools/"+tool);
            Require(game.Input.Current==tool,"Could not choose "+tool);
            int before=game.World.Actions.Pending;
            yield return Stroke(Project(a),Project(end??a),cancel);
            int after=game.World.Actions.Pending;
            var p=game.Input.Proposed;
            Note($"tool={tool} at={p.Point:F2} radius={p.Radius:F2} strength={p.Strength:F2} duration={p.Duration:F2} target={p.Target} pending={before}..{after}");
            Require(after==before+(cancel || tool==Tool.Inspect ? 0 : 1),"Unexpected submissions for "+tool);
        }

        IEnumerator ExampleKey(Example example)
        {
            yield return Tap(Key.B);
            yield return Press("Examples/Example "+(int)example);
            Require(game.World.Actions.Pending>0,"Example did not submit "+example);
        }

        IEnumerator RunFor(long steps)
        {
            var target=game.Clock.Tick+steps;
            if (mode is "works" or "away")
            {
                // These paired physics runs use the ordinary single step
                // independent of presentation speed. The separate window,
                // weather and input trials use the real-time pause controls.
                Require(game.Clock.Paused,"Unexpected start of paired trial");
                var view=game.Eye.Pose;
                if (mode=="away") game.Eye.Visit(game.World,Lookout.Pines);
                while (game.Clock.Tick<target)
                {
                    game.AdvanceOne();
                    yield return null;
                }
                game.Eye.Restore(view);
                yield return null;
                Require(game.Clock.Tick==target,"Unexpected progress during paired trial");
                yield break;
            }
            if (game.Clock.Paused) yield return Tap(Key.Space);
            while (game.Clock.Tick<target)
            {
                Require(!game.Clock.Paused,"Clock stopped early");
                yield return null;
            }
            if (!game.Clock.Paused) yield return Tap(Key.Space);
        }

        IEnumerator RestartPaused()
        {
            var original=game.World;
            yield return Tap(Key.R);
            Require(game.World!=original && game.World.Actions.Pending==0 && game.World.Events.Count==0,"Restart failed");
            if (!game.Clock.Paused) yield return Tap(Key.Space);
        }

        void Fit(string first,string second)
        {
            var corners=new Vector3[4];
            Rect Bounds(string name)
            {
                ((RectTransform)Control(name).transform).GetWorldCorners(corners);
                var r=Rect.MinMaxRect(corners[0].x,corners[0].y,corners[2].x,corners[2].y);
                Require(r.xMin>=-.5f && r.xMax<=Screen.width+.5f && r.yMin>=-.5f && r.yMax<=Screen.height+.5f,
                    name+" outside screen "+r);
                return r;
            }
            var a=Bounds(first);
            var b=Bounds(second);
            Require(!a.Overlaps(b),first+" overlaps "+second);
        }

        // Frame the subject for input and layout probes without exposing
        // fixed tourist stops as player shortcuts.
        IEnumerator StageLens(Lookout site)
        {
            game.Eye.Visit(game.World,site);
            yield return null;
            yield return null;
        }

        IEnumerator DisplayTrial()
        {
            Note($"desktop={Display.main.systemWidth}x{Display.main.systemHeight} fullscreen={Screen.fullScreen} path={Application.persistentDataPath}");
            yield return Press("Preferences/Settings");
            int initial=Screen.height;
            long tick=game.World.Tick;
            yield return Shot("Before");
            yield return Press(initial>720 ? "Settings/720p" : "Settings/1080p");
            double until=Time.realtimeSinceStartupAsDouble+8;
            while (Screen.height==initial && Time.realtimeSinceStartupAsDouble<until) yield return null;
            yield return null;
            Note($"resized={Screen.width}x{Screen.height} full={Screen.fullScreen}");
            Require(initial!=Screen.height && game.Hud.Modal && game.Clock.Paused && game.World.Tick==tick,"Display change");
            yield return Shot("Changed");
            bool full=Screen.fullScreen;
            yield return Press("Settings/화면 전환");
            until=Time.realtimeSinceStartupAsDouble+8;
            while (Screen.fullScreen==full && Time.realtimeSinceStartupAsDouble<until) yield return null;
            yield return null;
            Note($"toggle={Screen.width}x{Screen.height} full={Screen.fullScreen}");
            Require(Screen.fullScreen!=full && game.World.Tick==tick,"Display mode");
            yield return Press("Settings/1080p");
            until=Time.realtimeSinceStartupAsDouble+8;
            while (Screen.height!=1080 && Time.realtimeSinceStartupAsDouble<until) yield return null;
            yield return null;
            Note($"final={Screen.width}x{Screen.height} full={Screen.fullScreen}");
            Require(Screen.height==1080 && game.World.Tick==tick,"1080p");
            yield return Shot("Mode");
            yield return Press("Settings/조작법   F1");
            yield return Shot("Help");
            yield return Tap(Key.Escape);
            Require(!game.Hud.Modal,"Help modal");
            yield return StageLens(Lookout.Below);
            Fit("Lens","Tools");
            yield return Shot("Swim");
        }

        IEnumerator Window()
        {
            yield return Shot("First");
            Fit("World","Explore");
            Fit("Explore","Time");
            yield return RunFor(60);
            yield return Shot("Start");
            long tick=game.Clock.Tick;
            yield return Press("Time/Step");
            Require(game.Clock.Tick==tick+1 && game.Clock.Paused,"Step failed");
            yield return Press("Tools/Stone");
            yield return Shot("Place");
            yield return Tap(Key.F1);
            yield return Shot("Help");
            Require(game.Hud.Modal && game.Input.Current==Tool.Stone,"Tool and help");
            yield return Tap(Key.Escape);
            yield return Tap(Key.H);
            yield return Shot("Free");
            Require(!game.Hud.Visible,"Hide");
            // A hidden HUD cannot discover the new world in Update. Opening a
            // menu on its first visible frame must leave that menu open.
            yield return RestartPaused();
            yield return Tap(Key.B);
            Require(game.Hud.Visible && Control("Examples/Example "+(int)Example.Entry).activeInHierarchy,
                "First menu after restart");
            yield return Tap(Key.Escape);
            yield return Shot("Restart");
            Require(game.Hud.Visible,"Restore HUD");
            yield return StageLens(Lookout.Below);
            Fit("Lens","Tools");
            yield return Shot("Lens");
            yield return StageLens(Lookout.Pier);
            yield return Press("Tools/Inspect");
            yield return Click(new Vector2(Screen.width*.5f,Screen.height*.5f));
            yield return Tap(Key.P);
            Require(game.World.Gauges[0]!=null,"Meter placement");
            yield return RunFor(205);
            Require(game.World.Gauges[0].End==game.World.Tick,"Gauge did not advance");
            Fit("Instruments","Tools");
            yield return Shot("Instruments");
            yield return Press("Preferences/Settings");
            yield return Shot("Preferences");
            Require(game.Hud.Modal,"No preferences");
            yield return Tap(Key.Escape);
            Note($"menu layout checked at {Screen.width}x{Screen.height}");
        }

        IEnumerator Survey()
        {
            yield return RunFor(60);
            var first=game.World;
            yield return Press("World/New world");
            const string menu="New Basin/Basin Design/";
            var seed=Control(menu+"Seed").GetComponent<TMP_InputField>();
            yield return Press(menu+"Seed");
            seed.text="2147483648";
            yield return null;
            Require(!Control(menu+"세계 생성").GetComponent<UnityEngine.UI.Button>().interactable,"Overflow seed");
            seed.text="4283";
            yield return Tap(Key.R);
            Require(game.World==first && game.Hud.Modal && game.Clock.Paused,"Preview input leaked");
            yield return Shot("Preview");
            yield return Press(menu+"세계 생성");
            yield return RunFor(40);
            var w=game.World;
            Require(w!=first && game.Options.Seed==4283 && w.Basin.Lake!=first.Basin.Lake,"Generate failed");
            var pose=game.Eye.Position;
            yield return Tap(Key.Tab);
            yield return Shot("Layers");
            yield return Press("Views/표면 온도");
            Require(game.View.Layer==1,"Temperature menu");
            InputSystem.QueueStateEvent(pointer,new MouseState { position=new Vector2(Screen.width*.51f,Screen.height*.51f) });
            yield return null;
            yield return Shot("Layer1");
            Require(game.Input.Hover.Valid,"Layer cursor over the map");
            for (int i=2;i<=7;i++)
            {
                yield return Tap((Key)((int)Key.F2+i));
                Require(game.View.Layer==i && game.Eye.Position==pose,"Layer without camera teleport");
                yield return Shot("Layer"+i);
            }
            yield return Tap(Key.Tab);
            yield return Press("Views/Boundary");
            Require(!game.View.ShowBoundary,"Boundary disabled");
            yield return Press("Views/Boundary");
            yield return Tap(Key.F2);
            Require(game.View.Layer==0 && game.View.ShowBoundary,"Return to natural view");
            yield return Tap(Key.F);
            var eye=game.Eye.Position;
            yield return Tap(Key.W);
            Require(game.Eye.Position==eye,"Camera unlocked");
            yield return Tap(Key.F);
            yield return Tap(Key.W);
            Require(game.Eye.Position!=eye,"Free flight failed");
            long rev=w.Terrain.Revision;
            yield return Press("Explore/날씨");
            yield return Press("Weather/폭우");
            Require(w==game.World && w.Terrain.Revision==rev && w.Weather.State.TargetRain>.9f,"Weather reset");
            yield return Shot("Change");
            yield return Tap(Key.Escape);
            yield return RunFor(390);
            yield return Shot("Rain");
            Require(w.Weather.RainVolume>0 && w.Weather.State.Background.x<0,"Weather did not arrive");
            Note($"survey={game.Options.Seed} lake={w.Basin.Lake} mouth={w.Basin.Mouth} wind={w.Weather.State.Background} rain={w.Weather.RainVolume:F2}");
            yield return RestartPaused();
            Require(game.Options.Seed==4283,"Lost chosen seed");
        }

        int Count(Occurrence kind,int id=-1)
        {
            var events=game.World.Events;
            int n=0;
            for (int i=events.First;i<events.Count;i++)
                if (events[i].Kind==kind && (id<0 || events[i].Source==id)) n++;
            return n;
        }

        IEnumerator Works()
        {
            // The reference placement in the initial Windows trial was
            // confirmed after tick 103. Keep its phase of the moving water.
            Require(game.Clock.Tick==0,"Initial physics step leaked into paired trial");
            yield return RunFor(103);
            var w=game.World;
            var b=w.Basin;
            var lake=b.Lake;
            game.Eye.SetView(lake+new Vector3(-3,4,-12),lake+Vector3.up*2);
            yield return Point(Tool.Stone,lake,null,true);
            yield return Point(Tool.Stone,lake-Vector3.right*2);
            yield return Tap(Key.Period);
            var stone=w.Actions.LastPlacement;
            yield return Point(Tool.Log,lake+Vector3.right*2);
            yield return Press("Time/Step");
            var logBody=w.Actions.LastPlacement;
            Require(stone!=null && logBody!=null && stone!=logBody,"Placements");
            yield return Press("Tools/Inspect");
            yield return Shot("Drop");
            yield return RunFor(67);
            yield return Shot("Entry");
            game.Eye.SetView(lake+new Vector3(-3,-3,-6),lake+Vector3.down*2,64);
            yield return RunFor(33);
            yield return Shot("Under");
            yield return RunFor(151);
            yield return Shot("After");
            Note($"stone={stone.Position:F3} timber={logBody.Position:F3} entries={Count(Occurrence.Entry)} bed={Count(Occurrence.BedHit)}");
            Require(Count(Occurrence.Entry)>=2 && stone.Position.y+3<logBody.Position.y && Count(Occurrence.BedHit)>0,"Immersion");
            yield return StageLens(Lookout.Outlet);
            var c=b.Outlet;
            float level=b.Height(c.x,c.z);
            var across=new Vector3(1,0,-(b.Shape.Channel(c.z+2)-b.Shape.Channel(c.z-2))*.25f).normalized;
            game.Eye.SetView(c+new Vector3(0,34,7),c,63);
            yield return Point(Tool.Raise,c-across*13,c+across*13);
            yield return RunFor(125);
            float crest=b.Height(c.x,c.z);
            yield return Shot("Dam");
            yield return Point(Tool.Dig,c);
            yield return RunFor(126);
            float cut=b.Height(c.x,c.z);
            Note($"dam={level:F3}..{crest:F3}..{cut:F3} current={b.Sample(c).Current:F3}");
            Require(crest>level+1 && cut<crest-1,"Sweep did not change the outlet");
            yield return Shot("Gate");
            yield return StageLens(Lookout.Cliff);
            var rock=w.Pieces.Headstone;
            var a=rock.Position-Vector3.up*(rock.Size.y*.5f)+Vector3.right*1.38f;
            yield return Point(Tool.Dig,a);
            yield return Press("Tools/Inspect");
            yield return RunFor(51);
            Note($"cliff={rock.Support} motion={rock.Position-rock.Origin:F2} angle={Quaternion.Angle(rock.Rotation,rock.Basis):F1}");
            yield return Shot("Turn");
            yield return RunFor(156);
            yield return Shot("Fall");
            Require((rock.Position-rock.Origin).magnitude>1,"No separation from cliff");
            yield return ExampleKey(Example.Pier);
            var before=Count(Occurrence.Release)+Count(Occurrence.Break);
            yield return RunFor(72);
            yield return Shot("Pier");
            yield return StageLens(Lookout.Below);
            yield return RunFor(84);
            yield return Shot("Piles");
            Note($"supports={before}..{Count(Occurrence.Release)+Count(Occurrence.Break)} pier={w.Pieces.PierEnd.Position:F3}");
            Require(game.View.Submerged && Count(Occurrence.Release)+Count(Occurrence.Break)>before,"No pier response");
            var trace=new System.Text.StringBuilder();
            for (int i=w.Events.First;i<w.Events.Count;i++)
            {
                var e=w.Events[i];
                trace.AppendLine(FormattableString.Invariant($"{e.Kind} {e.Tick} {e.Source} {e.Target} {e.At.x:F4} {e.At.y:F4} {e.At.z:F4}"));
            }
            for (int i=0;i<w.Pieces.Count;i++)
            {
                var p=w.Pieces[i];
                if (p.Removed) continue;
                trace.AppendLine(FormattableString.Invariant($"{i} {p.Kind} {p.Support} {p.SupportedFraction:F4}"));
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(path,"outcome.txt"),trace.ToString());
        }

        void SetControl(int index,float value)
        {
            var slider=Control("Tool options").GetComponentsInChildren<UnityEngine.UI.Slider>()[index];
            slider.value=Parameter.Position(slider,value);
        }

        int CheckEdge(Piece rock,float back)
        {
            // During free fall this rock has no spin. Compare rays through
            // its translated silhouette against the unmodified shape.
            var offset=rock.DrawPosition(back)-rock.Position;
            int hits=0;
            for (int k=-40;k<=40;k++)
            {
                var source=new Ray(rock.Position+Vector3.up*(k*.025f)-Vector3.forward*4,Vector3.forward);
                var seen=new Ray(source.origin+offset,source.direction);
                bool current=rock.Collider.Raycast(seen,out _,8);
                bool visible=rock.Collider.Raycast(source,out var contact,8);
                if (current==visible) continue;
                var aim=game.Input.Trace(seen,true);
                Require((aim.Part==rock)==visible,"Hit test missed visible silhouette");
                if (visible) Require(Vector3.Distance(aim.Point,contact.point)<.001f,"Wrong material point");
                hits++;
            }
            return hits;
        }

        IEnumerator SlowTrial()
        {
            var w=game.World;
            int id=w.Pieces.Count;
            yield return ExampleKey(Example.Immersion);
            while (w.Tick<54) game.AdvanceOne();
            var lake=w.Basin.Lake;
            game.Eye.SetView(lake+new Vector3(-2,1.63f,-5),lake+new Vector3(-2,.88f,0),38);
            const string name="Live";
            var rock=w.Pieces[id];
            Require(rock.Kind==PieceKind.Rock,"Missing test body");
            var text=new System.Text.StringBuilder("step,screenTime,back,bodyY,drawY,eyeY,contactCount,quads\n");
            game.Clock.Speed=1f/32;
            game.Clock.Pause(false);
            float y=rock.Position.y,exactY=y;
            long tick=w.Tick;
            int edge=0;
            float prior=w.Seconds;
            int frames=0,mid=0,events=w.Events.Count;
            int placedAt=-1,continuous=0;
            float worst=0;
            int shot=0;
            while (w.Tick<68)
            {
                yield return null;
                float now=w.ScreenTime;
                float back=w.Motion.Back;
                float shown=rock.DrawPosition(back).y;
                if (w.Tick>=58 && placedAt<0)
                {
                    // Exercise an unrelated birth between two poses without
                    // disturbing the observed water entry or its contact timing.
                    placedAt=(int)w.Tick+1;
                    Require(w.Actions.Submit(new Intervention(Tool.Stone,lake+new Vector3(23,17,0),.91f,5)),
                        "Could not place the second stone");
                }
                if (w.Tick==placedAt && back>0 && w.Actions.LastPlacement!=rock && rock.Shifted) continuous++;
                if (w.Tick==tick && now>prior && back>0) mid++;
                if (w.Tick!=tick)
                {
                    y=w.Tick==tick+1 ? exactY : rock.Position.y+rock.BackShift.y;
                    exactY=rock.Position.y;
                    tick=w.Tick;
                }
                Require(game.Clock.Paused==false && now>=prior-.000001f && now<=w.Seconds+.000001f,
                    "Unordered slow motion");
                if (tick==56 && back>.5f) edge+=CheckEdge(rock,back);
                worst=Mathf.Max(worst,Mathf.Abs(shown-Mathf.Lerp(rock.Position.y,y,back)));
                prior=now;
                frames++;
                text.AppendLine(FormattableString.Invariant($"{tick},{now:F7},{back:F6},{rock.Position.y:F6},{shown:F6},{game.Eye.Position.y:F6},{w.Events.Count},{game.View.Quads}"));
                if ((tick==57 || tick==64) && shot<8)
                    yield return Shot(name+tick+"-"+shot++);
            }
            game.Clock.Pause(true);
            yield return null;
            Require(w.Motion.Back==0 && w.ScreenTime==w.Seconds && rock.DrawPosition(0)==rock.Position,
                "Pause did not return the completed state");
            Require(worst<.00001f && w.Events.Count>events,"Bad sample or no water contact");
            Require(continuous>0,"Unrelated placement interrupted the falling stone");
            Note($"placement tick={placedAt} interpolated={continuous}");
            Note($"{name} tick={tick} frames={frames} intermediate={mid} edges={edge} positionError={worst:F7} events={w.Events.Count-events} y={rock.Position.y:F5} volume={w.Basin.Water.Volume():F4}");
            System.IO.File.WriteAllText(System.IO.Path.Combine(path,name+".csv"),text.ToString());
            yield return Shot(name+"Exact");
            // Start the entry at tick zero even if a frame takes more
            // than one step between pressing R and the next space bar.
            game.Restart();
            game.Clock.Pause(true);
            w=game.World;
            yield return ExampleKey(Example.Entry);
            game.Eye.ToggleEntry();
            while (w.Tick<181) game.AdvanceOne();
            game.Clock.Speed=1f/32;
            game.Clock.Pause(false);
            var view=new System.Text.StringBuilder("step,back,headY,displayY,cameraY\n");
            while (w.Tick<186)
            {
                yield return null;
                Require(w.Entry.Lead(out var flight),"Lost entry");
                float drawn=w.Motion.Head(flight).y;
                view.AppendLine(FormattableString.Invariant($"{w.Tick},{w.Motion.Back:F6},{flight.Position.y:F4},{drawn:F4},{game.Eye.Position.y:F4}"));
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(path,"Flight.csv"),view.ToString());
            game.Clock.Pause(true);
            yield return Shot("SkyExact");
        }

        IEnumerator GripTrial()
        {
            var w=game.World;
            var m=game.Input;
            var rock=w.Pieces.Headstone;
            game.Eye.SetView(rock.Position+new Vector3(6,6,-4),rock.Position,48);
            yield return Press("Tools/Hand");
            yield return Click(Project(rock.Position));
            Require(m.Hover.Part==rock && !rock.Mobile && w.Actions.Pending==0,"Tap loosened a support");

            yield return ExampleKey(Example.Immersion);
            yield return Tap(Key.Period);
            var log=w.Actions.LastPlacement;
            var lake=w.Basin.Lake;
            game.Eye.SetView(lake+new Vector3(3,4,-10),lake+new Vector3(2,2.6f,0),53);
            yield return Press("Tools/Hand");
            var a=Project(log.Position+log.Node.up*.86f);
            var b=a+new Vector2(.09f*Screen.height,-.08f*Screen.height);
            InputSystem.QueueStateEvent(pointer,new MouseState { position=a }.WithButton(MouseButton.Left));
            yield return null;
            Require(m.Dragging && m.Hover.Part==log,"Log not held");
            var start=m.Proposed.Point;
            var local=log.Node.InverseTransformPoint(start);
            var eye=game.Eye.Position;
            float depth=Vector3.Distance(eye,m.Proposed.Direction);
            yield return Shot("Touch");
            InputSystem.QueueStateEvent(pointer,new MouseState {
                position=b,delta=b-a,scroll=new Vector2(0,120)
            }.WithButton(MouseButton.Left));
            yield return null;
            var goal=m.Proposed.Direction;
            float nextDepth=Vector3.Distance(eye,goal);
            Require(nextDepth>depth*1.1f,"Hand depth wheel");
            float error=0;
            for (int i=1;i<=69;i++)
            {
                yield return Tap(Key.Period);
                Require(m.Dragging && m.Proposed.Target==log.Id && w.Actions.Pending==0,"Unexpected force");
                error=Mathf.Max(error,Vector3.Distance(log.Node.TransformPoint(local),m.Proposed.Point));
                if (i==40 || i==69) yield return Shot("Held"+i);
            }
            var expected=log.Node.TransformPoint(local);
            InputSystem.QueueStateEvent(pointer,new MouseState { position=b });
            yield return null;
            Require(!m.Dragging && w.Actions.Pending==1,"Release did not submit once");
            Intervention hand=default;
            foreach (var action in w.Actions.Queued) hand=action;
            yield return Tap(Key.Period);
            Require(w.Actions.Active>0 && log.Mobile,"Release did not start pulling");
            error=Mathf.Max(error,Vector3.Distance(expected,hand.Point));
            Note($"grip tick={w.Tick} log={log.Id} travel={Vector3.Distance(start,expected):F5} m maxError={error:F6} m depth={depth:F3}..{nextDepth:F3} m");
            Require(hand.Tool==Tool.Hand && hand.Target==log.Id && hand.Direction==goal && error<.001f,
                "Hand input and preview differ");
            for (int i=0;i<16;i++) yield return Tap(Key.Period);
            Require(w.Actions.Pending==0 && w.Actions.Active==0,"Pull never finished");
            yield return Shot("Release");
        }

        IEnumerator FocusTrial()
        {
            var w=game.World;
            int count=w.Pieces.Count;
            var eye=game.Eye;
            var lake=w.Basin.Lake;
            var field=game.Sounds.Field;
            yield return StageLens(Lookout.Pier);
            yield return Tap(Key.G);
            Require(eye.Mode==CameraMode.Walk,"Ground camera");
            yield return Shot("Walk");
            yield return Tap(Key.F);
            var hold=eye.Pose;
            yield return Tap(Key.W);
            Require(eye.Mode==CameraMode.Fixed && eye.Position==hold.Eye,"Fixed eye moved");
            yield return Tap(Key.F);
            yield return Tap(Key.W);
            Require(eye.Mode==CameraMode.Free && eye.Position!=hold.Eye && game.Clock.Paused,"Fly while paused");

            // Point through the uneditable distant landscape. Keep the pointer
            // in the viewport, then bring it back over the same lake in pause.
            var beyond=Vector3.right*(Basin.Radius+71);
            eye.SetView(beyond+Vector3.up*156,beyond);
            yield return Press("Tools/Log");
            yield return Click(new Vector2(Screen.width*.5f,Screen.height*.5f));
            Require(w.Actions.Pending==0 && !game.Input.Hover.Valid,"Out of bounds");
            eye.SetView(lake+new Vector3(0,8,-12),lake+Vector3.up*3.8f,47);
            yield return Point(Tool.Log,lake);
            Require(w.Pieces.Count==count,"Premature spawn");
            yield return Tap(Key.Period);
            var part=w.Actions.LastPlacement;
            yield return Point(Tool.Inspect,part.Position);
            Require(game.Input.Selection.Part==part,"Pick log");
            yield return Tap(Key.T);
            Require(eye.Following==part && eye.Mode==CameraMode.Follow,"Begin tracking");
            var relative=eye.Position-part.Position;
            var p=part.Position;
            long tick=w.Tick;
            double water=w.Basin.Water.Volume();
            yield return Shot("Lock");
            for (int i=0;i<6;i++) yield return Tap(Key.LeftBracket);
            Require(game.Clock.Speed==1f/32,"Slow speed");
            for (int i=0;i<8;i++) yield return Tap(Key.RightBracket);
            Require(game.Clock.Speed==4 && w.Tick==tick && p==part.Position && w.Basin.Water.Volume()==water,
                "Speed change advanced paused world");
            yield return Tap(Key.Backslash);
            Require(game.Clock.Speed==1,"Normal speed");
            for (int i=0;i<21;i++) yield return Tap(Key.Period);
            float delta=Vector3.Distance(relative,eye.Position-part.Position);
            Require(w.Tick==tick+21 && part.Position.y<p.y-.4f && delta<.001f,"Lost tracking");
            yield return Shot("Track");
            yield return Point(Tool.Cut,part.Position);
            yield return Press("Tools/Inspect");
            var last=eye.Pose;
            tick=w.Tick;
            yield return Tap(Key.Period);
            float jump=Vector3.Distance(last.Eye,eye.Position);
            int pending=field.Pending;
            Note($"follow error={delta:F6} m jump={jump:F6} m break={Count(Occurrence.Break)} pending audio={pending} eye={last.Eye:F3}..{eye.Position:F3}");
            Require(w.Tick==tick+1 && part.Removed && eye.Following==null && eye.Mode==CameraMode.Free &&
                jump<.001f && Vector3.Distance(last.Forward,eye.Pose.Forward)<.001f,"Detached from broken log");
            Require(pending>0 && w.Pieces.Count>count+1,"Split or delayed sound");
            yield return Shot("Split");

            // The lake below a tracked airborne body may be behind the toolbar.
            // Return the line of sight to the water before placing the instrument.
            var target=lake+Vector3.right*3.7f;
            eye.SetView(eye.Position,target,52);
            yield return Point(Tool.Inspect,target);
            Require(game.Input.Selection.Water,"Water selection");
            yield return Tap(Key.P);
            var gauge=w.Gauges[0];
            Require(gauge!=null,"Gauge placement");
            yield return Tap(Key.Period);
            var sample=new Reading(w,gauge.Anchor);
            Require(gauge.End==w.Tick && gauge.Latest.Equals(sample),"Step and gauge sample differ");
            float surface=w.Thermal.At(game.Input.Selection.Point).Temperature-273.15f;
            Require(Mathf.Abs(surface-sample.Celsius)<.001f,"Selected surface and fixed gauge differ");
            Note($"gauge={gauge.End} surface={surface:F4} C, gauge={sample.Celsius:F4} C");
            yield return Shot("Reading");
            yield return Tap(Key.R);
            Note($"restart={game.World.Generation} pending audio={field.Pending} pieces={game.World.Pieces.Count} gauge={game.World.Gauges[0]!=null} event={game.World.Events.Count}");
            Require(game.World!=w && field.Pending==0 && game.World.Pieces.Count==count &&
                game.World.Gauges[0]==null && game.World.Events.Count==0 && eye.Following==null &&
                !game.Input.Selection.Valid && game.World.Actions.Pending==0,"Restart carried state");
            yield return Shot("Reset");
        }

        IEnumerator Placement()
        {
            var w=game.World;
            var centre=w.Basin.Lake;
            game.Eye.SetView(centre+new Vector3(0,12,-19),centre+Vector3.up*1.7f,50);
            yield return Press("Tools/Stone");
            yield return Press("Tool options/모양 고정");
            Fit("Tool options","Explore");
            Fit("Tool options","Tools");
            var m=game.Input;
            int variant=m.PlacementVariant;
            Require(variant>=0 && m.Settings.FixedVariant==variant,"Shape lock");
            var rocks=new Piece[2];
            for (int j=0;j<2;j++)
            {
                SetControl(2,34+j*107);
                SetControl(3,21+j*83);
                var at=centre+Vector3.right*(8*j-4);
                yield return Point(Tool.Stone,at);
                var expected=m.Proposed;
                yield return Tap(Key.Period);
                var p=rocks[j]=w.Actions.LastPlacement;
                float angle=Quaternion.Angle(expected.Rotation,p.Rotation);
                float change=Vector3.Distance(expected.Point,p.Position);
                Note($"shape={p.Variant} pose={expected.Rotation.eulerAngles:F1} preview={expected.Point:F4} step={p.Position:F4} angleChange={angle:F3} error={change:F4} m");
                Require(p.Variant==variant && angle<.1f && change<.004f,"Shape or pose diverged");
            }
            Require(Quaternion.Angle(rocks[0].Rotation,rocks[1].Rotation)>35 &&
                Mathf.Abs(rocks[1].Mass-rocks[0].Mass)<.001f,"Different shape or same angle");
            InputSystem.QueueStateEvent(pointer,new MouseState { position=new Vector2(24,24) });
            yield return null;
            yield return Shot("Poses");
            yield return Press("Tool options/모양 고정");
            Require(m.Settings.FixedVariant<0 && m.PlacementVariant!=variant,"Shape cycle");
            SetControl(0,.36f);
            SetControl(4,6.3f);
            var start=centre+new Vector3(-2,0,-3);
            var end=centre+new Vector3(2,0,3);
            var direction=(end-start).normalized;
            yield return Point(Tool.Stone,start,end,true);
            Require(w.Actions.Pending==0,"Cancelled placement leaked");
            InputSystem.QueueStateEvent(pointer,new MouseState { position=Project(start) }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(pointer,new MouseState { position=Project(end) }.WithButton(MouseButton.Left));
            yield return null;
            var draft=m.Proposed;
            Require(Vector3.Distance(draft.Direction,direction*6.3f)<.05f,"Heading");
            yield return Shot("Path");
            InputSystem.QueueStateEvent(pointer,new MouseState { position=Project(end) });
            yield return null;
            Require(w.Actions.Pending==1,"Motion command");
            yield return Tap(Key.Period);
            var body=w.Actions.LastPlacement;
            yield return Press("Tools/Inspect");
            for (int i=1;i<30;i++) game.AdvanceOne();
            yield return null;
            var travel=body.Position-draft.Point;
            Note($"moving={body.Variant} start={draft.Point:F3} velocity={draft.Direction:F3} travel={travel:F3}");
            Require(Vector3.Distance(travel,direction*3.15f+Vector3.down*1.264f)<.04f,"Motion");
            yield return Shot("Arc");
            yield return RunFor(68);
            yield return Shot("Wakes");
            Require(Count(Occurrence.Entry)>=3,"Missing water entries");
        }

        IEnumerator Materials()
        {
            yield return RunFor(48);
            yield return StageLens(Lookout.Pier);
            var w=game.World;
            var p=w.Pieces.PierEnd.Position;
            yield return Point(Tool.Wind,p,p+Vector3.forward*3);
            yield return Point(Tool.Rain,p);
            yield return Press("Tools/Inspect");
            yield return Shot("Calm");
            yield return RunFor(65);
            yield return Shot("Gust");
            yield return RunFor(153);
            yield return Shot("Storm");
            Note($"rain={w.Weather.RainVolume:F2} gust={w.Weather.State.Gust:F2} air={w.Weather.At(p)}");
            Require(w.Weather.RainVolume>0 && Count(Occurrence.Gust)>0,"Local weather");
            yield return Tap(Key.X);
            foreach (bool wet in new[]{false,true})
            {
                yield return RestartPaused();
                w=game.World;
                var board=w.Pieces.PierEnd;
                p=board.Position+Vector3.up*(board.Size.y*.5f);
                game.Eye.SetView(p+new Vector3(2.4f,1.41f,1.49f),p+Vector3.up*.4f,46);
                if (wet) yield return Point(Tool.Rain,p);
                yield return RunFor(240);
                yield return Tap(Key.X);
                float initial=board.Moisture;
                yield return Press("Tools/Heat");
                SetControl(0,.44f);
                SetControl(2,3.5f);
                yield return Point(Tool.Heat,p);
                yield return Press("Tools/Inspect");
                yield return RunFor(209);
                Note($"wet={wet} initial={initial:F3} board={board.Id} moisture={board.Moisture:F3} burning={board.Heat.Burning} char={board.Char:F3} K={board.Temperature:F1}");
                yield return Shot(wet?"Damp":"Kindled");
                Require(board.Heat.Burning!=wet,"Wet/dry ignition");
                yield return Point(Tool.Rain,p);
                yield return RunFor(156);
                yield return Shot(wet?"Wet":"Smoke");
                Note($"wet={wet} cooled={board.Temperature:F1} burning={board.Heat.Burning} char={board.Char:F3}");
                Require(!board.Heat.Burning && (wet || board.Char>0 && board.Temperature>295),"Extinguish");
            }
        }

        (long air,long ground,long surface) Peaks(Station s)
        {
            long a=0,g=0,h=0;
            float pressure=0,speed=0,wave=0;
            for (long t=s.Start;t<=s.End;t++)
            {
                if (!s.Read(t,out var r)) continue;
                if (Math.Abs(r.Air)>pressure) { a=t-s.Start;pressure=Math.Abs(r.Air); }
                if (Math.Abs(r.Ground)>speed) { g=t-s.Start;speed=Math.Abs(r.Ground); }
                float level=Mathf.Abs(Station.WaterChange(r,s.Initial));
                if (level>wave) { h=t-s.Start;wave=level; }
            }
            Note($"station={s.Anchor:F2} pressure={pressure:F3}@{a} speed={speed:F5}@{g} wave={wave:F4}@{h}");
            return (a,g,h);
        }

        IEnumerator Fast()
        {
            yield return RunFor(38);
            yield return ExampleKey(Example.Quake);
            yield return Tap(Key.I);
            yield return RunFor(31);
            yield return Shot("Fronts");
            var near=Peaks(game.World.Gauges[0]);
            var far=Peaks(game.World.Gauges[1]);
            Require(near.air>0 && near.air<far.air && near.ground<far.ground,"Propagation");
            yield return RunFor(191);
            yield return Shot("Waves");
            near=Peaks(game.World.Gauges[0]);
            Require(near.surface>near.air && near.air>near.ground,"Water did not trail");
            yield return Tap(Key.I);
            yield return RestartPaused();
            yield return ExampleKey(Example.Entry);
            yield return Tap(Key.F11);
            var e=game.World.Entry;
            yield return RunFor(120);
            Require(game.Eye.Position.y>40000 && game.Eye.Mode==CameraMode.Entry,"No upper approach");
            yield return Shot("High");
            yield return RunFor(288);
            yield return Shot("Approach");
            yield return RunFor(169);
            yield return Shot("Fragments");
            yield return Tap(Key.LeftBracket);
            yield return RunFor(49);
            yield return Shot("Crater");
            yield return Tap(Key.F11);
            yield return RunFor(55);
            yield return Shot("Shore");
            Note($"split={e.Split} water={e.Crossed} time={e.Wet.Time:F6} solid={e.Struck} time={e.Solid.Time:F6} moved={e.Excavated:F2}");
            Require(e.Split>0 && e.Crossed>0 && e.Struck>0 && e.Solid.Time>e.Wet.Time && game.Eye.Mode==CameraMode.Free,"Entry sequence");
        }

        IEnumerator LiveTrial()
        {
            yield return RunFor(65);
            yield return ExampleKey(Example.Immersion);
            long start=game.Clock.Tick;
            yield return Press("Time/Step");
            yield return Press("Time/Prev");
            Require(game.Clock.Speed==.5f && game.Clock.Tick==start+1,"Time controls");
            yield return RunFor(64);
            yield return Shot("Above");
            yield return Press("Time/Normal speed");
            yield return RunFor(171);
            var original=game.World;
            long end=original.Tick;
            var lake=original.Basin.Lake;
            game.Eye.SetView(lake+new Vector3(0,8,-12),lake);
            yield return Point(Tool.Inspect,lake);
            Require(game.Input.Selection.Water,"Surface observation");
            yield return Tap(Key.C);
            Require(game.View.Submerged && original.Tick==end,"Select and dive while paused");
            yield return Shot("Below");
            yield return Tap(Key.C);
            Require(!game.View.Submerged && original.Tick==end,"Back above the selection");
            yield return RunFor(54);
            Require(original.Tick>end && game.World==original && game.Clock.Speed==1,"Resume in place");
            yield return StageLens(Lookout.Outlet);
            yield return Point(Tool.Dig,game.World.Basin.Outlet);
            yield return Tap(Key.Period);
            Require(Count(Occurrence.Excavate)>0,"Cannot edit at current time");
            yield return Press("Time/Reset");
            Require(game.World!=original && game.World.Actions.Pending==0 && game.World.Events.Count==0,"Reset");
            Note($"first={start} dive={end} end={original.Tick} now={game.World.Tick}");
            yield return Shot("Reset");
        }
    }
}
