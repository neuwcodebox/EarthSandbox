using System;

namespace EarthSandbox
{
    /// <summary>One authoritative clock. Slow frames stretch wall time without skipping contacts.</summary>
    public sealed class SimulationClock
    {
        public const int Frequency = 60;
        public const float StepSeconds = 1f / Frequency;
        const int Budget = 6;
        double debt;
        public long Tick { get; private set; }
        public double Seconds => (double)Tick / Frequency;
        public bool Paused { get; private set; }
        public bool Limited { get; private set; }
        public float DisplayBack => Paused || Speed>=1 || Limited ? 0 : (float)Math.Clamp(1-debt,0,1);
        public float Speed { get; set; } = 1;

        public void Reset(long tick = 0, bool paused = false)
        {
            Tick = tick;
            Speed = 1;
            Paused = paused;
            Limited = false;
            debt = 0;
        }

        public void Pause(bool pause)
        {
            Paused = pause;
            if (pause)
            {
                Limited = false;
                debt = 0;
            }
        }

        public void SingleStep(Action<long> simulate)
        {
            Pause(true);
            simulate(Tick + 1);
            ++Tick;
        }

        public int Advance(double wallSeconds, Action<long> simulate)
        {
            if (Paused || wallSeconds <= 0) return 0;
            debt += wallSeconds * Speed * Frequency;
            Limited = debt >= Budget + 1;
            // Do not build up a fast-forward backlog during a stall.
            if (Limited) debt = Budget;
            int completed = 0;
            while (!Paused && debt + 1e-9 >= 1 && completed < Budget)
            {
                debt -= 1;
                simulate(Tick + 1);
                ++Tick;
                ++completed;
            }
            return completed;
        }
    }
}
