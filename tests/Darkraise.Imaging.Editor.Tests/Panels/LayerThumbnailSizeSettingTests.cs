using System.Collections.Concurrent;
using System.Text.Json;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Panels;

public sealed class LayerThumbnailSizeSettingTests
{
    private sealed class CountingSettingsStore : IEditorSettingsStore
    {
        private readonly InMemoryEditorSettingsStore _inner = new();
        private EventHandler? _changed;

        public int Subscribers => _changed?.GetInvocationList().Length ?? 0;

        public EditorSettings Current => _inner.Current;

        public void Update(Func<EditorSettings, EditorSettings> mutate)
        {
            _inner.Update(mutate);
            _changed?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? Changed
        {
            add => _changed += value;
            remove => _changed -= value;
        }
    }

    [Fact]
    public void TheDefaultIsMedium()
    {
        Assert.Equal(LayerThumbnailSize.Medium, new InMemoryEditorSettingsStore().Current.LayerThumbnailSize);
    }

    [Fact]
    public void ASettingsFileWithoutTheMember_ReadsAsMedium()
    {
        var settings = JsonSerializer.Deserialize<EditorSettings>("{}")!;

        Assert.Equal(LayerThumbnailSize.Medium, settings.LayerThumbnailSize);
    }

    [Fact]
    public void TheSizeIsWrittenAndReadByName()
    {
        var settings = new InMemoryEditorSettingsStore().Current with { LayerThumbnailSize = LayerThumbnailSize.Large };

        string json = JsonSerializer.Serialize(settings);

        Assert.Contains("\"LayerThumbnailSize\":\"Large\"", json, StringComparison.Ordinal);
        Assert.Equal(
            LayerThumbnailSize.Large,
            JsonSerializer.Deserialize<EditorSettings>("""{"LayerThumbnailSize":"Large"}""")!.LayerThumbnailSize
        );
    }

    [Fact]
    public void AnUnknownName_DoesNotFailTheFile()
    {
        var settings = JsonSerializer.Deserialize<EditorSettings>("""{"LayerThumbnailSize":"Huge"}""")!;

        Assert.Equal(LayerThumbnailSize.Small, settings.LayerThumbnailSize);
    }

    [Fact]
    public async Task TheOpenDocumentsRows_FollowTheSetting()
    {
        await using var h = new EditorTestHost(settings =>
            settings.Update(s => s with { LayerThumbnailSize = LayerThumbnailSize.Small })
        );
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        Assert.Equal(EditorMetrics.LayerRowSmall, LayersPanelView.NodeHeightForTest(workspace.Panels.LayersHost));
        Assert.Equal(EditorMetrics.ThumbRenderSmall, workspace.LayersModelForTest!.ThumbnailMaxSize);

        h.Settings.Update(s => s with { LayerThumbnailSize = LayerThumbnailSize.Large });

        Assert.Equal(EditorMetrics.LayerRowLarge, LayersPanelView.NodeHeightForTest(workspace.Panels.LayersHost));
        Assert.Equal(EditorMetrics.ThumbRenderLarge, workspace.LayersModelForTest!.ThumbnailMaxSize);
    }

    [Fact]
    public async Task ADocumentOpenedUnderALargeSetting_StartsAtTheLargeSize()
    {
        await using var h = new EditorTestHost(settings =>
            settings.Update(s => s with { LayerThumbnailSize = LayerThumbnailSize.Large })
        );
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());

        Assert.Equal(EditorMetrics.LayerRowLarge, LayersPanelView.NodeHeightForTest(workspace.Panels.LayersHost));
        Assert.Equal(EditorMetrics.ThumbRenderLarge, workspace.LayersModelForTest!.ThumbnailMaxSize);
    }

    [Fact]
    public async Task PickingASizeFromTheLayersMenu_WritesTheSetting()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        await h.OpenAsync(MinimalHostTests.Fixture());
        var tree = workspace.Panels.LayersHost.Children.OfType<LayersTreeView>().Single();

        var menu = tree.NodeContextMenu!(tree.Nodes[0])!;
        menu.Items.Single(i => i.Text == "Small Thumbnails").Command!.Execute(null);

