namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>
/// The close button must be the last child as soon as Content or Footer is assigned, so a measure pass over
/// the dialog's children never sees the list reordered underneath it. Nothing here creates a window handle.
/// </summary>
[Collection("ThemeManager")]
public class ModalDialogCloseButtonOrderTests
{
    public ModalDialogCloseButtonOrderTests() => ThemeManager.Initialize();

    private sealed class ReentrantProbe(ModalDialog dialog) : Panel
    {
        private bool _fired;

        public override Size MeasureOverride(Size available)
        {
            if (!_fired)
            {
                _fired = true;
                dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
            }
            return base.MeasureOverride(available);
        }
    }

    [Fact]
    public void ContentSetOnUnsizedDialogLeavesCloseButtonLast()
    {
        var dialog = new ModalDialog { Content = new Panel() };

        Assert.Same(dialog.CloseButtonForTest, dialog.Children[^1]);
    }

    [Fact]
    public void ReentrantArrangeDuringMeasureDoesNotThrow()
    {
        var dialog = new ModalDialog
        {
            Title = "Reentrant",
            CardWidth = 400,
            CardHeight = 300,
        };
        dialog.OwnerWindow = new Window { Width = 800, Height = 600 };
        dialog.IsVisualNode = true;
        dialog.Content = new ReentrantProbe(dialog);

        var ex = Record.Exception(() => dialog.Measure(new Size(800, 600)));

        Assert.Null(ex);
    }
}
