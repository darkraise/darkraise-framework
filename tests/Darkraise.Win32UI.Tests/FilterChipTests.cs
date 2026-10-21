namespace Darkraise.Win32UI.Tests;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class FilterChipTests
{
    public FilterChipTests() => ThemeManager.Initialize();

    private static RecordingDrawingContext Paint(FilterChip chip)
    {
        var size = chip.Measure(new Win32UI.Layout.Size(400, 100));
        chip.ArrangeOverride(new Win32UI.Layout.Rectangle(0, 0, size.Width, size.Height));
        var ctx = new RecordingDrawingContext();
        chip.PaintContentForTest(ctx);
        return ctx;
    }

    [Fact]
    public void RestIsTransparentWithABorder()
    {
        var chip = new FilterChip { Text = "Images" };

        Assert.Equal(Graphics.Color.Transparent, chip.CurrentBoxStyle.Background);
        Assert.Equal(ThemeManager.Current.Border, chip.CurrentBoxStyle.BorderColor);
    }

    [Fact]
    public void SelectedPaintsTheSelectionFillAndAPrimaryBorder()
    {
        var chip = new FilterChip { Text = "Images", IsSelected = true };

        Assert.Equal(ThemeManager.Current.Primary.Base, chip.CurrentBoxStyle.BorderColor);
        var ctx = Paint(chip);
        Assert.Contains(ctx.Rects, r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.SelectionFill);
    }

    [Fact]
    public void HoveredSelectedKeepsTheSelectionAlphaOverTheHoverStep()
    {
        var chip = new FilterChip { Text = "Images", IsSelected = true };
        chip.IsHovered = true;
        chip.OnMouseEnter();

        Assert.Equal(ThemeManager.Current.HoverStepFor(chip.HostSurface), chip.CurrentBoxStyle.Background);
        var ctx = Paint(chip);
        var selection = ctx.Rects.Single(r => r.Op == "FillRoundedRect" && r.Color == ThemeManager.Current.SelectionFill);
        Assert.Equal(36, selection.Color.A);
    }

    [Fact]
    public void FilterClickTogglesAndRaisesEvents()
    {
        int selected = 0;
        int clicked = 0;
        var chip = new FilterChip { Text = "Images" };
        chip.SelectedChanged += () => selected++;
        chip.Click += () => clicked++;

        chip.ActivateForTest();
        Assert.True(chip.IsSelected);
        chip.ActivateForTest();
        Assert.False(chip.IsSelected);
        Assert.Equal(2, selected);
        Assert.Equal(2, clicked);
    }

    [Fact]
    public void ChoiceClickSelectsButNeverDeselects()
    {
        var chip = new FilterChip { Text = "All", Mode = FilterChipMode.Choice };

        chip.ActivateForTest();
        chip.ActivateForTest();

        Assert.True(chip.IsSelected);
    }

    [Fact]
    public void AssistNeverStaysSelected()
    {
        int clicked = 0;
        var chip = new FilterChip { Text = "Add filter", Mode = FilterChipMode.Assist };
        chip.Click += () => clicked++;

        chip.ActivateForTest();
        chip.IsSelected = true;

        Assert.False(chip.IsSelected);
        Assert.Equal(1, clicked);
    }

    [Fact]
    public void RemoveGlyphClickRaisesRemoveWithoutToggling()
    {
        int removed = 0;
        var chip = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
        chip.RemoveRequested += () => removed++;
        Paint(chip);
        var glyph = chip.RemoveGlyphRectForTest;
        int x = (int)(glyph.X + glyph.Width / 2);
        int y = (int)(glyph.Y + glyph.Height / 2);

        chip.OnMouseDown(MouseButton.Left, x, y);
        chip.OnMouseUp(MouseButton.Left, x, y);
        chip.OnClick();

        Assert.Equal(1, removed);
        Assert.False(chip.IsSelected);
    }

    [Fact]
    public void ARemovePressReleasedOutsideTheChipDoesNotSwallowTheNextKeyboardActivation()
    {
        int removed = 0;
        var chip = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
        chip.RemoveRequested += () => removed++;
        Paint(chip);
        var glyph = chip.RemoveGlyphRectForTest;
        int x = (int)(glyph.X + glyph.Width / 2);
        int y = (int)(glyph.Y + glyph.Height / 2);

        chip.OnMouseDown(MouseButton.Left, x, y);
        chip.OnMouseUp(MouseButton.Left, chip.Width + 40, y);
        chip.OnKeyDown(VirtualKeys.Return);

        Assert.Equal(0, removed);
        Assert.True(chip.IsSelected);
    }

    [Theory]
    [InlineData(VirtualKeys.Delete)]
    [InlineData(VirtualKeys.Back)]
    public void DeleteAndBackspaceRemoveARemovableChip(int key)
    {
        int removed = 0;
        var chip = new FilterChip { Text = "Owner: Alice", Mode = FilterChipMode.Removable };
        chip.RemoveRequested += () => removed++;

        Assert.True(chip.OnKeyDown(key));
        Assert.Equal(1, removed);
    }

    [Theory]
    [InlineData(VirtualKeys.Delete)]
    [InlineData(VirtualKeys.Back)]
    public void DeleteAndBackspaceDoNothingOnADisabledChip(int key)
    {
        int removed = 0;
        var chip = new FilterChip
        {
            Text = "Owner: Alice",
            Mode = FilterChipMode.Removable,
            Enabled = false,
        };
        chip.RemoveRequested += () => removed++;

        chip.OnKeyDown(key);

        Assert.Equal(0, removed);
    }

    [Fact]
    public void ReplacingTheMenuDetachesTheOldOne()
    {
        var first = new DropdownMenu();
        var second = new DropdownMenu();
        var chip = new FilterChip
        {
            Text = "Owner",
            Mode = FilterChipMode.Dropdown,
            Menu = first,
        };

        chip.Menu = second;

        Assert.Null(first.Target);
        Assert.Same(chip, second.Target);
    }

    [Theory]
    [InlineData(VirtualKeys.Return)]
    [InlineData(VirtualKeys.AltDown)]
    public void DropdownKeysOpenTheMenu(int key)
    {
        var menu = new DropdownMenu { HwndFreeOpenForTest = true };
        var chip = new FilterChip
        {
            Text = "Owner",
            Mode = FilterChipMode.Dropdown,
            Menu = menu,
        };

        chip.OnKeyDown(key);

        Assert.True(menu.IsOpen);
        Assert.Same(chip, menu.Target);
    }

    [Fact]
    public void DropdownWithoutAMenuRaisesClick()
    {
        int clicked = 0;
        var chip = new FilterChip { Text = "Owner", Mode = FilterChipMode.Dropdown };
        chip.Click += () => clicked++;

        chip.ActivateForTest();

        Assert.Equal(1, clicked);
    }

    [Fact]
    public void DropdownWithAMenuOpensItWithoutRaisingClick()
    {
        int clicked = 0;
        var menu = new DropdownMenu { HwndFreeOpenForTest = true };
        var chip = new FilterChip
        {
            Text = "Owner",
            Mode = FilterChipMode.Dropdown,
            Menu = menu,
        };
        chip.Click += () => clicked++;

        chip.ActivateForTest();

        Assert.True(menu.IsOpen);
        Assert.Equal(0, clicked);
    }

    [Fact]
    public void CheckWidthIsReservedAtRest()
    {
        var chip = new FilterChip { Text = "Images" };
        int rest = chip.Measure(new Win32UI.Layout.Size(400, 100)).Width;

        chip.IsSelected = true;

        Assert.Equal(rest, chip.Measure(new Win32UI.Layout.Size(400, 100)).Width);
    }

    [Fact]
    public void SelectedFilterChipPaintsACheck()
    {
        var chip = new FilterChip { Text = "Images", IsSelected = true };

        Paint(chip);

        Assert.True(chip.PaintedCheckForTest);
    }

    [Fact]
    public void DenseIsShorterAndNarrower()
    {
        var regular = new FilterChip { Text = "Images" }.Measure(new Win32UI.Layout.Size(400, 100));
        var dense = new FilterChip { Text = "Images", Dense = true }.Measure(new Win32UI.Layout.Size(400, 100));

        Assert.Equal(ThemeManager.Current.Cell, regular.Height);
        Assert.Equal(ThemeManager.Current.CellSm, dense.Height);
        Assert.True(dense.Width < regular.Width);
    }

    [Fact]
    public void CountWidensTheChip()
    {
        int without = new FilterChip { Text = "Images" }
            .Measure(new Win32UI.Layout.Size(400, 100))
            .Width;
        int with = new FilterChip { Text = "Images", Count = 12 }
            .Measure(new Win32UI.Layout.Size(400, 100))
            .Width;

        Assert.True(with > without);
    }

    [Fact]
    public void BusyIconlessDropdownReservesTheSpinnerSlot()
    {
        var chip = new FilterChip { Text = "Owner", Mode = FilterChipMode.Dropdown };
        int idle = chip.Measure(new Win32UI.Layout.Size(400, 100)).Width;

        chip.IsBusy = true;
        int busy = chip.Measure(new Win32UI.Layout.Size(400, 100)).Width;

        Assert.Equal(idle + 16 + (int)ThemeManager.Current.SpacingXs, busy);
        Paint(chip);
        Assert.True(chip.PaintedSpinnerForTest);
    }

    [Fact]
    public void DenseBusyChipPaintsNoSpinner()
    {
        var chip = new FilterChip
        {
            Text = "Owner",
            Mode = FilterChipMode.Dropdown,
            Dense = true,
            IsBusy = true,
        };

        Paint(chip);

        Assert.False(chip.PaintedSpinnerForTest);
    }

    [Fact]
    public void TheSpinnerTicksOnlyWhileBusyAndNotDense()
    {
        var window = new Window { Width = 200, Height = 200 };
        window.SetFrameSchedulerForTest(new Graphics.FrameScheduler(window));
        var scheduler = window.FrameScheduler!;
        var chip = new FilterChip
        {
            Text = "Images",
            IsVisualNode = true,
            OwnerWindow = window,
        };

        chip.IsBusy = true;
        Assert.True(scheduler.IsRegisteredContinuousForTest(chip));

        chip.Dense = true;
        Assert.False(scheduler.IsRegisteredContinuousForTest(chip));

        chip.Dense = false;
        Assert.True(scheduler.IsRegisteredContinuousForTest(chip));

        chip.IsBusy = false;
        Assert.False(scheduler.IsRegisteredContinuousForTest(chip));
    }

    [Fact]
    public void BeginExitSettlesSynchronouslyWithoutAScheduler()
    {
        int settled = 0;
        var chip = new FilterChip { Text = "Images" };

        chip.BeginExit(() => settled++);

        Assert.Equal(1, settled);
    }

    [Fact]
    public void BeginEnterLeavesTheChipOpaqueWithoutAScheduler()
    {
        var chip = new FilterChip { Text = "Images" };

        chip.BeginEnter();

        Assert.Equal(1f, chip.Opacity);
    }

    [Fact]
    public void DisabledIgnoresActivation()
    {
        var chip = new FilterChip { Text = "Images", Enabled = false };

        chip.ActivateForTest();

        Assert.False(chip.IsSelected);
    }
}
