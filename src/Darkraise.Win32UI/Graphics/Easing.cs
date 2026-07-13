namespace Darkraise.Win32UI.Graphics;

/// <summary>
/// design-system.md §7 cubic-bezier easing curves, evaluated as genuine CSS timing functions: solve
/// x(t) = progress via Newton-Raphson (falling back to bisection for a derivative near zero), then
/// evaluate y(t) at the resulting t. Deliberately not a closed-form approximation — that is what this
/// type replaces (<see cref="TransitionEngine"/>'s deleted <c>CubicEaseOut</c>).
/// </summary>
internal static class Easing
{
    /// <summary>Entrance / in-fade curve: cubic-bezier(0.16, 1, 0.3, 1). Drives every box-style fade.</summary>
    public static float Entrance(float progress) => Evaluate(0.16f, 1f, 0.3f, 1f, progress);

    /// <summary>
    /// Movement curve: cubic-bezier(0.45, 0, 0.55, 1) — the §7 translation easing driving ToggleSwitch's
    /// thumb slide and Carousel's slide/fade transitions.
    /// </summary>
    public static float Movement(float progress) => Evaluate(0.45f, 0f, 0.55f, 1f, progress);

    /// <summary>
    /// Exit / close curve — the time-reflection of <see cref="Entrance"/>: <c>1 - Entrance(1 - progress)</c>.
    /// Entrance front-loads its motion (fast start, long settle), so its reflection back-loads it
    /// (near-stationary start, fast finish) — provably accelerating, with no new bezier constants. Every
    /// §7 overlay exit runs a fresh 0..1 leave progress through this curve.
    /// </summary>
    public static float Exit(float progress) => 1f - Entrance(1f - progress);

    private static float Evaluate(float x1, float y1, float x2, float y2, float progress)
    {
        if (progress <= 0f)
            return 0f;
        if (progress >= 1f)
            return 1f;

        float t = SolveForT(x1, x2, progress);
        return BezierComponent(t, y1, y2);
    }

    private static float SolveForT(float x1, float x2, float x)
    {
        float t = x;
        for (int i = 0; i < 8; i++)
        {
            float error = BezierComponent(t, x1, x2) - x;
            if (MathF.Abs(error) < 0.0001f)
                return t;

            float derivative = BezierDerivative(t, x1, x2);
            if (MathF.Abs(derivative) < 1e-6f)
                break;

            t -= error / derivative;
        }

        float lo = 0f,
            hi = 1f;
        t = x;
        for (int i = 0; i < 20; i++)
        {
            float error = BezierComponent(t, x1, x2) - x;
            if (MathF.Abs(error) < 0.0001f)
                break;
            if (error > 0f)
                hi = t;
            else
                lo = t;
            t = (lo + hi) / 2f;
        }
        return t;
    }

    private static float BezierComponent(float t, float p1, float p2)
    {
        float inv = 1f - t;
        return 3f * inv * inv * t * p1 + 3f * inv * t * t * p2 + t * t * t;
    }

    private static float BezierDerivative(float t, float p1, float p2)
    {
        float inv = 1f - t;
        return 3f * inv * inv * p1 + 6f * inv * t * (p2 - p1) + 3f * t * t * (1f - p2);
    }
}
