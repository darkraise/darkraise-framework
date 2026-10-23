using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Automation.Capture;

/// <summary>The capture overlay's colours, as GDI COLORREFs (<c>0x00BBGGRR</c>).</summary>
internal readonly record struct CapturePalette(uint Highlight, uint CardBackground, uint CardText, uint CardBorder)
{
    /// <summary>For an application that has not initialised the theme.</summary>
    internal static readonly CapturePalette Fallback = new(0x00D77800, 0x00202020, 0x00F0F0F0, 0x00505050);

    /// <summary>The theme's primary, overlay surface, foreground and border tokens; <see cref="Fallback"/> before <c>ThemeManager.Initialize</c>.</summary>
    internal static CapturePalette Current
    {
        get
        {
            ThemeTokens tokens;
            try
            {
                tokens = ThemeManager.Current;
            }
            catch (InvalidOperationException)
            {
                return Fallback;
            }
            return new CapturePalette(
                (uint)tokens.Primary.Base.ToColorRef(),
                (uint)tokens.SurfaceOverlay.ToColorRef(),
                (uint)tokens.Foreground.ToColorRef(),
                (uint)tokens.Border.ToColorRef()
            );
        }
    }
}
