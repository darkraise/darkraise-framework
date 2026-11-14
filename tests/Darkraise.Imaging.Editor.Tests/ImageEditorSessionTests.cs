using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

public sealed class ImageEditorSessionTests
{
    [EditorFact]
    public async Task AFaultingCommandIsReportedThroughTheHost()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        workspace.Commands.Register(CommandId.Exit, () => Task.FromException(new InvalidOperationException("boom")));

        await workspace.Commands.InvokeAsync(CommandId.Exit);

        Assert.Equal(["Couldn't finish Exit: boom"], h.Errors);
    }

    [EditorFact]
    public async Task DisposingTheSessionDisposesTheWorkspacesStillOpen()
    {
        await using var h = new EditorTestHost();
        var a = h.AddWorkspace(new FakeEditorDocuments());
        var b = h.AddWorkspace(new FakeEditorDocuments());
        Assert.True(a.Commands.IsRegistered(CommandId.ImageSize));

        h.Session.Dispose();

        Assert.Empty(h.Session.OpenWorkspaces);
        Assert.False(a.Commands.IsRegistered(CommandId.ImageSize));
        Assert.False(b.Commands.IsRegistered(CommandId.ImageSize));
    }

    [EditorFact]
    public async Task DisposingReleasesTheColorWiring()
    {
        await using var h = new EditorTestHost();
        var red = new ColorRgba(200, 10, 10, 255);
        var green = new ColorRgba(10, 200, 10, 255);
        var blue = new ColorRgba(10, 10, 200, 255);

        h.Session.ToolColors.Foreground = red;
        Assert.Equal(red, h.Session.ColorModel.Foreground.Rgba);
        h.Session.ColorModel.ApplySample(green);
        Assert.Equal(green, h.Session.ToolColors.Foreground);

        h.Session.Dispose();

        h.Session.ToolColors.Foreground = blue;
        Assert.Equal(green, h.Session.ColorModel.Foreground.Rgba);
        h.Session.ColorModel.ApplySample(red);
        Assert.Equal(blue, h.Session.ToolColors.Foreground);
    }

    [EditorFact]
    public async Task TheSessionLoadsEveryToolOptionWhenItIsCreated()
    {
        await using var h = new EditorTestHost(settings =>
            settings.Update(s => s with { ToolOptions = s.ToolOptions with { Brush = new BrushOptions(37, 1, 1, 1) } })
        );

        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        Assert.Equal(37, brush.Size);
    }

    [EditorFact]
    public async Task DisposingTheSessionPersistsEveryToolOption()
    {
        await using var h = new EditorTestHost();
        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        brush.Size = 61;

        h.Session.Dispose();

        Assert.Equal(61, h.Settings.Current.ToolOptions.Brush.Size);
    }

    [EditorFact]
    public async Task BuildingAWorkspace_NeitherReloadsNorReplacesTheSessionsOptions()
    {
        await using var h = new EditorTestHost();
        var brush = Assert.IsType<BrushOptionsViewModel>(h.Session.ToolSelection.OptionsFor(ToolId.Brush));
        brush.Size = 42;

        var workspace = h.AddWorkspace();

        Assert.Same(brush, workspace.Tools.OptionsFor(ToolId.Brush));
        Assert.Equal(42, brush.Size);
        Assert.Same(h.Session.ToolSelection.SelectionModes, workspace.Tools.SelectionModes);
    }

    private static EditorHost BareHost(Window window) =>
        new()
        {
            Settings = new InMemoryEditorSettingsStore(),
            ReportError = _ => { },
            ReportWarning = _ => { },
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => window,
            PerformLayout = () => { },
            FocusedControl = () => null,
            IsModalOpen = () => false,
            Post = action => action(),
        };

    private static ClipboardService FakeClipboard() => new(new FakeClipboardTransport(), new FakeClipboardPort());

    [EditorFact]
    public async Task TheDevelopFlag_WithoutAPresetStore_IsRefused()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();

        var ex = Assert.Throws<ArgumentException>(() =>
            ImageEditorSession.Create(
                engine,
                BareHost(window),
                new EditorSessionOptions { Clipboard = FakeClipboard(), Features = EditorFeatures.Develop }
            )
        );
        Assert.Contains("DevelopPresets", ex.Message, StringComparison.Ordinal);
    }

    [EditorFact]
    public async Task FeaturesAreNoneByDefault_AndNeedNoPresetStore()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();
        var options = new EditorSessionOptions { Clipboard = FakeClipboard() };

        using var session = ImageEditorSession.Create(engine, BareHost(window), options);

        Assert.Equal(EditorFeatures.None, options.Features);
        Assert.Equal(EditorFeatures.None, session.Features);
        Assert.Throws<InvalidOperationException>(() => session.DevelopPresets);
    }

    [EditorFact]
    public async Task AFeatureBitOutsideAll_IsRefused()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();

        var ex = Assert.Throws<ArgumentException>(() =>
            ImageEditorSession.Create(
                engine,
                BareHost(window),
                new EditorSessionOptions { Clipboard = FakeClipboard(), Features = (EditorFeatures)(1L << 40) }
            )
        );
        Assert.Contains("Features", ex.Message, StringComparison.Ordinal);
    }

    [EditorFact]
    public async Task TheSessionAndItsWorkspacesExposeTheFeatures()
    {
        await using var h = new EditorTestHost(features: EditorFeatures.Brush | EditorFeatures.LayersPanel);

        Assert.Equal(EditorFeatures.Brush | EditorFeatures.LayersPanel, h.Session.Features);
        Assert.Equal(h.Session.Features, h.AddWorkspace().Features);
    }
}
