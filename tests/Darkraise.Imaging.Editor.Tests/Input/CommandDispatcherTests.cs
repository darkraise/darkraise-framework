// tests/Darkraise.Imaging.Editor.Tests/Input/CommandDispatcherTests.cs
using Darkraise.Imaging.Editor.Input;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Input;

public sealed class CommandDispatcherTests
{
    [Fact]
    public void CanExecute_IsPerCommand_AndFalseForUnregistered()
    {
        var d = new CommandDispatcher();
        var allowed = false;
        d.Register(CommandId.Undo, () => Task.CompletedTask, () => allowed);
        d.Register(CommandId.Redo, () => Task.CompletedTask);

        Assert.False(d.CanExecute(CommandId.Undo)); // gate says no
        Assert.True(d.CanExecute(CommandId.Redo)); // no gate == always executable
        Assert.False(d.CanExecute(CommandId.Save)); // never registered
        allowed = true;
        Assert.True(d.CanExecute(CommandId.Undo)); // gate is re-read, not cached
        Assert.False(d.CanExecute(CommandId.Save)); // still unregistered
    }

    [Fact]
    public async Task InvokeAsync_AwaitsTheHandler_AndDoesNotRunUnregistered()
    {
        var d = new CommandDispatcher();
        var completed = false;
        d.Register(
            CommandId.Save,
            async () =>
            {
                await Task.Yield();
                await Task.Delay(20, TestContext.Current.CancellationToken);
                completed = true;
            }
        );

        await d.InvokeAsync(CommandId.Save);
        Assert.True(completed); // a fire-and-forget dispatcher would still be false here

        await d.InvokeAsync(CommandId.Open); // unregistered: no throw, no effect
    }

    [Fact]
    public async Task InvokeAsync_ReportsHandlerFailure_InsteadOfFaultingSilently()
    {
        var seen = new List<(CommandId, string)>();
        var d = new CommandDispatcher((id, ex) => seen.Add((id, ex.Message)));
        d.Register(CommandId.Save, () => throw new InvalidOperationException("boom"));

        await d.InvokeAsync(CommandId.Save); // must not rethrow (NFR-19 fire-and-forget path)

        Assert.Equal([(CommandId.Save, "boom")], seen);
    }

    [Fact]
    public void Register_Twice_Throws()
    {
        var d = new CommandDispatcher();
        d.Register(CommandId.Save, () => Task.CompletedTask);
        Assert.Throws<InvalidOperationException>(() => d.Register(CommandId.Save, () => Task.CompletedTask));
    }

    [Fact]
    public async Task InvokingADisabledCommandReportsIt()
    {
        var unavailable = new List<CommandId>();
        var d = new CommandDispatcher(onUnavailable: unavailable.Add);
        d.Register(CommandId.Save, () => Task.CompletedTask, () => false);
        await d.InvokeAsync(CommandId.Save);
        Assert.Equal([CommandId.Save], unavailable);
    }

    [Fact]
    public async Task AnUnregisteredCommandIsNotReportedAsUnavailable()
    {
        var unavailable = new List<CommandId>();
        var d = new CommandDispatcher(onUnavailable: unavailable.Add);
        await d.InvokeAsync(CommandId.Save);
        Assert.Empty(unavailable);
    }

    [Fact]
    public void Register_IgnoresAnIdTheFilterRefuses()
    {
        var d = new CommandDispatcher(isEnabled: id => id != CommandId.Save);

        d.Register(CommandId.Save, () => Task.CompletedTask);
        d.Register(CommandId.Save, () => Task.CompletedTask);
        d.Register(CommandId.Open, () => Task.CompletedTask);

        Assert.False(d.IsRegistered(CommandId.Save));
        Assert.False(d.CanExecute(CommandId.Save));
        Assert.False(d.Unregister(CommandId.Save));
        Assert.True(d.IsRegistered(CommandId.Open));
    }
}
