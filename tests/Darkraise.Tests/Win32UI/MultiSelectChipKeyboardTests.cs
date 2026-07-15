namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// S-17 (selection.md MultiSelect keyboard): "Left/Right move a focus ring across chips, Delete or
/// Backspace removes the focused chip, Backspace with no chip focused removes the last chip",
/// plus the §10 focus-neighbor rule after a removal.
/// </summary>
[Collection("ThemeManager")]
public class MultiSelectChipKeyboardTests
{
    public MultiSelectChipKeyboardTests() => ThemeManager.Initialize();

    private const int VkBack = 0x08;
    private const int VkEnd = 0x23;
    private const int VkHome = 0x24;
    private const int VkLeft = 0x25;
    private const int VkRight = 0x27;
    private const int VkDelete = 0x2E;
    private const int VkF4 = 0x73;

    private static MultiSelect ThreeSelected()
    {
        var ms = new MultiSelect();
        ms.Items.AddRange(["Alpha", "Beta", "Gamma", "Delta"]);
        ms.Toggle(0);
        ms.Toggle(1);
        ms.Toggle(2);
        return ms;
    }

    [Fact]
    public void Left_EntersChipRowFromTheRight_ThenWalksLeft()
    {
        var ms = ThreeSelected();
        Assert.Equal(-1, ms.FocusedChipForTest);

        Assert.True(ms.OnKeyDown(VkLeft));
        Assert.Equal(2, ms.FocusedChipForTest); // enter on the LAST chip

        Assert.True(ms.OnKeyDown(VkLeft));
        Assert.Equal(1, ms.FocusedChipForTest);

        ms.OnKeyDown(VkLeft);
        ms.OnKeyDown(VkLeft); // clamped at the first chip
        Assert.Equal(0, ms.FocusedChipForTest);
    }

    [Fact]
    public void Right_PastTheLastChip_ReturnsFocusToTheField()
    {
        var ms = ThreeSelected();
        ms.OnKeyDown(VkLeft); // chip 2
        Assert.True(ms.OnKeyDown(VkRight));
        Assert.Equal(-1, ms.FocusedChipForTest); // stepping past the last chip clears
    }

    [Fact]
    public void Delete_RemovesTheFocusedChip_NeighborTakesFocus()
    {
        var ms = ThreeSelected();
        ms.OnKeyDown(VkLeft);
        ms.OnKeyDown(VkLeft); // focus the middle chip (Beta)

        Assert.True(ms.OnKeyDown(VkDelete));

        Assert.Equal(["Alpha", "Gamma"], ms.SelectedItems);
        Assert.Equal(1, ms.FocusedChipForTest); // Gamma slid into the freed position
    }

    [Fact]
    public void Delete_LastRemainingChip_ClearsChipFocus()
    {
        var ms = new MultiSelect();
        ms.Items.AddRange(["Alpha"]);
        ms.Toggle(0);
        ms.OnKeyDown(VkLeft);

        ms.OnKeyDown(VkDelete);

        Assert.Empty(ms.SelectedItems);
        Assert.Equal(-1, ms.FocusedChipForTest);
    }

    [Fact]
    public void Backspace_NoChipFocused_RemovesTheLastChip()
    {
        var ms = ThreeSelected();
        Assert.True(ms.OnKeyDown(VkBack));
        Assert.Equal(["Alpha", "Beta"], ms.SelectedItems);
        Assert.Equal(-1, ms.FocusedChipForTest);
    }

    [Fact]
    public void Delete_NoChipFocused_IsANoOp()
    {
        var ms = ThreeSelected();
        Assert.False(ms.OnKeyDown(VkDelete));
        Assert.Equal(3, ms.SelectedItems.Count);
    }

    [Fact]
    public void ArrowKeys_WithNoSelection_FallThrough()
    {
        var ms = new MultiSelect();
        ms.Items.AddRange(["Alpha"]);
        Assert.False(ms.OnKeyDown(VkLeft)); // nothing to focus — the key bubbles
    }

    [Fact]
    public void F4_TogglesThePopup_HwndFree()
    {
        var ms = ThreeSelected();
        var popover = ms.EnsureHwndFreePopoverForTest();

        Assert.True(ms.OnKeyDown(VkF4));
        Assert.True(ms.IsOpen);
        Assert.Equal(IntPtr.Zero, popover.Handle); // no ghost HWND leaked

        Assert.True(ms.OnKeyDown(VkF4));
        Assert.False(ms.IsOpen);
    }

    [Fact]
    public void HomeEnd_MoveTheListHighlight_OnlyWhileOpen()
    {
        var ms = ThreeSelected();
        Assert.False(ms.OnKeyDown(VkHome)); // closed: bubbles
        Assert.False(ms.OnKeyDown(VkEnd));
    }
}
