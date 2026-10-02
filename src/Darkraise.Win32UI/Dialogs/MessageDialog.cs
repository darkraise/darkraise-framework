namespace Darkraise.Win32UI.Dialogs;

using Darkraise.Dialogs;
using Darkraise.Win32UI.Controls;

/// <summary>
/// The blocking themed message box behind <see cref="ThemedDialogs"/> and <see cref="DialogService"/>:
/// a <see cref="WindowDialog"/> message preset, run through <see cref="DialogModalHost"/>.
/// </summary>
internal static class MessageDialog
{
    internal static SemanticVariant VariantFor(MessageIcon icon) =>
        icon switch
        {
            MessageIcon.Information => SemanticVariant.Info,
            MessageIcon.Warning => SemanticVariant.Warning,
            MessageIcon.Error => SemanticVariant.Destructive,
            _ => SemanticVariant.Default, // None and Question: WindowDialog has no question glyph
        };

    internal static WindowDialog Build(string message, string title, DialogButtons buttons, MessageIcon icon) =>
        new()
        {
            Title = title,
            Message = message,
            Buttons = buttons,
            Variant = VariantFor(icon),
        };

    /// <summary>Blocks until answered. Esc and the title-bar close return <see cref="DialogResult.Cancel"/>.</summary>
    internal static DialogResult Show(string message, string title, DialogButtons buttons, MessageIcon icon) =>
        DialogModalHost.Run(Build(message, title, buttons, icon), DialogModalHost.ActiveOwnerWindow());

    /// <summary>A confirmation's answer: only Yes counts, so Esc, the title-bar close and an owner-cascade
    /// destroy (<see cref="DialogResult.None"/>) all read as No.</summary>
    internal static bool IsYes(DialogResult result) => result == DialogResult.Yes;
}
