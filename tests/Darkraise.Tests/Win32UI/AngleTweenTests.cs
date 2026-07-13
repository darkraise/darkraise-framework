using Darkraise.Win32UI.Controls;

namespace Darkraise.Tests.Win32UI;

// Collection-serialized because the reduced-motion case flips the process-global MotionSettings seam;
// the plain easing cases below must not observe another test's flipped value.
[Collection("ThemeManager")]
public class AngleTweenTests
{
    [Fact]
    public void Snap_SetsAngleImmediately_AndIsNotAnimating()
    {
        var t = new AngleTween();
        t.Snap(45f);

        Assert.Equal(45f, t.Current);
        Assert.False(t.IsAnimating);
        Assert.False(t.Tick(16f)); // already settled
    }

    [Fact]
    public void To_StartsAnimating_AndTicksConvergeToTarget()
    {
        var t = new AngleTween();
        t.Snap(0f);
        t.To(90f);
        Assert.True(t.IsAnimating);

        bool animating = true;
        for (int i = 0; i < 300 && animating; i++)
            animating = t.Tick(16f);

        Assert.False(animating);
        Assert.True(System.MathF.Abs(t.Current - 90f) < 1f, $"expected ~90, got {t.Current}");
    }

    [Fact]
    public void Tick_IsMonotonicTowardTarget()
    {
        var t = new AngleTween();
        t.Snap(0f);
        t.To(90f);

        float prev = t.Current;
        for (int i = 0; i < 10; i++)
        {
            t.Tick(16f);
            Assert.True(t.Current >= prev, "angle should ease toward the target without overshooting backward");
            Assert.True(t.Current <= 90f, "angle should not overshoot the target");
            prev = t.Current;
        }
    }

    // ── Reduced motion (Task 5.3, M-27): §7 policy — chevron/disclosure rotation snaps to target. ──

    [Fact]
    public void Tick_SnapsStraightToTarget_WhenAnimationsAreDisabled()
    {
        using var scope = new MotionSettingsScope(false);
        var t = new AngleTween();
        t.Snap(0f);
        t.To(90f);

        bool stillAnimating = t.Tick(16f); // a single tick

        Assert.False(stillAnimating, "reduced motion settles the rotation in one tick");
        Assert.Equal(90f, t.Current);
        Assert.False(t.IsAnimating);
    }
}
