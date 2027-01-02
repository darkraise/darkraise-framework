using System.Reflection;
using Darkraise.Imaging.Documents;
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

    [Theory]
    [InlineData(CommandId.RotateCanvas90Cw)]
    [InlineData(CommandId.FlipCanvasHorizontal)]
    [InlineData(CommandId.RevealAll)]
    [InlineData(CommandId.Crop)]
    public async Task ACanvasCommandTheEngineRefusesForTheSizeLimit_SaysSo(CommandId id)
    {
        using var window = new Window();
        var dispatcher = new CommandDispatcher();
        var documents = new FakeEditorDocuments();
        var surface = new FakeDocumentSurface
        {
            Selection = new FakeSelectionPort { HasSelection = true, SelectionBounds = new RectI(0, 0, 2, 2) },
        };
        surface.EditPort.Result = CommandResult.Fail(
            new CommandFailure(nameof(DocumentLimitException), "Canvas axis exceeds 32768 px (was 40000×20)")
        );
        await using var document = new EditorDocument(surface, "a.png", post: action => action());
        documents.Add(document);
        var reported = new List<string>();
        new ImageCommandRegistrar(dispatcher, documents, () => window, _ => { }, reported.Add).Attach();

        await dispatcher.InvokeAsync(id);

        string message = Assert.Single(reported);
        Assert.StartsWith(CommandLabels.MenuLabel(id), message, StringComparison.Ordinal);
        Assert.Contains("over a limit of the document. Canvas axis exceeds 32768 px", message, StringComparison.Ordinal);
        Assert.EndsWith(".", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ACanvasCommandTheEngineAccepts_SaysNothing()
    {
        using var window = new Window();
        var dispatcher = new CommandDispatcher();
        var documents = new FakeEditorDocuments();
        await using var document = new EditorDocument(new FakeDocumentSurface(), "a.png", post: action => action());
        documents.Add(document);
        var reported = new List<string>();
        new ImageCommandRegistrar(dispatcher, documents, () => window, _ => { }, reported.Add).Attach();

        await dispatcher.InvokeAsync(CommandId.RotateCanvas90Cw);

        Assert.Empty(reported);
    }
}
