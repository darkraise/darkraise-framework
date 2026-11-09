using Darkraise.Imaging.Editor.Input;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

public sealed class CommandHoldPolicyTests
{
    public static TheoryData<CommandId> EveryCommand()
    {
        var data = new TheoryData<CommandId>();
        foreach (var id in Enum.GetValues<CommandId>())
            data.Add(id);
        return data;
    }

    [Theory]
    [MemberData(nameof(EveryCommand))]
    public void A1_EveryCommandId_HasAClass_AndAnAnswerUnderEveryHold(CommandId id)
    {
        _ = CommandHoldPolicy.ClassOf(id);
        foreach (var hold in Enum.GetValues<DocumentHold>())
            Assert.True(Enum.IsDefined(CommandHoldPolicy.Verdict(id, hold)));
    }

    [Fact]
    public void AnUnclassifiedId_IsRefusedLoudly()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => CommandHoldPolicy.ClassOf((CommandId)9999));
    }

    [Theory]
    [InlineData(CommandId.ZoomFit, CommandClass.View)]
    [InlineData(CommandId.Preferences, CommandClass.View)]
    [InlineData(CommandId.SwapColors, CommandClass.View)]
    [InlineData(CommandId.Open, CommandClass.File)]
    [InlineData(CommandId.CloseDocument, CommandClass.File)]
    [InlineData(CommandId.Save, CommandClass.Output)]
    [InlineData(CommandId.CopyMerged, CommandClass.Output)]
    [InlineData(CommandId.EnterDevelop, CommandClass.Develop)]
    [InlineData(CommandId.ToggleClippingOverlay, CommandClass.Develop)]
    [InlineData(CommandId.Undo, CommandClass.Session)]
    [InlineData(CommandId.StepBackward, CommandClass.Session)]
    [InlineData(CommandId.NewLayer, CommandClass.Edit)]
    [InlineData(CommandId.ToolBrush, CommandClass.Edit)]
    [InlineData(CommandId.NewAdjustmentCurves, CommandClass.Edit)]
    [InlineData(CommandId.Copy, CommandClass.Edit)]
    [InlineData(CommandId.FeatherSelection, CommandClass.Edit)]
    [InlineData(CommandId.SmoothSelection, CommandClass.Edit)]
    public void TheClasses_FollowTheSpecsTable(CommandId id, CommandClass expected)
    {
        Assert.Equal(expected, CommandHoldPolicy.ClassOf(id));
    }

    [Theory]
    [InlineData(CommandId.NewLayer, DocumentHold.None, HoldVerdict.Allow)]
    [InlineData(CommandId.NewLayer, DocumentHold.NoDocument, HoldVerdict.Refuse)]
    [InlineData(CommandId.NewLayer, DocumentHold.Develop, HoldVerdict.Refuse)]
    [InlineData(CommandId.NewLayer, DocumentHold.Transform, HoldVerdict.Refuse)]
    [InlineData(CommandId.NewLayer, DocumentHold.Text, HoldVerdict.Refuse)]
    [InlineData(CommandId.MergeVisible, DocumentHold.Transform, HoldVerdict.Refuse)]
    [InlineData(CommandId.Distort, DocumentHold.Transform, HoldVerdict.Allow)]
    [InlineData(CommandId.Perspective, DocumentHold.Transform, HoldVerdict.Allow)]
    [InlineData(CommandId.Perspective, DocumentHold.Develop, HoldVerdict.Refuse)]
    [InlineData(CommandId.Distort, DocumentHold.Text, HoldVerdict.Refuse)]
    [InlineData(CommandId.NewAdjustmentCurves, DocumentHold.NoDocument, HoldVerdict.Refuse)]
    [InlineData(CommandId.ToolBrush, DocumentHold.Develop, HoldVerdict.Refuse)]
    [InlineData(CommandId.ToolBrush, DocumentHold.Transform, HoldVerdict.Refuse)]
    [InlineData(CommandId.ToolCrop, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.ToolHand, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.ToolZoom, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.Copy, DocumentHold.Text, HoldVerdict.Redirect)]
    [InlineData(CommandId.Cut, DocumentHold.Text, HoldVerdict.Redirect)]
    [InlineData(CommandId.Paste, DocumentHold.Text, HoldVerdict.Redirect)]
    [InlineData(CommandId.SelectAll, DocumentHold.Text, HoldVerdict.Redirect)]
    [InlineData(CommandId.Deselect, DocumentHold.Text, HoldVerdict.Refuse)]
    [InlineData(CommandId.Undo, DocumentHold.None, HoldVerdict.Allow)]
    [InlineData(CommandId.Undo, DocumentHold.NoDocument, HoldVerdict.Refuse)]
    [InlineData(CommandId.Undo, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.Undo, DocumentHold.Transform, HoldVerdict.Refuse)]
    [InlineData(CommandId.Undo, DocumentHold.Text, HoldVerdict.Refuse)]
    [InlineData(CommandId.Redo, DocumentHold.Text, HoldVerdict.Refuse)]
    [InlineData(CommandId.StepBackward, DocumentHold.Text, HoldVerdict.Refuse)]
    [InlineData(CommandId.RedoAlt, DocumentHold.Text, HoldVerdict.Refuse)]
    [InlineData(CommandId.Save, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.Save, DocumentHold.Transform, HoldVerdict.Refuse)]
    [InlineData(CommandId.Save, DocumentHold.Text, HoldVerdict.Allow)]
    [InlineData(CommandId.SaveAs, DocumentHold.Text, HoldVerdict.Refuse)]
    [InlineData(CommandId.ExportAs, DocumentHold.Transform, HoldVerdict.Refuse)]
    [InlineData(CommandId.ExportAs, DocumentHold.NoDocument, HoldVerdict.Refuse)]
    [InlineData(CommandId.CopyMerged, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.EnterDevelop, DocumentHold.None, HoldVerdict.Allow)]
    [InlineData(CommandId.EnterDevelop, DocumentHold.Transform, HoldVerdict.Allow)]
    [InlineData(CommandId.EnterDevelop, DocumentHold.Text, HoldVerdict.Allow)]
    [InlineData(CommandId.EnterDevelop, DocumentHold.NoDocument, HoldVerdict.Refuse)]
    [InlineData(CommandId.ExitDevelop, DocumentHold.None, HoldVerdict.Refuse)]
    [InlineData(CommandId.ResetDevelop, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.ToggleDevelopCrop, DocumentHold.Transform, HoldVerdict.Refuse)]
    [InlineData(CommandId.ZoomFit, DocumentHold.NoDocument, HoldVerdict.Refuse)]
    [InlineData(CommandId.ZoomFit, DocumentHold.Transform, HoldVerdict.Allow)]
    [InlineData(CommandId.TemporaryPan, DocumentHold.NoDocument, HoldVerdict.Refuse)]
    [InlineData(CommandId.TogglePanelLayers, DocumentHold.NoDocument, HoldVerdict.Allow)]
    [InlineData(CommandId.TogglePanelLayers, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.Preferences, DocumentHold.NoDocument, HoldVerdict.Allow)]
    [InlineData(CommandId.NewDocument, DocumentHold.NoDocument, HoldVerdict.Allow)]
    [InlineData(CommandId.Exit, DocumentHold.NoDocument, HoldVerdict.Allow)]
    [InlineData(CommandId.CloseDocument, DocumentHold.NoDocument, HoldVerdict.Refuse)]
    [InlineData(CommandId.Open, DocumentHold.Transform, HoldVerdict.Allow)]
    [InlineData(CommandId.CloseDocument, DocumentHold.Develop, HoldVerdict.Allow)]
    [InlineData(CommandId.ExpandSelection, DocumentHold.Text, HoldVerdict.Refuse)]
    public void TheVerdicts_FollowTheSpecsTable(CommandId id, DocumentHold hold, HoldVerdict expected)
    {
        Assert.Equal(expected, CommandHoldPolicy.Verdict(id, hold));
    }

    [Theory]
    [InlineData(DocumentHold.Transform, "while transforming")]
    [InlineData(DocumentHold.Develop, "in Develop")]
    [InlineData(DocumentHold.Text, "while typing")]
    [InlineData(DocumentHold.NoDocument, "with no picture open")]
    [InlineData(DocumentHold.None, null)]
    public void EachHold_SaysWhy(DocumentHold hold, string? reason)
    {
        Assert.Equal(reason, CommandHoldPolicy.HoldReason(hold));
    }

    [Fact]
    public void WithNothingHeld_OnlyDevelopsOwnCommandsOtherThanEnterAreRefused()
    {
        foreach (var id in Enum.GetValues<CommandId>())
        {
            bool developOnly = CommandHoldPolicy.ClassOf(id) == CommandClass.Develop && id != CommandId.EnterDevelop;
            Assert.Equal(developOnly ? HoldVerdict.Refuse : HoldVerdict.Allow, CommandHoldPolicy.Verdict(id, DocumentHold.None));
        }
    }
}

