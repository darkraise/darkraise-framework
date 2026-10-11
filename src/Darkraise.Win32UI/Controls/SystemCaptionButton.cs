namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public enum SystemCaptionButtonKind
{
    Minimize,
    Maximize,
    Restore,
    Close,
}

/// <summary>
/// One of the three (min/max-restore/close) caption buttons that sit at the
/// right of a <see cref="WindowTitleBar"/>. Hit-testing and click routing for
/// these buttons is done in the non-client area by the owning
/// <see cref="Window"/>: <see cref="NcHovered"/> and <see cref="NcPressed"/>
/// are set by the window from <c>WM_NCMOUSEMOVE</c> / <c>WM_NCLBUTTONDOWN</c>
/// before the button repaints. The control itself never receives client-area
/// mouse events (<see cref="Control.IsHitTestVisible"/> is forced false).
/// </summary>
public sealed class SystemCaptionButton : Control
{
    public SystemCaptionButtonKind Kind { get; }

    public SystemCaptionButton(SystemCaptionButtonKind kind)
    {
        Kind = kind;
        IsHitTestVisible = false;
        UsesBoxModel = true;
    }

    private bool _ncHovered;
    private bool _ncPressed;
    private bool _windowActive = true;
    private bool _isMaximized;

    /// <summary>Hover state — set by the owning <see cref="Window"/> from <c>WM_NCMOUSEMOVE</c>.</summary>
    public bool NcHovered
    {
        get => _ncHovered;
        set
        {
            if (_ncHovered == value)
                return;
            _ncHovered = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>Press state — set by the owning <see cref="Window"/> from <c>WM_NCLBUTTONDOWN/UP</c>.</summary>
    public bool NcPressed
    {
        get => _ncPressed;
        set
        {
            if (_ncPressed == value)
                return;
            _ncPressed = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    private bool _ncEnabled = true;

    /// <summary>
    /// False renders the button disabled: no hover/press fills and the glyph dims to
    /// <see cref="Theming.ThemeTokens.DisabledOpacity"/> (WindowDialog busy: "close button
    /// disabled at 45%"). Visual-only — the NC click still routes, so the consumer must swallow
    /// the resulting <c>WM_CLOSE</c>/<c>WM_SYSCOMMAND</c> (WindowDialog gates <c>WM_CLOSE</c>).
    /// </summary>
    internal bool NcEnabled
    {
        get => _ncEnabled;
        set
        {
            if (_ncEnabled == value)
                return;
            _ncEnabled = value;
            Invalidate(); // the glyph dim is content-painted
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>Active state — true when the window has focus.</summary>
    internal bool WindowActive
    {
        get => _windowActive;
        set
        {
            if (_windowActive == value)
                return;
            _windowActive = value;
            Invalidate();
        }
    }

    /// <summary>
    /// Whether the parent window is currently maximized. Lets the Maximize
    /// button draw the "restore" glyph while the underlying
    /// <see cref="Kind"/> stays <see cref="SystemCaptionButtonKind.Maximize"/>.
    /// </summary>
    internal bool IsParentMaximized
    {
        get => _isMaximized;
        set
        {
            if (_isMaximized == value)
                return;
            _isMaximized = value;
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        var window = OwnerWindow ?? FindOwnerWindow();
        var chrome = window?.Chrome ?? new WindowChrome();
        var tokens = Tokens;
        Color? bg = null;
        if (!_ncEnabled)
        {
            // Disabled (§6): hover/press stay inert — no wash, glyph dim handled in paint.
        }
        else if (Kind == SystemCaptionButtonKind.Close)
        {
            if (_ncPressed)
                bg = chrome.ResolveClosePressedBackground(tokens);
            else if (_ncHovered)
                bg = chrome.ResolveCloseHoverBackground(tokens);
        }
        else
        {
            if (_ncPressed)
                bg = chrome.ResolveSystemButtonPressedBackground(tokens);
            else if (_ncHovered)
                bg = chrome.ResolveSystemButtonHoverBackground(tokens);
        }
        return new BoxStyle
        {
            Background = bg,
            BorderColor = null,
            BorderWidth = 0f,
            Radius = default(CornerRadius),
            ClipChildren = false,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var window = OwnerWindow ?? FindOwnerWindow();
        var chrome = window?.Chrome ?? new WindowChrome();
        var tokens = Tokens;

        Color fg;
        if (Kind == SystemCaptionButtonKind.Close && _ncHovered && _ncEnabled)
            fg = chrome.ResolveCloseHoverForeground(tokens);
        else
            fg = chrome.ResolveSystemButtonForeground(tokens, _windowActive);

        if (!_ncEnabled)
            fg = fg.WithAlpha((byte)(fg.A * ThemeTokens.DisabledOpacity)); // §6: 45% dim, no recolor

        DrawGlyph(ctx, contentArea, fg);
    }

    private void DrawGlyph(IDrawingContext ctx, Layout.Rectangle area, Color color)
    {
        // 10x10 DIP glyph centered in the cell. Strokes anchored at half-pixel
        // boundaries so the antialiaser doesn't smear the edges.
        const float glyphSize = 10f;
        const float thickness = 1f;
        float cx = area.X + area.Width / 2f;
        float cy = area.Y + area.Height / 2f;
        float gx = MathF.Floor(cx - glyphSize / 2f) + 0.5f;
        float gy = MathF.Floor(cy - glyphSize / 2f) + 0.5f;

        var effectiveKind = Kind;
        if (effectiveKind == SystemCaptionButtonKind.Maximize && _isMaximized)
            effectiveKind = SystemCaptionButtonKind.Restore;

        switch (effectiveKind)
        {
            case SystemCaptionButtonKind.Minimize:
                // Horizontal bar across the middle.
                float my = MathF.Floor(cy) + 0.5f;
                ctx.DrawLine(gx, my, gx + glyphSize, my, color, thickness);
                break;
            case SystemCaptionButtonKind.Maximize:
                ctx.DrawRectangle(gx, gy, glyphSize, glyphSize, color, thickness);
                break;
            case SystemCaptionButtonKind.Restore:
                // Two stacked outlined rectangles, offset by 2 px — the front
                // one is drawn over the back to mask its corner.
                float r = glyphSize - 2f;
                // back square (top-right)
                ctx.DrawLine(gx + 2, gy, gx + glyphSize, gy, color, thickness);
                ctx.DrawLine(gx + glyphSize, gy, gx + glyphSize, gy + r, color, thickness);
                ctx.DrawLine(gx + 2, gy, gx + 2, gy + 2, color, thickness);
                ctx.DrawLine(gx + glyphSize - 2, gy + r, gx + glyphSize, gy + r, color, thickness);
                // front square (bottom-left)
                ctx.DrawRectangle(gx, gy + 2, r, r, color, thickness);
                break;
            case SystemCaptionButtonKind.Close:
                ctx.DrawLine(gx, gy, gx + glyphSize, gy + glyphSize, color, thickness);
                ctx.DrawLine(gx + glyphSize, gy, gx, gy + glyphSize, color, thickness);
                break;
        }
    }

    /// <summary>
    /// Translate this button into the non-client hit code that
    /// <see cref="Window"/> returns from <c>WM_NCHITTEST</c>.
    /// </summary>
    internal int NcHitCode =>
        Kind switch
        {
            SystemCaptionButtonKind.Minimize => NativeConstants.HTMINBUTTON,
            SystemCaptionButtonKind.Maximize or SystemCaptionButtonKind.Restore => NativeConstants.HTMAXBUTTON,
            SystemCaptionButtonKind.Close => NativeConstants.HTCLOSE,
            _ => NativeConstants.HTCLIENT,
        };

    /// <summary>
    /// Re-resolve the chrome-driven box style without animating. Called when
    /// <see cref="WindowChrome"/> mutates so backgrounds repaint immediately.
    /// </summary>
    internal void RefreshChromeStyle()
    {
        InvalidateBoxStyle(animate: false);
        Invalidate();
    }
}
