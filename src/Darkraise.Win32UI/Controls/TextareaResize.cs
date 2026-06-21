namespace Darkraise.Win32UI.Controls;

/// <summary>How (or whether) the user can drag-resize a <see cref="Textarea"/>.</summary>
public enum TextareaResize
{
    /// <summary>No resize grip; the height is fixed by <c>Rows</c>/<c>Height</c>.</summary>
    None,

    /// <summary>A bottom-right grip lets the user drag the height vertically.</summary>
    Vertical,
}
