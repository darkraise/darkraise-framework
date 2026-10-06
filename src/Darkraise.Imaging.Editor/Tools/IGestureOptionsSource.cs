namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// A modal gesture that owns the options strip for as long as it runs, overriding whatever the rail has
/// selected. Free Transform is entered with a chord rather than picked from the rail, so
/// <see cref="ToolManager.Active"/> can never be it and <see cref="ToolManager.ActiveChanged"/> never
/// fires for it — without this the options bar has no way to learn a gesture started at all.
///
/// <para>
/// <see cref="Options"/> is null whenever nothing is live, and <see cref="OptionsChanged"/> is raised on
/// every transition in either direction. Putting the notification on the gesture rather than on the
/// shell's own entry point is deliberate: the gesture also ends from Escape, from Enter and from a
/// document switch, and a caller-driven refresh would have to be remembered at all four.
/// </para>
/// </summary>
public interface IGestureOptionsSource
{
    ToolOptionsViewModel? Options { get; }

    event EventHandler? OptionsChanged;
}
