namespace Darkraise.Win32UI.Tests;

using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using Xunit;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MenuPopupTimingCollectionDefinition
{
    public const string Name = "MenuPopupTiming";
}

/// <summary>
/// Spec 10.1's acceptance, a 2,000-item ContextMenu opens without visible delay, as a budget on what opening costs
/// before the window appears: sizing the popup and painting its first frame. It runs alone, because next to the
/// parallel classes it would measure the machine's load (closeout spec section 8), and only in Release. The collection
/// runs nothing beside it, so initializing the theme here races no other class.
/// </summary>
[Collection(MenuPopupTimingCollectionDefinition.Name)]
public sealed class MenuPopupTimingTests
{
    // About the delay a person starts to notice between a right-click and the menu.
    private const int BudgetMs = 100;

    private static bool IsDebugBuild =>
        typeof(MenuPopup).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true;

    [Fact]
    [Trait("Category", "Timing")]
    public void ATwoThousandItemMenu_SizesAndPaintsAFrameWithinBudget()
    {
        Assert.SkipWhen(
            IsDebugBuild,
            "The 100 ms budget is measured in Release: run tools/test.sh --project win32ui -c Release MenuPopupTiming"
        );
        ThemeManager.Initialize();
        var items = MenuPopupScrollTests.TwoThousand();
        SizeAndPaint(items); // warm-up: JIT and the DirectWrite text-format cache

        var best = TimeSpan.MaxValue;
        for (int run = 0; run < 3; run++)
        {
            long start = Stopwatch.GetTimestamp();
            SizeAndPaint(items);
            var elapsed = Stopwatch.GetElapsedTime(start);
            if (elapsed < best)
                best = elapsed;
        }

        Assert.True(
            best <= TimeSpan.FromMilliseconds(BudgetMs),
            $"the best of three openings took {best.TotalMilliseconds:F1} ms to size and paint a frame"
        );
    }

    private static void SizeAndPaint(List<MenuItem> items)
    {
        var popup = new MenuPopup(items, onDismiss: null);
        var (width, height) = popup.LayOutForTest(1000);
        popup.OnPaintContent(new RecordingDrawingContext(), new Darkraise.Win32UI.Layout.Rectangle(0, 0, width, height));
    }
}
