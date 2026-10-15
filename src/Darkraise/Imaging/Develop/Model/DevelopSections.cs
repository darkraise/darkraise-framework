namespace Darkraise.Imaging.Develop;

/// <summary>
/// The develop sections a person can switch off with a section's power switch (spec §7.2). A section
/// that is off keeps its values and renders as identity, so switching it back on restores the look.
/// <para>On the wire as names (the develop context writes enums as strings), so a member may be added
/// but never renamed.</para>
/// </summary>
[Flags]
public enum DevelopSections
{
    None = 0,
    WhiteBalance = 1,
    Tone = 2,
    Presence = 4,
    ToneCurve = 8,
    Hsl = 16,
    Detail = 32,
    Effects = 64,
}
