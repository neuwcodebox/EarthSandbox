using System;
using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    public sealed partial class SandboxGame
    {
        // An original and one optional playable child. While browsing either,
        // just hide its renderers. Taking its bodies out of PhysX would lose
        // sleeping state and persistent contacts even if the pose were restored.
        sealed class Suspended
        {
            public readonly Experiment World;
            public readonly Chronicle History;
            readonly WorldOptions options;
            readonly Action restoreEye;
            readonly SimulationClock clock;
            readonly Renderer[] geometry;
            readonly Tool tool;
            readonly AimPoint selection;

            public Suspended(SandboxGame g)
            {
                World=g.World;
                History=g.History;
                options=g.Options;
                restoreEye=g.Eye.Bookmark();
                clock=g.Clock;
                tool=g.Input.Current;
                selection=g.Input.Selection;
                geometry=World.Root.GetComponentsInChildren<Renderer>(true);
                foreach (var renderer in geometry) renderer.forceRenderingOff=true;
            }

            public void Restore(SandboxGame g)
            {
                foreach (var renderer in geometry) if (renderer) renderer.forceRenderingOff=false;
                g.History=History;
                History.Detach();
                g.World=World;
                g.Clock=clock;
                g.Options=options;
                g.Input.Restore(tool,selection);
                restoreEye();
                g.ChangedView();
            }

            public void Close(bool quitting)
            {
                History.Dispose();
                World.Close(quitting);
            }
        }

        readonly RecordPages pages=new RecordPages();
        Suspended present,original;
        public Chronicle History { get; private set; }
        public bool Reviewing => present!=null;
        public bool InBranch => original!=null;
        public long BranchPoint { get; private set; }
        public string PlaybackError { get; private set; }
        public long RestoreTick => Reviewing ? History.Anchor(World.Tick) : World.Tick;
        public bool CanBranch => Reviewing && !InBranch;
        public bool Recording { get; private set; }=true;

        void StartHistory(WorldOptions initial)
        {
            PlaybackError=null;
            History=new Chronicle(World,initial,pages,InBranch ? 384 : 640);
            if (Recording) History.Capture(Eye.Pose);
            else
            {
                World.Terrain.ChangedVertices=null;
                World.Actions.Applied=null;
            }
        }

        public void SetRecording(bool enabled)
        {
            if (Reviewing || Recording==enabled) return;
            var initial=History.Seed;
            History.Dispose();
            Recording=enabled;
            if (!enabled) pages.Clear();
            StartHistory(initial);
        }

        void Progress(long tick)
        {
            if (!Clock.Paused && Clock.Speed<1)
                World.Motion.Capture(World,Reviewing ? History.RecordedEye : Eye.Pose);
            else World.Motion.Reset();
            if (Reviewing)
            {
                try
                {
                    History.Display(World,tick);
                    World.Costs?.Mark(Stage.Record);
                    if (tick>=History.Last) Clock.Pause(true);
                }
                catch (Exception e)
                {
                    Clock.Pause(true);
                    PlaybackError="기록을 읽지 못해 현재 실험으로 돌아왔습니다.";
                    Debug.LogException(e);
                }
                return;
            }
            World.Step(tick);
            // Several ticks can run before the next Update. Store the view
            // of this contact, including the last instant of a tracked flight.
            Eye.Constrain(World);
            if (Recording) History.Capture(Eye.Pose);
            World.Costs?.Mark(Stage.Record);
        }

        public void TogglePause()
        {
            if (Reviewing && Clock.Paused && World.Tick>=History.Last) Seek(History.First);
            Clock.Pause(!Clock.Paused);
        }

        void ChangedView()
        {
            World.Motion.Reset();
            Sounds.Field.Reset();
            Eye.Constrain(World);
            World.Surface.Upload(World.Tick);
            View.Present(World,Eye.Position);
            previousFrame=Time.realtimeSinceStartupAsDouble;
        }

        public bool Review()
        {
            if (Reviewing || !History.Available) return false;
            Hud.Close();
            Input.Cancel();
            PlaybackError=null;
            Experiment copy=null;
            try
            {
                copy=new Experiment(++generation,History.Seed,View) { ReadOnly=true };
                History.Display(copy,History.Last);
            }
            catch (Exception e)
            {
                History.Detach();
                copy?.Dispose();
                PlaybackError="기록을 열지 못했습니다. 현재 실험은 유지됩니다.";
                Debug.LogException(e);
                ChangedView();
                return false;
            }
            present=new Suspended(this);
            Input.Reset();
            Input.Select(Tool.Inspect);
            Eye.SetMode(CameraMode.Free);
            World=copy;
            Clock=new SimulationClock();
            Clock.Reset(World.Tick,true);
            Clock.Speed=.5f;
            ChangedView();
            return true;
        }

        public bool Seek(long tick)
        {
            if (!Reviewing || Export.Active || tick<History.First || tick>History.Last) return false;
            try
            {
                History.Display(World,tick);
                float rate=Clock.Speed;
                Clock.Reset(tick,true);
                Clock.Speed=rate;
                ChangedView();
                return true;
            }
            catch (Exception e)
            {
                PlaybackError="이 구간을 읽지 못해 현재 실험으로 돌아왔습니다.";
                Debug.LogException(e);
                ReturnToLive();
                return false;
            }
        }

        public void ReturnToLive()
        {
            if (!Reviewing) return;
            Export.Cancel();
            Hud.Close();
            var saved=present;
            present=null;
            World.Dispose();
            saved.Restore(this);
        }

        public bool Branch()
        {
            if (!CanBranch || Export.Active) return false;
            if (World.Tick!=RestoreTick && !Seek(RestoreTick)) return false;
            try
            {
                var occupied=World.Dynamics.Water.Displacement;
                var amount=World.Basin.Water.Volume();
                if (!double.IsFinite(amount+occupied) || amount<0 || occupied<0)
                    throw new InvalidOperationException("Invalid water balance");
                World.Pieces.ForgetFuture();
                World.Dynamics.Resume();
            }
            catch (Exception e)
            {
                PlaybackError="물리 상태를 복원하지 못해 현재 실험으로 돌아왔습니다.";
                Debug.LogException(e);
                ReturnToLive();
                return false;
            }
            var initial=History.Seed;
            History.Detach();
            original=present;
            present=null;
            BranchPoint=World.Tick;
            World.ReadOnly=false;
            Clock.Reset(BranchPoint,true);
            var options=Options;
            options.TreeCover=World.Forest.Cover;
            Options=options;
            StartHistory(initial);
            ChangedView();
            return true;
        }

        public void ReturnToOriginal()
        {
            if (!InBranch) return;
            if (Reviewing) ReturnToLive();
            Hud.Close();
            History.Dispose();
            World.Dispose();
            var saved=original;
            original=null;
            saved.Restore(this);
        }

        void EndHistory()
        {
            if (Reviewing) present.Close(quitting);
            else History?.Dispose();
            original?.Close(quitting);
            pages.Clear();
        }
    }
}
