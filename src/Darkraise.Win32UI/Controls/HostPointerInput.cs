namespace Darkraise.Win32UI.Controls;

/// <summary>What the pointer did over a field: <see cref="TextBox.HostPointer"/>.</summary>
internal enum HostPointerKind
{
    Move,
    Down,
    Up,
    Leave,

    /// <summary>The press ended without a release: something took the mouse capture.</summary>
    Cancel,
}

/// <summary>The pointer over a field, in the field's coordinates.</summary>
internal readonly record struct HostPointerInput(
    HostPointerKind Kind,
    MouseButton Button = MouseButton.Left,
    int X = 0,
    int Y = 0
);
