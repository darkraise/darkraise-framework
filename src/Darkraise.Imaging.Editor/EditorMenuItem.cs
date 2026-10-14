using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;

namespace Darkraise.Imaging.Editor;

/// <summary>
/// One menu row as the editor describes it (spec §3.5): a headless mirror of
/// <see cref="Darkraise.Win32UI.Controls.MenuItem"/>, property for property, which
/// <see cref="EditorMenus.Project"/> turns into the control. <see cref="IsChecked"/> renders as the check icon.
/// </summary>
public sealed record EditorMenuItem(
    string Text,
    CommandId? Command,
    string? ShortcutText,
    bool IsEnabled,
    bool IsChecked,
    bool IsSeparator,
    ImmutableArray<EditorMenuItem> Children
)
{
    public static EditorMenuItem Separator() => new("", null, null, true, false, true, []);

    public bool HasChildren => !Children.IsDefaultOrEmpty;
}

/// <summary>
/// What <see cref="EditorMenus.Build(EditorMenuSource)"/> reads: availability from <see cref="Commands"/>, the
/// chord text a host shows, the features that decide which rows exist, and checked state and live labels (both
/// optional, so a test can build a menu without a workspace).
/// </summary>
public sealed record EditorMenuSource(
    CommandDispatcher Commands,
    Func<CommandId, string?> ShortcutText,
    EditorFeatures Features,
    Func<CommandId, bool>? IsChecked = null,
    Func<CommandId, string?>? CommandLabel = null
);
