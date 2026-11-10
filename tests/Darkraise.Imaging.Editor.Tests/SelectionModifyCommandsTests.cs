using System.Reflection;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Selections;
using Darkraise.Imaging.Selections.Commands;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class SelectionModifyCommandsTests
{
    private static (CommandDispatcher Commands, FakeDocumentSurface Surface, FakeSelectionPort Selection) Attach(double? answer)
    {
        var commands = new CommandDispatcher();
        var selection = new FakeSelectionPort { HasSelection = true };
        var surface = new FakeDocumentSurface { Selection = selection };
        new SelectionModifyCommands(
            commands,
            () => surface,
            () => new Panel(),
            _ => { },
            (_, _) => Task.FromResult(answer)
        ).Attach();
        return (commands, surface, selection);
    }

    private static SelectionModification ModificationOf(ModifySelectionCommand command) =>
        (SelectionModification)
            typeof(ModifySelectionCommand)
                .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
                .Single(f => f.FieldType == typeof(SelectionModification))
                .GetValue(command)!;

    [Theory]
    [InlineData(CommandId.FeatherSelection, typeof(FeatherModification))]
    [InlineData(CommandId.ExpandSelection, typeof(ExpandModification))]
    [InlineData(CommandId.ContractSelection, typeof(ContractModification))]
    [InlineData(CommandId.BorderSelection, typeof(BorderModification))]
    [InlineData(CommandId.SmoothSelection, typeof(SmoothModification))]
    public async Task EachModify_IsOneEngineCommand(CommandId id, Type expected)
    {
        var (commands, surface, _) = Attach(4);

        await commands.InvokeAsync(id);

        var command = Assert.IsType<ModifySelectionCommand>(Assert.Single(surface.EditPort.Commands));
        Assert.IsType(expected, ModificationOf(command));
    }

    [Fact]
    public async Task Expand_TakesTheTypedPixels()
    {
        var (commands, surface, _) = Attach(7);

        await commands.InvokeAsync(CommandId.ExpandSelection);

        var command = (ModifySelectionCommand)Assert.Single(surface.EditPort.Commands);
        Assert.Equal(new ExpandModification(7), ModificationOf(command));
    }

    [Fact]
    public async Task ACancelledDialog_ChangesNothing()
    {
        var (commands, surface, _) = Attach(null);

        await commands.InvokeAsync(CommandId.FeatherSelection);

        Assert.Empty(surface.EditPort.Commands);
    }

    [Fact]
    public void WithNoSelection_EveryModifyIsGreyed()
    {
        var (commands, _, selection) = Attach(4);
        selection.HasSelection = false;

        foreach (var id in SelectionModifyCommands.Registered)
            Assert.False(commands.CanExecute(id), $"{id} is offered with nothing selected");
    }

    [Theory]
    [InlineData(CommandId.FeatherSelection, 0.1, 1000)]
    [InlineData(CommandId.ExpandSelection, 1, 500)]
    [InlineData(CommandId.ContractSelection, 1, 500)]
    [InlineData(CommandId.BorderSelection, 1, 200)]
    [InlineData(CommandId.SmoothSelection, 1, 100)]
    public void EachField_TakesTheEnginesRange(CommandId id, double min, double max)
    {
        var field = ModifySelectionDialog.FieldFor(id);
        Assert.Equal(min, field.Min);
        Assert.Equal(max, field.Max);
    }
}
