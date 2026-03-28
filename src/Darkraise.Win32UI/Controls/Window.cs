namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Window : ContainerControl
{
    private const int CW_USEDEFAULT = unchecked((int)0x80000000);

    public string Title { get; set; } = "";
    public int MinWidth { get; set; }
    public int MinHeight { get; set; }

    protected override string GetWindowClassName() => "DarkraiseWindow";
    protected override string? GetWindowText() => Title;

    protected override uint GetWindowStyle() =>
        NativeConstants.WS_OVERLAPPEDWINDOW | NativeConstants.WS_CLIPCHILDREN | NativeConstants.WS_CLIPSIBLINGS;

    protected override uint GetWindowExStyle() => 0;

    public void Show()
    {
        if (Handle == IntPtr.Zero)
        {
            int x = X != 0 ? X : CW_USEDEFAULT;
            int y = Y != 0 ? Y : CW_USEDEFAULT;
            int w = Width != 0 ? Width : CW_USEDEFAULT;
            int h = Height != 0 ? Height : CW_USEDEFAULT;

            CreateHandleCore(IntPtr.Zero, x, y, w, h);
        }

        // Apply themed title bar
        ApplyWindowTheme();

        NativeMethods.ShowWindow(Handle, NativeConstants.SW_SHOWNORMAL);
        NativeMethods.UpdateWindow(Handle);

        // Ensure children are sized after the window is shown
        FillChildren();
    }

    /// <summary>
    /// Apply DWM attributes to match the current theme.
    /// Sets dark mode, caption color, border color, and text color.
    /// </summary>
    private void ApplyWindowTheme()
    {
        if (Handle == IntPtr.Zero) return;

        var isDark = ThemeManager.Theme == AppTheme.Dark;

        // Dark mode title bar
        int useDarkMode = isDark ? 1 : 0;
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref useDarkMode, sizeof(int));

        // Caption color: accent-tinted, blended with surface for theme-appropriate tone
        // Dark theme: darken the accent toward surface. Light theme: lighten toward white.
        var accent = Tokens.Primary.Base;
        var captionColor = isDark
            ? ColorToColorRef(BlendColors(accent, Tokens.Surface1, 0.35f))   // 35% accent + 65% surface
            : ColorToColorRef(BlendColors(accent, new Color(255, 255, 255), 0.30f)); // 30% accent + 70% white
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_CAPTION_COLOR,
            ref captionColor, sizeof(uint));

        // Border color: accent-tinted, subtler than caption
        var borderColor = isDark
            ? ColorToColorRef(BlendColors(accent, Tokens.Border, 0.25f))     // 25% accent + 75% border
            : ColorToColorRef(BlendColors(accent, new Color(220, 220, 220), 0.20f)); // 20% accent + 80% light gray
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_BORDER_COLOR,
            ref borderColor, sizeof(uint));

        // Title bar text: ensure readability against the tinted caption
        var textColor = ColorToColorRef(isDark ? Tokens.Foreground : new Color(30, 30, 30));
        NativeMethods.DwmSetWindowAttribute(Handle,
            NativeConstants.DWMWA_TEXT_COLOR,
            ref textColor, sizeof(uint));
    }

    private static uint ColorToColorRef(Color c) => (uint)(c.R | (c.G << 8) | (c.B << 16));

    /// <summary>
    /// Blend two colors: result = a * ratio + b * (1 - ratio)
    /// </summary>
    private static Color BlendColors(Color a, Color b, float ratio)
    {
        var inv = 1f - ratio;
        return new Color(
            (byte)Math.Clamp(a.R * ratio + b.R * inv, 0, 255),
            (byte)Math.Clamp(a.G * ratio + b.G * inv, 0, 255),
            (byte)Math.Clamp(a.B * ratio + b.B * inv, 0, 255));
    }

    protected internal override void OnThemeChanged()
    {
        ApplyWindowTheme();
        base.OnThemeChanged();
    }

    protected internal override void OnResize()
    {
        base.OnResize();
        if (Layout is null)
            FillChildren();
    }

    private void FillChildren()
    {
        if (Handle == IntPtr.Zero || Children.Count == 0) return;

        NativeMethods.GetClientRect(Handle, out var rect);
        var bounds = new Rectangle(0, 0, rect.Width, rect.Height);

        foreach (var child in Children)
            child.ArrangeOverride(bounds);
    }

    /// <summary>
    /// Called by visual nodes when they need repainting.
    /// Invalidates the Window's HWND, triggering a full visual tree repaint.
    /// </summary>
    internal void InvalidateVisual()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.InvalidateRect(Handle, IntPtr.Zero, false);
    }

    public void Close()
    {
        if (Handle != IntPtr.Zero)
            NativeMethods.PostMessage(Handle, NativeConstants.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
    }

    protected internal override void OnPaint(PaintEventArgs e)
    {
        e.Context.FillRectangle(0, 0, e.ClipBounds.Width, e.ClipBounds.Height, Tokens.Background);
    }

    internal override IntPtr HandleMessage(uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == NativeConstants.WM_CLOSE)
        {
            DestroyHandle();
            return IntPtr.Zero;
        }

        if (msg == NativeConstants.WM_DESTROY)
        {
            NativeMethods.PostQuitMessage(0);
            return IntPtr.Zero;
        }

        return base.HandleMessage(msg, wParam, lParam);
    }
}
