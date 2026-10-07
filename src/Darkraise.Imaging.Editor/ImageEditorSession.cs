using System.ComponentModel;
using System.IO;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Canvas;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The editor's application-wide half (editor spec D-ED1, §10.2): the dispatcher every editor and host
/// command registers on, the operation tracker a host's progress cell reads, the status the host mirrors,
/// the tool colours and the Color panel's model, and the commands that act on the active document without
/// a canvas.
/// </summary>
public sealed class ImageEditorSession : IDisposable
{
    private readonly ImageCommandRegistrar _imageCommands;

    private ImageEditorSession(EngineRuntime engine, EditorHost host, EditorSessionOptions options)
    {
        Engine = engine;
        Host = host;
        Clipboard = options.Clipboard;
        DevelopPresets = options.DevelopPresets;

        // Loaded once, here, rather than by each workspace: a workspace built after a person changed an
        // option would otherwise reload the saved value over the live one (spec §3.3).
        ToolSelection.Load(host.Settings.Current.ToolOptions);

        // Hoisted above every engine call site that reports progress: opening, saving and exporting
        // join pasting and filling in the status bar's one progress cell (v0.32, B1). Each is begun
        // short, so it shows only when it runs past the tracker's reveal delay.
        Operations = new OperationTracker(TimeProvider.System);

        // Without an onError, CommandDispatcher.InvokeAsync catches a faulting handler and DISCARDS it
        // (the shortcut path throws the returned Task away), so a command that fails reports nothing at
        // all: the person presses the key and gets silence, which reads as "it worked". Refusals a
        // handler can predict are still reported by that handler, on the status bar; this is the
        // backstop for the ones it cannot, and it uses the same Error dialog as every other unexpected
        // failure in this window.
        Commands = new CommandDispatcher(
            (id, ex) => host.ReportError($"Couldn't finish {id}: {ex.Message}"),
            id => ReportUnavailable?.Invoke(id)
        );

        _imageCommands = new ImageCommandRegistrar(
            Commands,
            host.Documents,
            host.DialogHost,
            host.ReportError,
            message => host.Post(() => Status.Message = message)
        );
        _imageCommands.Attach();

        // FR-UI-17. The Color panel and the tools it feeds are kept in step in both directions: a
        // colour chosen in the panel is what the brush paints, and an eyedropper sample shows up in
        // the panel. ColorPanelViewModel.SyncFrom is silent by design — it never re-raises
        // ColorsChanged — so the tool-rail-to-panel direction alone cannot loop; the per-property
        // check below only guards against redundant round-trips on the other direction.
        ToolColors.PropertyChanged += OnToolColorsChanged;
        ColorModel.ColorsChanged += OnColorPanelColorsChanged;

        Commands.Register(
            CommandId.SwapColors,
            () =>
            {
                ColorModel.Swap();
                return Task.CompletedTask;
            }
        );
        Commands.Register(
            CommandId.ResetColors,
            () =>
            {
                ColorModel.ResetToDefaults();
                return Task.CompletedTask;
            }
        );
    }

    public static ImageEditorSession Create(EngineRuntime engine, EditorHost host, EditorSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(options);
        return new ImageEditorSession(engine, host, options);
    }

    public EngineRuntime Engine { get; }

    public EditorHost Host { get; }

    /// <summary>One dispatcher for the editor's commands and the host's (editor spec §9.2).</summary>
    public CommandDispatcher Commands { get; }

    public OperationTracker Operations { get; }

    public EditorStatus Status { get; } = new();

    public ToolColorState ToolColors { get; } = new();

    public ColorPanelViewModel ColorModel { get; } = new();

    /// <summary>The selected tool, its options and the selection mode, shared by every workspace (spec §3.3).</summary>
    public ToolSelection ToolSelection { get; } = new();

    public ClipboardService Clipboard { get; }

    public DevelopPresetStore DevelopPresets { get; }

    /// <summary>
    /// How a command that cannot run says why (v0.32, D75). Set by the workspace, which knows the reasons;
    /// until then a refusal says nothing.
    /// </summary>
    internal Action<CommandId>? ReportUnavailable { get; set; }

    /// <summary>
    /// The session's one workspace (editor spec §10.2), set by the workspace's constructor and never cleared:
    /// the workspace registers its commands on <see cref="Commands"/> for the session's lifetime, so a second
    /// workspace on the same session is refused even after the first is disposed.
    /// </summary>
    internal ImageEditorWorkspace? Workspace { get; set; }

