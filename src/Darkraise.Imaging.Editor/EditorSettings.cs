using System.Collections.Immutable;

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
);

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
