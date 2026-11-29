using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Win32UI.Controls;
using Xunit;
using static Darkraise.Imaging.Editor.Tests.ControlClicks;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>Develop's question about edits not yet applied, in the shape of the host's unsaved-changes prompt (D133).</summary>
public sealed class DevelopLeaveDialogTests
{
    [EditorTheory]
    [InlineData(false, new[] { "Discard", "Cancel", "Apply" })]
    [InlineData(true, new[] { "Cancel", "Apply and Save" })]
    public async Task TheButtonsReadInThePromptsOrder_AndTheLastOneApplies(bool saving, string[] labels)
    {
        await using var h = new EditorTestHost();

        var answer = DevelopLeaveDialog.AskAsync(
            h.Window,
            "Apply your Develop edits to \"photo.png\"?",
            saving,
            TestContext.Current.CancellationToken
        );
        var dialog = Assert.IsAssignableFrom<ModalDialog>(h.Window.Children[^1]);
        var buttons = DialogFixtures.Descendants(dialog.Footer!).OfType<Button>().ToList();
        Assert.Equal(labels, buttons.Select(b => b.Text).ToArray());
        RaiseClick(buttons[^1]);

        Assert.Equal(DevelopLeaveChoice.Apply, await answer);
        Assert.DoesNotContain(dialog, h.Window.Children);
    }

    [EditorFact]
    public async Task ACancelledToken_ClosesTheQuestion_AnsweringCancel()
    {
        await using var h = new EditorTestHost();
        using var cts = new CancellationTokenSource();

        var answer = DevelopLeaveDialog.AskAsync(h.Window, "Apply your Develop edits to \"photo.png\"?", false, cts.Token);
        await cts.CancelAsync();

        Assert.Equal(DevelopLeaveChoice.Cancel, await answer);
    }
}
