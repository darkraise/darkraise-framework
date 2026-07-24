namespace Darkraise.Win32UI.Controls;

public enum SegmentedVariant
{
    /// <summary>Surface1 track background, Primary accent selected fill.</summary>
    Filled,

    /// <summary>Transparent track, border outline, subtle selected fill with accent text.</summary>
    Outlined,

    /// <summary>Surface1 track, an accent-filled floating selected chip, and muted unselected labels.</summary>
    Elevated,

    /// <summary>
    /// Elevated's floating chip, but Surface2-filled with a Primary.Base stroke instead of an
    /// accent-filled chip; the selected label uses Primary.Base instead of Primary.Foreground.
    /// </summary>
    ElevatedOutline,
}
