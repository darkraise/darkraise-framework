namespace Darkraise.Win32UI.Controls;

/// <summary>What a <see cref="HotkeyInput"/> accepts.</summary>
public enum HotkeyInputMode
{
    /// <summary>Any single chord, bare keys included.</summary>
    Default,

    /// <summary>A single chord that holds Ctrl or Alt, for global shortcuts that must not collide with typing.</summary>
    ChordRequired,

    /// <summary>One chord, or two chords pressed in turn (Ctrl+K Ctrl+S).</summary>
    Sequence,
}