        Assert.Equal(LayerThumbnailSize.Small, h.Settings.Current.LayerThumbnailSize);
        Assert.Equal(EditorMetrics.LayerRowSmall, LayersPanelView.NodeHeightForTest(workspace.Panels.LayersHost));
    }

    [Fact]
    public async Task DisposingTheWorkspace_DetachesTheSettingsSubscriptionAndPostsNothingAfterwards()
    {
        var settings = new CountingSettingsStore();
        var posted = new List<Action>();
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();
        var host = new EditorHost
        {
            Settings = settings,
            ReportError = _ => { },
            ReportWarning = _ => { },
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => window,
            PerformLayout = () => { },
            FocusedControl = () => null,
            IsModalOpen = () => false,
            Post = posted.Add,
        };
        using var session = ImageEditorSession.Create(
            engine,
            host,
            new EditorSessionOptions
            {
                Clipboard = new ClipboardService(new FakeClipboardTransport(), new FakeClipboardPort()),
                Features = EditorFeatures.All & ~EditorFeatures.Develop,
            }
        );
        int before = settings.Subscribers;
        var workspace = new ImageEditorWorkspace(session, new FakeEditorDocuments());
        Assert.True(settings.Subscribers > before);
        posted.Clear();

        workspace.Dispose();

        Assert.Equal(before, settings.Subscribers);
        posted.Clear();
        settings.Update(s => s with { LayerThumbnailSize = LayerThumbnailSize.Large });
        Assert.Empty(posted);
    }

    [Fact]
    public async Task OnlyAChangedSize_IsPostedToTheUiThread()
    {
        var settings = new CountingSettingsStore();
        var posted = new List<Action>();
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();
        var host = new EditorHost
        {
            Settings = settings,
            ReportError = _ => { },
            ReportWarning = _ => { },
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => window,
            PerformLayout = () => { },
            FocusedControl = () => null,
            IsModalOpen = () => false,
            Post = posted.Add,
        };
        using var session = ImageEditorSession.Create(
            engine,
            host,
            new EditorSessionOptions
            {
                Clipboard = new ClipboardService(new FakeClipboardTransport(), new FakeClipboardPort()),
                Features = EditorFeatures.All & ~EditorFeatures.Develop,
            }
        );
        using var workspace = new ImageEditorWorkspace(session, new FakeEditorDocuments());
        posted.Clear();

        settings.Update(s => s with { ActiveLayout = "Other" });
        Assert.Empty(posted);

        settings.Update(s => s with { LayerThumbnailSize = LayerThumbnailSize.Large });
        int afterTheChange = posted.Count;
        Assert.True(afterTheChange > 0);

        settings.Update(s => s with { LayerThumbnailSize = LayerThumbnailSize.Large });
        Assert.Equal(afterTheChange, posted.Count);
    }

    [Fact]
    public async Task PostsLandingInEitherOrder_LeaveTheRowsAtTheCurrentSize()
    {
        var settings = new CountingSettingsStore();
        var posted = new ConcurrentQueue<Action>();
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
        );
        using var window = new Window();
        var host = new EditorHost
        {
            Settings = settings,
            ReportError = _ => { },
            ReportWarning = _ => { },
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => window,
            PerformLayout = () => { },
            FocusedControl = () => null,
            IsModalOpen = () => false,
            Post = posted.Enqueue,
        };
        using var session = ImageEditorSession.Create(
            engine,
            host,
            new EditorSessionOptions
            {
                Clipboard = new ClipboardService(new FakeClipboardTransport(), new FakeClipboardPort()),
                Features = EditorFeatures.All & ~EditorFeatures.Develop,
            }
        );
        var port = new EngineDocumentOpenPort(engine, action => action(), () => Task.FromResult(new CameraProfileStore([])));
        var opened = await port.OpenAsync(MinimalHostTests.Fixture(), null, TestContext.Current.CancellationToken);
        await using var document = new EditorDocument(
            opened.Surface,
            "source.png",
            MinimalHostTests.Fixture(),
            source: null,
            post: action => action()
        );
        var documents = new FakeEditorDocuments();
        using var workspace = new ImageEditorWorkspace(session, documents);
        documents.ActiveChanged += (_, _) => workspace.ActiveDocument = documents.Active;
        documents.Add(document);
        Drain(posted);
        Assert.Equal(EditorMetrics.LayerRowMedium, LayersPanelView.NodeHeightForTest(workspace.Panels.LayersHost));

        settings.Update(s => s with { LayerThumbnailSize = LayerThumbnailSize.Large });
        settings.Update(s => s with { LayerThumbnailSize = LayerThumbnailSize.Small });
        // What two writers on two threads can produce: their posts reach the UI thread in the opposite order.
        var landed = new List<Action>();
        while (posted.TryDequeue(out var post))
            landed.Add(post);
        landed.Reverse();
        foreach (var post in landed)
            post();
        Drain(posted);

        Assert.Equal(EditorMetrics.ThumbRenderSmall, workspace.LayersModelForTest!.ThumbnailMaxSize);
        Assert.Equal(EditorMetrics.LayerRowSmall, LayersPanelView.NodeHeightForTest(workspace.Panels.LayersHost));
    }

    private static void Drain(ConcurrentQueue<Action> posted)
    {
        for (int round = 0; !posted.IsEmpty; round++)
        {
            Assert.True(round < 100, "the posted work kept posting more");
            int count = posted.Count;
            for (int i = 0; i < count && posted.TryDequeue(out var action); i++)
                action();
        }
    }
}
