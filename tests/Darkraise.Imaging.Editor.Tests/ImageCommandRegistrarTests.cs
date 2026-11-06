using System.Reflection;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms.Commands;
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
        var registrar = new ImageCommandRegistrar(dispatcher, new FakeEditorDocuments(), () => window, _ => { }, _ => { });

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
        var registrar = new ImageCommandRegistrar(dispatcher, new FakeEditorDocuments(), () => window, _ => { }, _ => { });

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
        new ImageCommandRegistrar(dispatcher, new FakeEditorDocuments(), () => window, _ => { }, _ => { }).Attach();

        foreach (var id in ImageCommandRegistrar.Registered)
            Assert.False(dispatcher.CanExecute(id), $"{id} is offered with no picture open");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ImageCrop_HonoursDeleteCroppedPixels(bool delete)
    {
        var commands = new CommandDispatcher();
        var documents = new FakeEditorDocuments();
        var surface = new FakeDocumentSurface
        {
            Selection = new FakeSelectionPort { HasSelection = true, SelectionBounds = new RectI(1, 1, 2, 2) },
        };
        documents.Add(new EditorDocument(surface, "a.png", post: action => action()));
        new ImageCommandRegistrar(
            commands,
            documents,
            () => new Panel(),
            _ => { },
            _ => { },
            deleteCroppedPixels: () => delete
        ).Attach();

        await commands.InvokeAsync(CommandId.Crop);

        var crop = Assert.IsType<CropCommand>(Assert.Single(surface.EditPort.Commands));
        var deletes = typeof(CropCommand)
            .GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
            .Single(f => f.FieldType == typeof(bool));
        Assert.Equal(delete, deletes.GetValue(crop));
    }
}
