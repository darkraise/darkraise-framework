using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

/// <summary>
/// Marks the collection that drives <see cref="InputState"/> itself. Held state is process-wide, so
/// these must not run beside anything else — exactly the reason the override exists (see
/// <see cref="Darkraise.Win32UI.Tests.TestInputState"/>), applied to the tests that deliberately break the
/// "nothing is held" pin.
/// </summary>
[CollectionDefinition("LiveInputState", DisableParallelization = true)]
public class LiveInputStateCollectionDefinition;

/// <summary>
/// The chokepoint every control reads held-key state through, and the proof that it actually reaches
/// them. Without this, nothing stops a control going back to <c>NativeMethods.GetKeyState</c>
/// directly and reintroducing a suite whose results depend on what someone is typing.
/// </summary>
[Collection("LiveInputState")]
public class InputStateTests
{
    public InputStateTests() => ThemeManager.Initialize();

    private const int VkShift = 0x10;
    private const int VkRight = 0x27;

    /// <summary>The module initializer's pin is in force by default, so a plain arrow is a plain
    /// step — which is what every arrow-key test in the suite silently assumes.</summary>
    [Fact]
    public void ByDefault_NoKeyReadsAsHeld()
    {
        Assert.False(InputState.IsKeyDown(VkShift));
    }

    /// <summary>Windows reports AltGr as Ctrl with Alt, and AltGr+A types a letter on many layouts.</summary>
    [Theory]
    [InlineData('A', true, false, true)]
    [InlineData('A', true, true, false)]
    [InlineData('A', false, false, false)]
    [InlineData('B', true, false, false)]
    public void SelectAll_IsCtrlA_WithoutAlt(char key, bool ctrl, bool alt, bool expected)
    {
        InputState.KeyDownOverrideForTest = vk => vk == 0x11 && ctrl || vk == 0x12 && alt;
        try
        {
            Assert.Equal(expected, InputState.IsSelectAll(key));
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }

    /// <summary>
    /// The branch that was deciding those failures, now reachable on purpose. A Slider at 4 with Step 2
    /// steps to 6 unshifted and takes the ×10 step shifted — clamped to Max, which is exactly the "10
    /// where 6 was expected" the intermittent failures reported.
    /// </summary>
    [Fact]
    public void ShiftHeld_ReachesAControlsBigStepBranch()
    {
        static Slider Fresh() =>
            new()
            {
                Min = 0,
                Max = 10,
                Step = 2,
                Value = 4,
            };

        var unshifted = Fresh();
        Assert.True(unshifted.OnKeyDown(VkRight));
        Assert.Equal(6, unshifted.Value);

        var shifted = Fresh();
        InputState.KeyDownOverrideForTest = vk => vk == VkShift;
        try
        {
            Assert.True(shifted.OnKeyDown(VkRight));
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }

        Assert.Equal(10, shifted.Value);
        Assert.NotEqual(unshifted.Value, shifted.Value);
    }

    [Fact]
    public void ShiftHeld_StepsARangeSliderThumbTenSteps()
    {
        var slider = new RangeSlider
        {
            Min = 0,
            Max = 100,
            Step = 1,
            Low = 20,
            High = 80,
        };

        InputState.KeyDownOverrideForTest = vk => vk == VkShift;
        try
        {
            Assert.True(slider.OnKeyDown(VkRight));
            Assert.Equal(30, slider.Low);
            Assert.True(slider.OnKeyDown(VirtualKeys.Left));
            Assert.Equal(20, slider.Low);
        }
        finally
        {
            InputState.KeyDownOverrideForTest = _ => false;
        }
    }
}
