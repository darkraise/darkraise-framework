using Darkraise.Imaging.Develop;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;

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

    /// <summary>A line for the host's diagnostics log, such as every refused command (spec §3.1). Null writes nothing.</summary>
    public Action<string>? Log { get; init; }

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

    /// <summary>
    /// A host over a Win32UI window: errors and warnings open themed dialogs, Export As asks through the
    /// framework's save dialog, and layout, focus, the modal test and the marshaller are the window's own. A
    /// host that wants one member to differ replaces it with a <c>with</c> expression.
    /// </summary>
    public static EditorHost ForWindow(Window window, IEditorSettingsStore settings)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(settings);
        return new EditorHost
        {
            Settings = settings,
            ReportError = message => ThemedDialogs.Error(message),
            ReportWarning = message => ThemedDialogs.Warning(message),
            PickExportPath = (suggestedName, filter, ct) =>
                FileDialogs.SaveFileAsync(window, filter, initialDir: null, defaultName: suggestedName, cancellationToken: ct),
            DialogHost = () => window,
            PerformLayout = window.PerformLayout,
            FocusedControl = () => window.FocusedControl,
            IsModalOpen = () => window.Children.OfType<ModalDialog>().Any(d => d.IsOpen),
            Post = MessageLoop.BeginInvoke,
        };
    }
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

    /// <summary>
    /// Titles for the commands the host registers itself (File, Help and diagnostics ids), so the command search can
    /// list them (spec §8.1). A command the host leaves untitled (null) is not listed; the editor's own commands take
    /// their titles from its menus.
    /// </summary>
    public Func<CommandId, string?>? CommandTitles { get; init; }

    /// <summary>
    /// Whether the editor draws long operations itself — the line along the canvas top, the capsule with Cancel and
    /// the status line's bar (spec §7.5). A host that draws its own progress from <see cref="ImageEditorSession.Operations"/>
    /// sets this false.
    /// </summary>
    public bool DrawOperationProgress { get; init; } = true;
}
