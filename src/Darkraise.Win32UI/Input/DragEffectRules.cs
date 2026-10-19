namespace Darkraise.Win32UI.Input;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;

/// <summary>How a drag picks one effect from what the source allows and the target accepts.</summary>
internal static class DragEffectRules
{
    /// <summary>
    /// Ctrl+Shift or Alt asks for <see cref="DragEffects.Link"/>, Ctrl for <see cref="DragEffects.Copy"/>, Shift for
    /// <see cref="DragEffects.Move"/>; the asked-for effect wins when <paramref name="candidates"/> holds it, and
    /// otherwise the first of Move, Copy, Link that it holds. None when it holds none.
    /// </summary>
    internal static DragEffects Resolve(DragEffects candidates, KeyModifiers modifiers)
    {
        if (candidates == DragEffects.None)
            return DragEffects.None;

        bool ctrl = modifiers.HasFlag(KeyModifiers.Ctrl);
        bool shift = modifiers.HasFlag(KeyModifiers.Shift);
        var asked =
            (ctrl && shift) || modifiers.HasFlag(KeyModifiers.Alt) ? DragEffects.Link
            : ctrl ? DragEffects.Copy
            : shift ? DragEffects.Move
            : DragEffects.None;
        if (asked != DragEffects.None && candidates.HasFlag(asked))
            return asked;

        foreach (var effect in (ReadOnlySpan<DragEffects>)[DragEffects.Move, DragEffects.Copy, DragEffects.Link])
        {
            if (candidates.HasFlag(effect))
                return effect;
        }
        return DragEffects.None;
    }

    /// <summary>The modifiers held right now, read through <see cref="InputState"/> so tests decide them.</summary>
    internal static KeyModifiers Current()
    {
        var modifiers = KeyModifiers.None;
        if (InputState.IsKeyDown(0x11)) // VK_CONTROL
            modifiers |= KeyModifiers.Ctrl;
        if (InputState.IsKeyDown(0x10)) // VK_SHIFT
            modifiers |= KeyModifiers.Shift;
        if (InputState.IsKeyDown(0x12)) // VK_MENU (Alt)
            modifiers |= KeyModifiers.Alt;
        return modifiers;
    }
}
