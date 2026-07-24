namespace Darkraise.Win32UI.Controls;

/// <summary>Track/stroke chrome treatment for a <see cref="ToggleSwitch"/>.</summary>
public enum ToggleSwitchVariant
{
    /// <summary>The track fill itself carries the ON state — Surface-sunken OFF, a solid Primary accent
    /// ON. The default; reproduces the pre-variant <see cref="ToggleSwitch"/> exactly.</summary>
    Filled,

    /// <summary>The track stays Surface-sunken at every state; ON instead reads through an accent stroke
    /// around the track plus an accent-filled thumb.</summary>
    Outlined,
}
