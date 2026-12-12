using System;
using UnityEngine;
using EarthSandbox;
using System.Threading.Tasks;

// Run from the project root via unity command script run in Play Mode.
public static class VerifyClock
{
    public static async Task<string> Run()
    {
        var game = UnityEngine.Object.FindAnyObjectByType<SandboxGame>();
        if (!Application.isPlaying || !game) throw new InvalidOperationException("Start EarthSandbox first");
        var time = game.Clock;
        time.Pause(true);
        var old = game.World;
        var start = time.Tick;
        var position = game.Eye.Position;
        var frame = Time.frameCount;
        var ball = new GameObject("Clock probe");
        ball.transform.SetParent(old.Root.transform, false);
        ball.transform.position = new Vector3(0, 1005.405f, 0);
        ball.AddComponent<BoxCollider>();
        var body = ball.AddComponent<Rigidbody>();
        var floor = new GameObject("Probe base");
        floor.transform.SetParent(old.Root.transform, false);
        floor.transform.position = new Vector3(0, 999.5f, 0);
        floor.AddComponent<BoxCollider>().size = new Vector3(100, 1, 100);
        Physics.SyncTransforms();
        game.Eye.Fly(Vector3.right, Vector2.zero, 6, 0.1f);
        while (Time.frameCount - frame < 3) await Task.Yield();
        if (time.Tick != start || position == game.Eye.Position || body.linearVelocity.sqrMagnitude > 0)
            throw new Exception("Paused world advanced or camera blocked");
        time.SingleStep(old.Step);
        await Task.Yield();
        if (time.Tick != start + 1 || old.Tick != time.Tick || Math.Abs(body.linearVelocity.y + 9.81f / 60f) > .002)
            throw new Exception("Single step or time ownership failed");
        int steps = 1;
        float v = 0;
        while (steps < 70 && body.linearVelocity.y < -0.05f)
        {
            v = -body.linearVelocity.y;
            time.SingleStep(old.Step);
            steps++;
        }
        if (Math.Abs(steps - 60) > 2 || Math.Abs(v - 9.81f) > 0.34f) throw new Exception($"Fall: {steps} {v}");
        game.Restart();
        var next = game.World;
        while (next.Tick < 2) await Task.Yield();
        if (time.Tick != next.Tick || next.Generation == old.Generation || (old.Root && old.Root.activeInHierarchy))
            throw new Exception("Generation isolation failed");
        return $"old={old.Generation}; paused={start}; fall={steps}/60; speed={v:F4}; now={next.Generation}:{next.Tick}";
    }
}
