using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Darkraise.Imaging.Editor.Panels;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// The settings the editor reads and writes (editor spec §9.7): a projection of members a host already
/// persists, so a host's settings file gains no object of its own.
/// </summary>
public sealed record EditorSettings(
    ToolOptionsSettings ToolOptions,
    ViewSettings View,
    PanelLayoutSettings PanelLayout,
    ExportDefaultsSettings ExportDefaults,
    ImmutableDictionary<string, string?> Shortcuts
)
{
    private readonly ImmutableDictionary<string, SavedLayout> _layouts = ImmutableDictionary<string, SavedLayout>.Empty;
    private readonly string _activeLayout = LayoutLibrary.Painting;

    /// <summary>
    /// Spec §5.4: the saved panel layouts by name — the person's own, and any built-in they changed. Init members rather
    /// than constructor parameters, so the positional constructor a host calls is unchanged; a file without them loads
    /// with none, and a null from a hand-edited file reads as none too.
    /// </summary>
    public ImmutableDictionary<string, SavedLayout> Layouts
    {
        get => _layouts;
        init =>
            _layouts =
                value is null ? ImmutableDictionary<string, SavedLayout>.Empty
                : value.Values.Any(layout => layout is null)
                    ? value.RemoveRange(value.Where(p => p.Value is null).Select(p => p.Key))
                : value;
    }

    /// <summary>The layout the column follows (spec §5.4). Painting, the default column, when the file names none.</summary>
    public string ActiveLayout
    {
        get => _activeLayout;
        init => _activeLayout = string.IsNullOrWhiteSpace(value) ? LayoutLibrary.Painting : value;
    }

    /// <summary>
    /// The Layers panel's row and thumbnail size (spec §6.3). Medium unless chosen; an unknown name in a hand-edited
    /// file reads as the first size instead of failing the file.
    /// </summary>
    [JsonConverter(typeof(LenientEnumConverter<LayerThumbnailSize>))]
    public LayerThumbnailSize LayerThumbnailSize { get; init; } = LayerThumbnailSize.Medium;

    /// <summary>
    /// Whether the context bar floats under a selection (spec §7.6). On by default; a settings file written before
    /// the member existed omits it and reads as on.
    /// </summary>
    public bool ShowContextBar { get; init; } = true;

    /// <summary>How many entries <see cref="RecentCommands"/> keeps.</summary>
    public const int MaxRecentCommands = 10;

    private readonly ImmutableArray<string> _recentCommands = ImmutableArray<string>.Empty;

    /// <summary>
    /// The command search's last run entries, newest first, at most <see cref="MaxRecentCommands"/> (spec §8.1): a
    /// command's id name, or a tool's or an adjustment preset's key. A file without the member reads as empty, as
    /// do a null from a hand-edited file and a default array assigned in code; a longer saved list is cut to the
    /// first ten on load.
    /// </summary>
    [JsonConverter(typeof(NullAsEmptyArrayConverter<string>))]
    public ImmutableArray<string> RecentCommands
    {
        get => _recentCommands;
        init =>
            _recentCommands =
                value.IsDefault ? ImmutableArray<string>.Empty
                : value.Length > MaxRecentCommands ? value.Slice(0, MaxRecentCommands)
                : value;
    }
}

/// <summary>Where the editor's settings live. The host owns the file; the editor only projects into it.</summary>
public interface IEditorSettingsStore
{
    EditorSettings Current { get; }

    void Update(Func<EditorSettings, EditorSettings> mutate);

    /// <summary>
    /// Raised after any write to the host's settings, the editor's members or not, on the thread that wrote.
    /// A handler compares what it applied last against <see cref="Current"/> and marshals to the UI thread
    /// itself.
    /// </summary>
    event EventHandler? Changed;
}

/// <summary>
/// An <see cref="IEditorSettingsStore"/> held in memory, starting from every default: for a host with no
/// settings file of its own, and for tests.
/// </summary>
public sealed class InMemoryEditorSettingsStore : IEditorSettingsStore
{
    public EditorSettings Current { get; private set; } =
        new(
            new ToolOptionsSettings(),
            new ViewSettings(),
            new PanelLayoutSettings(),
            new ExportDefaultsSettings(),
            ImmutableDictionary<string, string?>.Empty
        );

    public event EventHandler? Changed;

    public void Update(Func<EditorSettings, EditorSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);
        Current = mutate(Current);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
