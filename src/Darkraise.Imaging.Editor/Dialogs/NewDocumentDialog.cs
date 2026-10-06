namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// The New Document dialog (doc 12 §New Document dialog, FR-UI-10). Follows the split
/// <see cref="ExportAsDialog"/> and <see cref="ImageSizeDialog"/> established: this file is the part
/// that has nothing to do with a control tree, and <c>NewDocumentDialog.View.cs</c> builds the dialog
/// around it. Unlike those two, this dialog issues no command against an existing document — accepting
/// it only reports which fields the person entered, through <see cref="NewDocumentViewModel.CreateSpec"/>
/// — so there is no separate ApplyAsync/ExportAsync-shaped workflow method to hold here; what stays pure
/// and control-tree-free instead is the custom-background colour packing below.
/// </summary>
public static partial class NewDocumentDialog
{
    /// <summary>
    /// Packs an opaque custom background colour the way the engine packs a uniform fill: BGRA byte order
    /// regardless of depth (doc 01/03; see <c>ResizeCanvasCommand.PackBgraUniform</c>,
    /// Transforms/Commands/ResizeCanvasCommand.cs:425-434) — the low byte is blue, the high byte is
    /// alpha. Matching that layout exactly, rather than re-deriving it, is what keeps
    /// <see cref="Darkraise.Imaging.Documents.BackgroundFill.ColorBgra"/> meaning the same thing here as it
    /// does to <c>ColorMapping.ResolveFill</c>, which reads it as this same packed value.
    /// </summary>
    internal static uint ComposeBackgroundColor(byte r, byte g, byte b) =>
        b | ((uint)g << 8) | ((uint)r << 16) | (0xFFu << 24);

    /// <summary>The inverse of <see cref="ComposeBackgroundColor"/>, for rendering a stored custom
    /// colour back onto the hex field after a commit, a preset seed, or a rejected edit's revert.</summary>
    internal static Color DecomposeBackgroundColor(uint bgra) =>
        new((byte)(bgra >> 16), (byte)(bgra >> 8), (byte)bgra);
}
