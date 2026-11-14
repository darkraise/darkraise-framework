using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class EditorStatusTests
{
    [EditorFact]
    public void EveryWriteRaisesItsProperty_EvenWhenTheValueIsUnchanged()
    {
        var status = new EditorStatus();
        var raised = new List<string?>();
        status.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        status.Message = "Nothing to undo in Develop";
        status.Message = "Nothing to undo in Develop";
        status.ZoomPercent = 100;
        status.Document = null;

        Assert.Equal(
            [
                nameof(EditorStatus.Message),
                nameof(EditorStatus.Message),
                nameof(EditorStatus.ZoomPercent),
                nameof(EditorStatus.Document),
            ],
            raised
        );
    }

    [EditorFact]
    public void ANullMessageReadsAsEmpty()
    {
        var status = new EditorStatus { Message = "Saved" };

        status.Message = null!;

        Assert.Equal("", status.Message);
    }

    [EditorFact]
    public void HintAndModifiersRaiseOnEveryWrite_EvenWhenUnchanged()
    {
        var status = new EditorStatus();
        var raised = new List<string?>();
        status.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        status.Hint = "Drag to paint.";
        status.Hint = "Drag to paint.";
        status.Modifiers = KeyModifiers.Shift;
        status.Modifiers = KeyModifiers.Shift;

        Assert.Equal(
            [
                nameof(EditorStatus.Hint),
                nameof(EditorStatus.Hint),
                nameof(EditorStatus.Modifiers),
                nameof(EditorStatus.Modifiers),
            ],
            raised
        );
        Assert.Equal(KeyModifiers.Shift, status.Modifiers);
    }

    [EditorFact]
    public void ANewStatusHasNoHintAndNoKeys_AndANullHintReadsAsEmpty()
    {
        var status = new EditorStatus();
        Assert.Equal("", status.Hint);
        Assert.Equal(KeyModifiers.None, status.Modifiers);

        status.Hint = "Drag to paint.";
        status.Hint = null!;

        Assert.Equal("", status.Hint);
    }

    [EditorFact]
    public void AToolWithNothingToSayHasAnEmptyHint()
    {
        IToolController tool = new PlaceholderToolController(ToolId.Brush);

        Assert.Equal("", tool.HintFor(KeyModifiers.Shift | KeyModifiers.Alt));
    }

    private static Task Clock(
        List<TaskCompletionSource> clocks,
        List<TimeSpan> durations,
        TimeSpan duration,
        CancellationToken ct
    )
    {
        var clock = new TaskCompletionSource();
        _ = ct.Register(() => clock.TrySetCanceled(ct));
        clocks.Add(clock);
        durations.Add(duration);
        return clock.Task;
    }

    [EditorFact]
    public async Task A23_AMessage_ReturnsToReadyAfterFourSeconds()
    {
        List<TaskCompletionSource> clocks = [];
        List<TimeSpan> durations = [];
        var status = new EditorStatus(a => a(), (d, ct) => Clock(clocks, durations, d, ct));

        status.Say("Merge Visible isn't available while transforming.");
        // Completed off the UI thread, the held gate lets its awaiter finish inline, so whatever it updates or posts
        // to this test's UI thread is done or queued before the test resumes.
        await Task.Run(clocks[^1].SetResult, TestContext.Current.CancellationToken);

        Assert.Equal([TimeSpan.FromMilliseconds(4000)], durations);
        Assert.Equal(StatusBar.RestingMessage, status.Message);
    }

    [EditorFact]
    public async Task ALaterMessage_OutlivesTheEarliersClock()
    {
        List<TaskCompletionSource> clocks = [];
        List<TimeSpan> durations = [];
        var status = new EditorStatus(a => a(), (d, ct) => Clock(clocks, durations, d, ct));

        status.Say("First.");
        status.Say("Second.");

        Assert.True(clocks[0].Task.IsCanceled);
        Assert.Equal("Second.", status.Message);
        await Task.Run(clocks[1].SetResult, TestContext.Current.CancellationToken);
        Assert.Equal(StatusBar.RestingMessage, status.Message);
    }

    /// <summary>Spec §3.1: an operation's progress text is unaffected by the clock and by the next command.</summary>
    [EditorFact]
    public void A23_ProgressText_StaysUntilReplaced()
    {
        List<TaskCompletionSource> clocks = [];
        List<TimeSpan> durations = [];
        var status = new EditorStatus(a => a(), (d, ct) => Clock(clocks, durations, d, ct));

        status.Say("Merge Visible isn't available while transforming.");
        status.Message = "Content-Aware Fill: 40%";
        status.ClearMessage();

        Assert.True(clocks[0].Task.IsCanceled);
        Assert.Single(durations);
        Assert.Equal("Content-Aware Fill: 40%", status.Message);
    }

    [EditorFact]
    public async Task A23_ARefusal_ClearsAtTheNextCommand_AndAtAToolChange()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();

        await workspace.Commands.InvokeAsync(CommandId.NewLayer);
        Assert.Equal("New Layer isn't available with no picture open.", workspace.Status.Message);
        await workspace.Commands.InvokeAsync(CommandId.TogglePanelColor);
        Assert.Equal(StatusBar.RestingMessage, workspace.Status.Message);

        await workspace.Commands.InvokeAsync(CommandId.NewLayer);
        workspace.Tools.Select(workspace.Tools.Active.Id == ToolId.Brush ? ToolId.Eraser : ToolId.Brush);
        Assert.Equal(StatusBar.RestingMessage, workspace.Status.Message);
    }
}
