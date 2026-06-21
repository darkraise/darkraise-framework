namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Shared variant → (accent colour, icon) mapping for the floating notification surfaces
/// (<see cref="Toast"/> and <see cref="NotificationBanner"/>), so both read identically.
/// </summary>
internal static class NotificationVisuals
{
    public static (Color Accent, IconKind Icon) Resolve(SemanticVariant variant, ThemeTokens tokens) =>
        variant switch
        {
            SemanticVariant.Success => (tokens.Success.Base, IconKind.CircleCheck),
            SemanticVariant.Warning => (tokens.Warning.Base, IconKind.TriangleAlert),
            SemanticVariant.Destructive => (tokens.Destructive.Base, IconKind.CircleX),
            SemanticVariant.Info => (tokens.Info.Base, IconKind.Info),
            SemanticVariant.Accent => (tokens.Primary.Base, IconKind.Sparkles),
            _ => (tokens.Primary.Base, IconKind.Bell),
        };
}
