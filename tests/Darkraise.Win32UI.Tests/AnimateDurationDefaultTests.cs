namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;

/// <summary>
/// media-motion.md's preset table fixes each Animate cycle: Spin/Ping/Bounce 1000ms, Pulse 2000ms.
/// Duration defaults to the active preset's cycle — derived live from <see cref="Animate.Type"/>, so
/// Type/Duration assignment order never matters — and an explicit Duration always wins.
/// </summary>
public class AnimateDurationDefaultTests
{
    [Theory]
    [InlineData(AnimationType.Spin, 1000)]
    [InlineData(AnimationType.Ping, 1000)]
    [InlineData(AnimationType.Bounce, 1000)]
    [InlineData(AnimationType.Pulse, 2000)]
    public void Duration_DefaultsToThePresetCycle(AnimationType type, int expectedMs)
    {
        var animate = new Animate { Type = type };
        Assert.Equal(expectedMs, animate.Duration.TotalMilliseconds);
    }

    [Fact]
    public void ExplicitDuration_Wins_RegardlessOfAssignmentOrder()
    {
        var setBefore = new Animate { Duration = TimeSpan.FromMilliseconds(500), Type = AnimationType.Pulse };
        var setAfter = new Animate { Type = AnimationType.Pulse, Duration = TimeSpan.FromMilliseconds(500) };

        Assert.Equal(500, setBefore.Duration.TotalMilliseconds);
        Assert.Equal(500, setAfter.Duration.TotalMilliseconds);
    }

    [Fact]
    public void TypeChange_AfterConstruction_RetargetsTheDefault()
    {
        var animate = new Animate();
        Assert.Equal(1000, animate.Duration.TotalMilliseconds); // Spin is the initial preset

        animate.Type = AnimationType.Pulse;
        Assert.Equal(2000, animate.Duration.TotalMilliseconds);
    }
}
