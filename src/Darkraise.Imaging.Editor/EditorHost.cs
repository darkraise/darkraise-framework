using Darkraise.Imaging.Develop;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// What an application gives the editor (editor spec §3.2, §10.3): its settings, how to report, where dialogs
/// open, and the window services the editor's keys and layout need; each workspace takes its documents itself
/// (spec D-MA9). Every member is required, so a host cannot forget one and inherit a silent default.
/// </summary>
public sealed record EditorHost
{
    public required IEditorSettingsStore Settings { get; init; }

    /// <summary>A failure the person must read.</summary>
    public required Action<string> ReportError { get; init; }

    /// <summary>An operation that succeeded with something to say about it (doc 00's warnings-not-errors).</summary>
    public required Action<string> ReportWarning { get; init; }

    /// <summary>
    /// Export As's save picker, given the suggested file name and the chosen format's filter. Null cancels.
    /// </summary>
    public required Func<string?, string, CancellationToken, Task<string?>> PickExportPath { get; init; }

    /// <summary>The container the editor's dialogs open over.</summary>
    public required Func<ContainerControl> DialogHost { get; init; }

    /// <summary>Re-arranges the window the workspace's parts are docked in, after one changed size or visibility.</summary>
    public required Action PerformLayout { get; init; }

    /// <summary>The control with keyboard focus, which decides whether a bare-letter chord is typing.</summary>
    public required Func<Control?> FocusedControl { get; init; }

    /// <summary>Whether a modal dialog is open, so a refused chord pressed over one says nothing (D75).</summary>
    public required Func<bool> IsModalOpen { get; init; }

    /// <summary>The UI-thread marshaller.</summary>
    public required Action<Action> Post { get; init; }
}

/// <summary>Services the host owns and the session uses (editor spec §10.4).</summary>
public sealed record EditorSessionOptions
{
    /// <summary>Cut, Copy and Paste, over the host's clipboard owner window.</summary>
    public required ClipboardService Clipboard { get; init; }

    /// <summary>
    /// The develop preset folder, already seeded by the host. Required when <see cref="Features"/> has
    /// <see cref="EditorFeatures.Develop"/> (spec D-MA12); any other host leaves it null.
    /// </summary>
    public DevelopPresetStore? DevelopPresets { get; init; }

    /// <summary>
    /// What the editor offers beyond its baseline: one flag per tool, panel and capability. Nothing is on unless
    /// the host asks for it, and the value is fixed for the session's lifetime.
    /// </summary>
    public EditorFeatures Features { get; init; } = EditorFeatures.None;
}
