using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Formats.Dcp;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>
/// An editor session over test doubles alone — no shell, no composition, no realized window — the shape a
/// second application's host takes (editor spec §5.2). Nothing here may name a darkfoto shell type.
/// </summary>
internal sealed class EditorTestHost : IAsyncDisposable
{
    private readonly DirectoryInfo _dir;

    public EditorTestHost(
        Action<InMemoryEditorSettingsStore>? seedSettings = null,
        EditorFeatures features = EditorFeatures.All,
        bool drawOperationProgress = true,
        global::Darkraise.Imaging.Codecs.CodecRegistry? codecs = null
    )
    {
        if (SynchronizationContext.Current is not EditorUiContext { IsOnUiThread: true } ui)
        {
            throw new InvalidOperationException(
                "EditorTestHost must be built inside an [EditorFact] or [EditorTheory] test body. A test class "
                    + "constructor, field initializer, fixture or IAsyncLifetime runs off the test's UI thread."
            );
        }

        Ui = ui;
        _dir = Directory.CreateTempSubdirectory("darkraise-imaging-editor-host-");
        Window = new Window();
        seedSettings?.Invoke(Settings);
        Engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 2,
                Gpu = GpuMode.Off,
                Codecs = codecs,
            }
        );
        var host = new EditorHost
        {
            Settings = Settings,
            ReportError = Errors.Add,
            ReportWarning = Warnings.Add,
            PickExportPath = (_, _, _) => Task.FromResult<string?>(null),
            DialogHost = () => Window,
            PerformLayout = () => { },
            FocusedControl = () => Focused,
            IsModalOpen = () => ModalOpen,
            Post = Ui.PostOrRun,
            Log = Logs.Add,
        };
        Session = ImageEditorSession.Create(
            Engine,
            host,
            new EditorSessionOptions
            {
                Clipboard = new ClipboardService(ClipboardTransport, ClipboardPort),
                DevelopPresets = features.HasFlag(EditorFeatures.Develop)
                    ? new DevelopPresetStore(Path.Combine(_dir.FullName, "Presets", "Develop"))
                    : null,
                Features = features,
                DrawOperationProgress = drawOperationProgress,
            }
        );
    }

    public EngineRuntime Engine { get; }

    internal EditorUiContext Ui { get; }

    public Window Window { get; }

    public FakeEditorDocuments Documents { get; } = new();

    public InMemoryEditorSettingsStore Settings { get; } = new();

    public FakeClipboardTransport ClipboardTransport { get; } = new();

    public FakeClipboardPort ClipboardPort { get; } = new();

    public List<string> Errors { get; } = [];

    public List<string> Warnings { get; } = [];

    public List<string> Logs { get; } = [];

    /// <summary>What the host reports as focused; a test sets a TextBox here to type.</summary>
    public Control? Focused { get; set; }

    public bool ModalOpen { get; set; }

    public ImageEditorSession Session { get; }

    public ImageEditorWorkspace? Workspace { get; private set; }

    /// <summary>Every workspace <see cref="AddWorkspace"/> built, in order; all are disposed with the host.</summary>
    public List<ImageEditorWorkspace> Workspaces { get; } = [];

    /// <summary>
    /// Adds a workspace over <paramref name="documents"/> (the host's own list when null) and follows that
    /// list's active document into it, as a host does (editor spec §10.5, spec D-MA9). The canvas is fixed at 800 by
    /// 600 unless <paramref name="sizeCanvas"/> is false, which leaves it to take the size a layout pass gives it.
    /// </summary>
    public ImageEditorWorkspace AddWorkspace(IEditorDocuments? documents = null, bool sizeCanvas = true)
    {
        var registry = documents ?? Documents;
        var workspace = new ImageEditorWorkspace(Session, registry);
        if (sizeCanvas)
        {
            workspace.Canvas.Width = 800;
            workspace.Canvas.Height = 600;
        }
        // Analysis requested on the UI thread runs inline, as the host's posts do, instead of on a real analysis worker.
        workspace.Canvas.AnalyseOnForTest = Ui.PostOrRun;
        registry.ActiveChanged += (_, _) => workspace.ActiveDocument = registry.Active;
        Workspace = workspace;
        Workspaces.Add(workspace);
        return workspace;
    }

    private readonly List<EditorDocument> _opened = [];

    public string TempPath => _dir.FullName;

    /// <summary>
    /// Opens <paramref name="path"/> through the engine's own open port and makes it the active document.
    /// The camera-profile scan is the empty one, as a host with no raw files would have. It joins <paramref name="into"/>, or the host's own list when null.
    /// </summary>
    public async Task<EditorDocument> OpenAsync(string path, FakeEditorDocuments? into = null)
    {
        var port = new EngineDocumentOpenPort(Engine, Ui.PostOrRun, () => Task.FromResult(new CameraProfileStore([])));
        var opened = await port.OpenAsync(path, null, TestContext.Current.CancellationToken);
        var document = new EditorDocument(opened.Surface, Path.GetFileName(path), path, source: null, post: Ui.PostOrRun);
        _opened.Add(document);
        (into ?? Documents).Add(document);
        return document;
    }

    public async ValueTask DisposeAsync()
    {
        Documents.SetActive(null);
        foreach (var workspace in Workspaces)
            workspace.Dispose();
        Session.Dispose();
        foreach (var document in _opened)
            await document.DisposeAsync();
        await Engine.DisposeAsync();
        Window.Dispose();
        try
        {
            _dir.Delete(recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
