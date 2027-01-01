namespace Darkraise.Css.Motion;

internal enum MotionPhase : byte
{
    // Not told to the page yet.
    New,
    Before,
    Active,
    After,
}

/// <summary>The timing of an animation or a transition in milliseconds (Web Animations §4.5 to §4.10).</summary>
internal readonly record struct MotionTiming(
    double Duration,
    double Delay,
    double Iterations = 1,
    bool Reversed = false,
    bool Alternates = false,
    bool FillsBackwards = false,
    bool FillsForwards = false,
    double FirstIteration = 0
)
{
    internal double ActiveDuration => Duration == 0 || Iterations == 0 ? 0 : Duration * Iterations;

    internal double End => Math.Max(0, Delay + ActiveDuration);

    internal MotionPhase PhaseAt(double time) =>
        time < Math.Max(0, Math.Min(Delay, End)) ? MotionPhase.Before
        : time >= Math.Max(0, Math.Min(Delay + ActiveDuration, End)) ? MotionPhase.After
        : MotionPhase.Active;

    // How far through its iteration it is, before any easing; null where it has no effect.
    internal double? ProgressAt(double time) => At(time)?.Progress;

    // The same, and how many iterations came before it.
    internal (double Progress, double Iteration)? At(double time)
    {
        MotionPhase phase = PhaseAt(time);
        if (phase == MotionPhase.Before && !FillsBackwards || phase == MotionPhase.After && !FillsForwards)
            return null;
        double active = phase switch
        {
            MotionPhase.Before => 0,
            MotionPhase.After => Math.Clamp(time - Delay, 0, ActiveDuration),
            _ => time - Delay,
        };
        double overall = Duration == 0 ? (phase == MotionPhase.Before ? 0 : Iterations) : active / Duration;
        overall += FirstIteration;
        double progress = double.IsInfinity(overall) ? 0 : overall % 1;
        bool ends = phase == MotionPhase.After && Iterations != 0 && progress == 0 && active == ActiveDuration;
        if (ends)
            progress = 1;
        double iteration = Math.Floor(overall) - (ends ? 1 : 0);
        bool backwards = Alternates && (iteration % 2 == 1) != Reversed || !Alternates && Reversed;
        return (backwards ? 1 - progress : progress, iteration);
    }

    // Whether the time is at a start that has not come yet, seen the way the values go.
    internal bool IsBeforeStart(double time) =>
        PhaseAt(time) switch
        {
            MotionPhase.Before => !Reversed,
            MotionPhase.After => IsBackwardsAtEnd,
            _ => false,
        };

    private bool IsBackwardsAtEnd => Alternates ? (Math.Ceiling(Iterations) % 2 == 0) != Reversed : Reversed;

    // The whole iterations gone by.
    internal double IterationAt(double time) =>
        Duration == 0 ? 0 : Math.Floor(Math.Max(0, time - Delay) / Duration + FirstIteration);
}
