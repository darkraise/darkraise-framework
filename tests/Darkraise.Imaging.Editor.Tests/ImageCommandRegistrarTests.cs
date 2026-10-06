using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ImageCommandRegistrarTests
{
    [Fact]
    public void AttachRegistersEveryClaimedId_AndDetachReleasesThem()
    {
        using var window = new Window();
        var dispatcher = new CommandDispatcher();
        var registrar = new ImageCommandRegistrar(
            dispatcher,
            new FakeEditorDocuments(),
            () => window,
            _ => { },
            _ => { }
        );

        registrar.Attach();
        foreach (var id in ImageCommandRegistrar.Registered)
            Assert.True(dispatcher.IsRegistered(id), $"{id} is claimed but nothing holds it");

        registrar.Detach();
        foreach (var id in ImageCommandRegistrar.Registered)
            Assert.False(dispatcher.IsRegistered(id), $"{id} is still held after Detach");
    }

    [Fact]
    public void DetachLeavesAnIdTheHostRegisteredFirst()
    {
        using var window = new Window();
        var dispatcher = new CommandDispatcher();
        dispatcher.Register(CommandId.Crop, () => Task.CompletedTask);
        var registrar = new ImageCommandRegistrar(
            dispatcher,
            new FakeEditorDocuments(),
            () => window,
            _ => { },
            _ => { }
        );

        registrar.Attach();
        registrar.Detach();

        Assert.True(dispatcher.IsRegistered(CommandId.Crop));
        Assert.False(dispatcher.IsRegistered(CommandId.ImageSize));
    }

    [Fact]
    public void EveryImageCommandGreysWithNoPictureOpen()
    {
        using var window = new Window();
        var dispatcher = new CommandDispatcher();
        new ImageCommandRegistrar(
            dispatcher,
            new FakeEditorDocuments(),
            () => window,
            _ => { },
            _ => { }
        ).Attach();

        foreach (var id in ImageCommandRegistrar.Registered)
            Assert.False(dispatcher.CanExecute(id), $"{id} is offered with no picture open");
    }
}
