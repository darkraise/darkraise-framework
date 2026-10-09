namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// design-system.md §7's two named cubic-bezier curves, evaluated by <see cref="Easing"/> as genuine
/// CSS timing functions (Newton-Raphson root solve on x(t), then y(t)) rather than a closed-form
/// approximation — the thing this replaces (<c>TransitionEngine.CubicEaseOut</c>, now deleted).
/// </summary>
public class EasingTests
{
    [Fact]
    public void Entrance_AtZero_IsZero() => Assert.Equal(0f, Easing.Entrance(0f));

    [Fact]
    public void Entrance_AtOne_IsOne() => Assert.Equal(1f, Easing.Entrance(1f));

    [Fact]
    public void Movement_AtZero_IsZero() => Assert.Equal(0f, Easing.Movement(0f));

    [Fact]
    public void Movement_AtOne_IsOne() => Assert.Equal(1f, Easing.Movement(1f));

    [Fact]
    public void Entrance_IsMonotonicallyNonDecreasing()
    {
        float previous = Easing.Entrance(0f);
        for (int i = 1; i <= 20; i++)
        {
            float current = Easing.Entrance(i / 20f);
            Assert.True(current >= previous, $"Entrance({i / 20f}) = {current} should be >= previous {previous}");
            previous = current;
        }
    }

    [Fact]
    public void Movement_IsMonotonicallyNonDecreasing()
    {
        float previous = Easing.Movement(0f);
        for (int i = 1; i <= 20; i++)
        {
            float current = Easing.Movement(i / 20f);
            Assert.True(current >= previous, $"Movement({i / 20f}) = {current} should be >= previous {previous}");
            previous = current;
        }
    }

    [Fact]
    public void Entrance_MidpointSample_MatchesBezierDefinition()
    {
        // cubic-bezier(0.16, 1, 0.3, 1): at the curve's own parameter t=0.5 (NOT progress=0.5), the
        // standard cubic-bezier formula B(t) = 3(1-t)^2 t P1 + 3(1-t) t^2 P2 + t^3 P3 (P0=0, P3=1)
        // gives x(0.5) = 3*0.25*0.5*0.16 + 3*0.5*0.25*0.3 + 0.125 = 0.06 + 0.1125 + 0.125 = 0.2975
        // and, since y1 = y2 = 1, y(0.5) = 3*0.25*0.5 + 3*0.5*0.25 + 0.125 = 0.875.
        // So progress=0.2975 must evaluate to ~0.875.
        Assert.Equal(0.875f, Easing.Entrance(0.2975f), 3);
    }

    [Fact]
    public void Movement_MidpointSample_MatchesBezierDefinition()
    {
        // cubic-bezier(0.45, 0, 0.55, 1) is point-symmetric about (0.5, 0.5) (x1+x2=1, y1+y2=1). At the
        // curve's own parameter t=0.5: x(0.5) = 3*0.25*0.5*0.45 + 3*0.5*0.25*0.55 + 0.125
        //   = 0.16875 + 0.20625 + 0.125 = 0.5, and y(0.5) = 3*0.25*0.5*0 + 3*0.5*0.25*1 + 0.125
        //   = 0 + 0.375 + 0.125 = 0.5. So progress=0.5 must evaluate to 0.5 exactly.
        Assert.Equal(0.5f, Easing.Movement(0.5f), 3);
    }

    [Fact]
    public void Entrance_FrontLoadsProgress_ExceedsLinearMidpoint()
    {
        Assert.True(Easing.Entrance(0.5f) > 0.5f, "The entrance curve front-loads progress at its steep opening.");
    }

    [Fact]
    public void Exit_AtZero_IsZero() => Assert.Equal(0f, Easing.Exit(0f));

    [Fact]
    public void Exit_AtOne_IsOne() => Assert.Equal(1f, Easing.Exit(1f));

    [Fact]
    public void Exit_IsTheTimeReflectionOfEntrance()
    {
        for (int i = 0; i <= 20; i++)
        {
            float p = i / 20f;
            Assert.Equal(1f - Easing.Entrance(1f - p), Easing.Exit(p), 5);
        }
    }

    [Fact]
    public void Exit_BackLoadsProgress_AccelerationWitness()
    {
        // Entrance front-loads (decelerating open); its reflection Exit back-loads
        // (accelerating close) — the two curves must diverge at the midpoint.
        Assert.True(Easing.Exit(0.5f) < 0.5f, "The exit curve back-loads progress — most motion lands late.");
        Assert.True(Easing.Entrance(0.5f) > 0.5f, "The entrance curve front-loads progress.");
    }

    [Fact]
    public void Exit_IsMonotonicallyNonDecreasing()
    {
        float previous = Easing.Exit(0f);
        for (int i = 1; i <= 20; i++)
        {
            float current = Easing.Exit(i / 20f);
            Assert.True(current >= previous, $"Exit({i / 20f}) = {current} should be >= previous {previous}");
            previous = current;
        }
    }
}
