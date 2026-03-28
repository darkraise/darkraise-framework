namespace Darkraise.Win32UI.Application;

/// <summary>
/// Controls how the UI is rendered.
/// </summary>
public enum RendererType
{
    /// <summary>HWND-per-control with GDI+ double buffering (legacy, current behavior).</summary>
    Legacy,

    /// <summary>Visual tree with GDI+ back buffer (retained mode, CPU rendering).</summary>
    RetainedGdiPlus,

    /// <summary>Visual tree with Direct2D GPU rendering (retained mode, hardware accelerated).</summary>
    RetainedDirect2D,
}