    /// <summary>
    /// File ▸ Export As… over the active document. Builds a fresh ExportAsViewModel at the moment the command
    /// runs, never at construction — the active document can (and normally does) change between the two.
    /// initialColorMode/initialMetadata are seeded from the host's settings ONCE, when the view-model is
    /// built, per ExportAsViewModel's own remarks: seeding on every preference change instead would let an
    /// edit made on the Preferences ▸ Export page rewrite the choice on an export dialog a person already
    /// has open.
    /// </summary>
    public async Task ShowExportDialogAsync(CancellationToken ct = default)
    {
        if (Host.Documents.Active is not { } workspace)
            return;

        var surface = workspace.Surface;
        long canvasPixels = surface.CanvasSize.Width * (long)surface.CanvasSize.Height;
        var exportDefaults = Host.Settings.Current.ExportDefaults;
        var vm = new ExportAsViewModel(
            surface.Export,
            canvasPixels,
            initialColorMode: exportDefaults.ColorMode,
            initialMetadata: exportDefaults.Metadata,
            // A fresh store per dialog open, same as the view-model itself: ExportPresetStore's own
            // remarks say constructing one never touches the filesystem, so this costs nothing when
            // Export As is never opened, and Load()/Save() both go through the one export-presets.json
            // path the application name gives its default constructor argument, which is what makes a
            // saved preset survive an app restart.
            presetStore: new ExportPresetStore()
        );

        // The document's own base name, not ExportAsDialog's placeholder "export" (its own
        // DefaultFileName remarks) — exporting photo.jpg should suggest photo.png, not export.png.
        // The extension and filter both come from vm.SelectedOption at the moment the picker actually
        // opens, which tracks whatever format the person has chosen in the dialog by then, not the
        // format the dialog started with.
        string baseName = ExportBaseName(workspace);
        Task<string?> PickExportPath(string? _, CancellationToken pickCt) =>
            Host.PickExportPath(
                Path.ChangeExtension(baseName, vm.SelectedOption.Extension),
                ExportFilterFor(vm.SelectedOption),
                pickCt
            );

        await ExportAsDialog
            .ShowAsync(Host.DialogHost(), vm, PickExportPath, Host.ReportError, Operations, ct)
            .ConfigureAwait(true);
    }

    /// <summary>Persists the tool options and releases the image commands and the colour wiring. Safe to call twice.</summary>
    public void Dispose()
    {
        ToolSelection.Persist(Host.Settings);
        _imageCommands.Detach();
        ToolColors.PropertyChanged -= OnToolColorsChanged;
        ColorModel.ColorsChanged -= OnColorPanelColorsChanged;
    }

    // Compared PER PROPERTY, not as a joint pair: Foreground and Background below are written
    // as two separate statements, each raising its own PropertyChanged synchronously, so a
    // joint "both must already match" check would see the just-written property paired with
    // the other one still holding its pre-write value — a false mismatch that pushes that
    // stale value into the panel until the second write corrects it a moment later.
    private void OnToolColorsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ToolColorState.Foreground) && ColorModel.Foreground.Rgba == ToolColors.Foreground)
            return;
        if (e.PropertyName == nameof(ToolColorState.Background) && ColorModel.Background.Rgba == ToolColors.Background)
            return;
        ColorModel.SyncFrom(ToolColors.Foreground, ToolColors.Background);
    }

    private void OnColorPanelColorsChanged(ColorRgba foreground, ColorRgba background)
    {
        if (ToolColors.Foreground != foreground)
            ToolColors.Foreground = foreground;
        if (ToolColors.Background != background)
            ToolColors.Background = background;
    }

    /// <summary>
    /// The name Export As… suggests for <paramref name="workspace"/>, before the chosen format's
    /// extension is appended: the file name it was opened from, or its display title (already
    /// "Untitled-N" for a document with no path) when it has none.
    /// </summary>
    private static string ExportBaseName(EditorDocument workspace) =>
        Path.GetFileNameWithoutExtension(workspace.FilePath ?? workspace.DisplayTitle);

    /// <summary>
    /// The Export As… picker's filter, built from the format the person chose rather than reused from
    /// Save's own .dfp-only <c>SaveFilter</c> — Export reaches the flat formats, and a browser filtered to
    /// <c>*.dfp</c> would hide every one of them from view and mislabel the picker as a project save.
    /// </summary>
    private static string ExportFilterFor(ExportFormatOption option) =>
        $"{option.Label} (*{option.Extension})|*{option.Extension}";
}
