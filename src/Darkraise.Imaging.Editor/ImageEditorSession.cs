using System.ComponentModel;
using Darkraise.Imaging;
using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The editor's application-wide half (editor spec D-ED1; spec §3.3, D-MA9): the operation tracker a host's
/// progress cell reads, the tool colours and the Color panel's model, the selected tool and its options, the
/// clipboard and the develop presets. Everything that acts on a document — commands, shortcuts, status and
/// the unavailable-command report — belongs to each <see cref="ImageEditorWorkspace"/>, so a session can hold
/// several.
/// </summary>
public sealed class ImageEditorSession : IDisposable
{
    private readonly List<ImageEditorWorkspace> _workspaces = [];
    private readonly DevelopPresetStore? _developPresets;

    private ImageEditorSession(EngineRuntime engine, EditorHost host, EditorSessionOptions options)
    {
        Engine = engine;
        Host = host;
        Clipboard = options.Clipboard;
        _developPresets = options.DevelopPresets;
        Features = options.Features;
        CommandTitles = options.CommandTitles;
        DrawOperationProgress = options.DrawOperationProgress;
        ToolSelection = new ToolSelection(options.Features);

        // Loaded once, here, rather than by each workspace: a workspace built after a person changed an
        // option would otherwise reload the saved value over the live one (spec §3.3).
        ToolSelection.Load(host.Settings.Current.ToolOptions);

        // Hoisted above every engine call site that reports progress: opening, saving and exporting
        // join pasting and filling in the status bar's one progress cell (v0.32, B1). Each is begun
        // short, so it shows only when it runs past the tracker's reveal delay.
        Operations = new OperationTracker(TimeProvider.System);

        // FR-UI-17. The Color panel and the tools it feeds are kept in step in both directions: a
        // colour chosen in the panel is what the brush paints, and an eyedropper sample shows up in
        // the panel. ColorPanelViewModel.SyncFrom is silent by design — it never re-raises
        // ColorsChanged — so the tool-rail-to-panel direction alone cannot loop; the per-property
        // check below only guards against redundant round-trips on the other direction.
        ToolColors.PropertyChanged += OnToolColorsChanged;
        ColorModel.ColorsChanged += OnColorPanelColorsChanged;
    }

    public static ImageEditorSession Create(EngineRuntime engine, EditorHost host, EditorSessionOptions options)
    {
        ArgumentNullException.ThrowIfNull(engine);
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(options);
        if ((options.Features & ~EditorFeatures.All) != EditorFeatures.None)
            throw new ArgumentException("EditorSessionOptions.Features has a bit outside EditorFeatures.All.", nameof(options));
        if (options.Features.HasFlag(EditorFeatures.Develop) && options.DevelopPresets is null)
            throw new ArgumentException(
                "EditorSessionOptions.DevelopPresets is required when Features has EditorFeatures.Develop (spec D-MA12).",
                nameof(options)
            );
        return new ImageEditorSession(engine, host, options);
    }

    public EngineRuntime Engine { get; }

    public EditorHost Host { get; }

    public OperationTracker Operations { get; }

    public ToolColorState ToolColors { get; } = new();

    public ColorPanelViewModel ColorModel { get; } = new();

    /// <summary>The selected tool, its options and the selection mode, shared by every workspace (spec §3.3).</summary>
    public ToolSelection ToolSelection { get; }

    public ClipboardService Clipboard { get; }

    /// <summary>What this session's workspaces offer beyond the baseline (<see cref="EditorSessionOptions.Features"/>).</summary>
    public EditorFeatures Features { get; }

    /// <summary>The host's titles for its own commands (<see cref="EditorSessionOptions.CommandTitles"/>).</summary>
    public Func<CommandId, string?>? CommandTitles { get; }

    /// <summary>Whether this session's workspaces draw long operations (<see cref="EditorSessionOptions.DrawOperationProgress"/>).</summary>
    public bool DrawOperationProgress { get; }

    /// <summary>The develop preset folder. Only a session that shows Develop has one.</summary>
    public DevelopPresetStore DevelopPresets =>
        _developPresets
        ?? throw new InvalidOperationException("This session does not show Develop, so it has no develop preset store.");

    /// <summary>The workspaces built over this session and not yet disposed, in construction order.</summary>
    internal IReadOnlyList<ImageEditorWorkspace> OpenWorkspaces => _workspaces;

    internal void Attach(ImageEditorWorkspace workspace) => _workspaces.Add(workspace);

    internal void Detach(ImageEditorWorkspace workspace) => _workspaces.Remove(workspace);

    /// <summary>
    /// Disposes every workspace still open, newest first, then persists the tool options and releases the colour
    /// wiring. Safe to call twice.
    /// </summary>
    public void Dispose()
    {
        for (int i = _workspaces.Count - 1; i >= 0; i--)
            _workspaces[i].Dispose();
        ToolSelection.Persist(Host.Settings);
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
}
