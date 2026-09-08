namespace Darkraise.Tests.Win32UI;

using System;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A TextBox registers its native EDIT for message routing on the window, and its caret with the
/// window's blink set. Both releases run from <c>OnDisposing</c> — and
/// <c>ContainerControl.DisposeTree</c> nulls <c>IsVisualNode</c>, <c>OwnerWindow</c> and
/// <c>Parent</c> BEFORE calling <c>Dispose</c>. A release that re-resolves the window through the
/// tree therefore finds nothing and does nothing, silently, on the normal teardown path.
/// </summary>
[Collection("ThemeManager")]
public class TextBoxTeardownTests
{
    public TextBoxTeardownTests()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
    }

    private static readonly IntPtr FakeEditHandle = 0x5EED;

    [Fact]
    public void DisposingADetachedTextBox_StillUnregistersItsNativeChild()
    {
        var window = new Window { Width = 300, Height = 200 };
        var box = new TextBox { IsVisualNode = true, OwnerWindow = window };
        window.Add(box);

        box.RegisterNativeChildForTest(window, FakeEditHandle);
        Assert.True(
            window.HasNativeChildForTest(FakeEditHandle),
            "the fixture must actually register, or the check below is free"
        );

        // The real teardown order: detach everything, then dispose.
        window.Remove(box);

        Assert.False(
            window.HasNativeChildForTest(FakeEditHandle),
            "a dead handle left in the routing map roots the disposed control and can be hit by a reused handle value"
        );
    }

    [Fact]
    public void DisposingAFocusedTextBox_StillUnregistersItsCaretBlinker()
    {
        var window = new Window { Width = 300, Height = 200 };
        var box = new TextBox { IsVisualNode = true, OwnerWindow = window };
        window.Add(box);

        // The real focus path does the stamping; the set itself has to be seeded, because
        // RegisterCaretBlinker refuses to add anything while the window has no handle.
        box.OnGotFocus();
        window.AddCaretBlinkerForTest(box);
        Assert.True(window.HasCaretBlinkerForTest(box));

        window.Remove(box);

        Assert.False(
            window.HasCaretBlinkerForTest(box),
            "the window walks the blink set every tick, so a disposed control left in it is invalidated forever"
        );
    }

    [Fact]
    public void LosingFocusNormally_StillUnregistersTheCaretBlinker()
    {
        var window = new Window { Width = 300, Height = 200 };
        var box = new TextBox { IsVisualNode = true, OwnerWindow = window };
        window.Add(box);

        box.OnGotFocus();
        window.AddCaretBlinkerForTest(box);
        box.OnLostFocus();

        // The ordinary path was never broken — it runs while the control is still seated. Pinned so
        // routing the release through the recorded window cannot regress it.
        Assert.False(window.HasCaretBlinkerForTest(box));
    }
}