public sealed class CommandDispatcherGateTests
{
    [Fact]
    public async Task ARefusedCommand_GreysDoesNotRun_AndReportsItsReason()
    {
        var unavailable = new List<CommandId>();
        var d = new CommandDispatcher(
            onUnavailable: unavailable.Add,
            gate: id => id == CommandId.NewLayer ? GateAnswer.Refuse("in Develop") : GateAnswer.Allow
        );
        bool ran = false;
        d.Register(
            CommandId.NewLayer,
            () =>
            {
                ran = true;
                return Task.CompletedTask;
            }
        );

        Assert.False(d.CanExecute(CommandId.NewLayer));
        Assert.Equal("in Develop", d.ReasonFor(CommandId.NewLayer));
        await d.InvokeAsync(CommandId.NewLayer);

        Assert.False(ran);
        Assert.Equal([CommandId.NewLayer], unavailable);
    }

    [Fact]
    public async Task ARedirectedCommand_ShowsEnabled_AndRunsTheRedirectNotItsHandler()
    {
        var calls = new List<string>();
        var d = new CommandDispatcher(gate: _ =>
            GateAnswer.RedirectTo(() =>
            {
                calls.Add("redirect");
                return Task.CompletedTask;
            })
        );
        d.Register(
            CommandId.Copy,
            () =>
            {
                calls.Add("handler");
                return Task.CompletedTask;
            },
            () => false
        );

        Assert.True(d.CanExecute(CommandId.Copy));
        await d.InvokeAsync(CommandId.Copy);

        Assert.Equal(["redirect"], calls);
        Assert.Null(d.ReasonFor(CommandId.Copy));
    }

    [Fact]
    public async Task AnAllowedCommand_StillAsksItsOwnPredicate()
    {
        var unavailable = new List<CommandId>();
        var d = new CommandDispatcher(onUnavailable: unavailable.Add, gate: _ => GateAnswer.Allow);
        d.Register(CommandId.MergeDown, () => Task.CompletedTask, () => false);

        Assert.False(d.CanExecute(CommandId.MergeDown));
        Assert.Null(d.ReasonFor(CommandId.MergeDown));
        await d.InvokeAsync(CommandId.MergeDown);

        Assert.Equal([CommandId.MergeDown], unavailable);
    }

    [Fact]
    public async Task AFaultingRedirect_IsReportedLikeAFaultingHandler()
    {
        var seen = new List<(CommandId, string)>();
        var d = new CommandDispatcher(
            (id, ex) => seen.Add((id, ex.Message)),
            gate: _ => GateAnswer.RedirectTo(() => throw new InvalidOperationException("boom"))
        );
        d.Register(CommandId.Paste, () => Task.CompletedTask);

        await d.InvokeAsync(CommandId.Paste);

        Assert.Equal([(CommandId.Paste, "boom")], seen);
    }
}
