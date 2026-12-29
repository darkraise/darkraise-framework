namespace Darkraise.Win32UI.Theming;

/// <summary>
/// How a disabled <see cref="Darkraise.Win32UI.Controls.ButtonVariant.Primary"/> button looks. <see cref="Dimmed"/>
/// dims the accent fill as every other disabled control dims; <see cref="Neutral"/> paints <c>Surface2</c> with a
/// <c>BorderHover</c> outline and a <c>ForegroundMuted</c> label at full opacity, for an accent whose dimmed fill still
/// reads as an active button. Every other variant and control dims either way.
/// </summary>
public enum DisabledPrimaryLook
{
    Dimmed,
    Neutral,
}
