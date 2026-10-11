namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// The strip docked at the top of a <see cref="Window"/> that replaces the
/// native caption. Hosts an optional <see cref="Icon"/>, a <see cref="Title"/>
/// string, a free-form <see cref="Content"/> slot (filling the gap between
/// the title and the system buttons), and three managed system buttons
/// (minimize, maximize/restore, close).
/// </summary>
/// <remarks>
/// The title bar lives inside the window's client area but the surrounding
/// <see cref="Window"/> classifies it as the drag region via
/// <c>WM_NCHITTEST</c>: any point inside the bar reports <c>HTCAPTION</c>
/// unless a hit-test-visible child sits under the cursor, in which case the
/// child receives the click as a normal client-area mouse event. The three
/// system buttons are special-cased to report <c>HTMINBUTTON</c>,
/// <c>HTMAXBUTTON</c>, and <c>HTCLOSE</c> so the OS supplies tooltip and
/// Aero-snap behavior.
/// </remarks>
public class WindowTitleBar : ContainerControl
{
    private Control? _icon;
    private Control? _content;
    private string _title = "";
    private bool _titleVisible = true;
    private bool _showMinimize = true;
    private bool _showMaximize = true;
    private bool _showClose = true;
    private bool _windowActive = true;

    // The caption paints its own chrome fill — Surface2 active / Surface1 inactive
    // (WindowChrome.ResolveCaptionBackground). Declare the interactive-state level so hosted
    // controls resolve host-relative state steps that clear the caption in both states.
    protected internal override SurfaceLevel? ProvidedSurface => SurfaceLevel.Surface2;

    public WindowTitleBar()
    {
        UsesBoxModel = true;
        MinimizeButton = new SystemCaptionButton(SystemCaptionButtonKind.Minimize);
        MaximizeButton = new SystemCaptionButton(SystemCaptionButtonKind.Maximize);
        CloseButton = new SystemCaptionButton(SystemCaptionButtonKind.Close);
        Add(MinimizeButton);
        Add(MaximizeButton);
        Add(CloseButton);
    }

    /// <summary>Optional icon control rendered at the left edge. Replaces any prior icon.</summary>
    public Control? Icon
    {
        get => _icon;
        set
        {
            if (ReferenceEquals(_icon, value))
                return;
            if (_icon is not null)
                Remove(_icon);
            _icon = value;
            if (_icon is not null)
                Add(_icon);
            PerformLayout();
        }
    }

    /// <summary>Title text painted after the icon (when <see cref="TitleVisible"/> is true).</summary>
    public string Title
    {
        get => _title;
        set
        {
            if (_title == value)
                return;
            _title = value ?? "";
            Invalidate();
        }
    }

    /// <summary>When false the title text is omitted. Useful for icon-only or fully custom titlebars.</summary>
    public bool TitleVisible
    {
        get => _titleVisible;
        set
        {
            if (_titleVisible == value)
                return;
            _titleVisible = value;
            PerformLayout();
            Invalidate();
        }
    }

    /// <summary>
    /// Optional free-form content filling the space between the title and the
    /// system buttons. Typical use: menu strip, tab strip, breadcrumb, etc.
    /// </summary>
    public Control? Content
    {
        get => _content;
        set
        {
            if (ReferenceEquals(_content, value))
                return;
            if (_content is not null)
                Remove(_content);
            _content = value;
            if (_content is not null)
                Add(_content);
            PerformLayout();
        }
    }

    public SystemCaptionButton MinimizeButton { get; }
    public SystemCaptionButton MaximizeButton { get; }
    public SystemCaptionButton CloseButton { get; }

    /// <summary>Show/hide the minimize button. Default true.</summary>
    public bool ShowMinimize
    {
        get => _showMinimize;
        set
        {
            if (_showMinimize == value)
                return;
            _showMinimize = value;
            MinimizeButton.Visible = value;
            PerformLayout();
        }
    }

    /// <summary>Show/hide the maximize/restore button. Default true.</summary>
    public bool ShowMaximize
    {
        get => _showMaximize;
        set
        {
            if (_showMaximize == value)
                return;
            _showMaximize = value;
            MaximizeButton.Visible = value;
            PerformLayout();
        }
    }

    /// <summary>Show/hide the close button. Default true.</summary>
    public bool ShowClose
    {
        get => _showClose;
        set
        {
            if (_showClose == value)
                return;
            _showClose = value;
            CloseButton.Visible = value;
            PerformLayout();
        }
    }

    /// <summary>Hide every system button at once.</summary>
    public bool ShowSystemButtons
    {
        get => _showMinimize || _showMaximize || _showClose;
        set
        {
            ShowMinimize = value;
            ShowMaximize = value;
            ShowClose = value;
        }
    }

    /// <summary>
    /// Set by the owning <see cref="Window"/> from <c>WM_ACTIVATE</c>. Drives
    /// the active/inactive title and glyph colors.
    /// </summary>
    internal bool WindowActive
    {
        get => _windowActive;
        set
        {
            if (_windowActive == value)
                return;
            _windowActive = value;
            MinimizeButton.WindowActive = value;
            MaximizeButton.WindowActive = value;
            CloseButton.WindowActive = value;
            // The caption fill lives in the computed box style; the title text color is content paint.
            InvalidateBoxStyle(animate: false);
            Invalidate();
        }
    }

    internal void SetMaximizedState(bool isMaximized)
    {
        MinimizeButton.IsParentMaximized = isMaximized;
        MaximizeButton.IsParentMaximized = isMaximized;
        CloseButton.IsParentMaximized = isMaximized;
    }

    private WindowChrome ResolveChrome() => (OwnerWindow ?? FindOwnerWindow())?.Chrome ?? new WindowChrome();

    /// <summary>
    /// When the caption is painted in the accent color, the foreground that
    /// title-bar content (icons, etc.) should use to stay legible against the
    /// accent background; <c>null</c> on a normal surface caption, where content
    /// keeps its own colors. Consulted by <see cref="Icon"/> descendants.
    /// </summary>
    internal Color? AccentContentForeground() =>
        Tokens.AccentTitleBar ? ResolveChrome().ResolveCaptionForeground(Tokens, _windowActive) : null;

    protected override BoxStyle ComputeBoxStyle()
    {
        var chrome = ResolveChrome();
        return new BoxStyle
        {
            Background = chrome.ResolveCaptionBackground(Tokens, _windowActive),
            BorderColor = null,
            BorderWidth = 0f,
            Radius = default(CornerRadius),
            ClipChildren = false,
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        if (!TitleVisible || string.IsNullOrEmpty(_title))
            return;
        var chrome = ResolveChrome();
        var fg = chrome.ResolveCaptionForeground(Tokens, _windowActive);

        // Title starts after the icon's RIGHT edge (the icon itself is inset by SpacingMd) with a
        // comfortable gap; with no icon it falls back to the same left inset.
        float iconRight = _icon is null ? contentArea.X : contentArea.X + Tokens.SpacingMd + _icon.Width;
        float left = iconRight + Tokens.SpacingMd;
        float right = contentArea.Right - ReservedRightWidth();
        float width = MathF.Max(0, right - left - Tokens.SpacingSm);

        // Bold by intent, not a >= 600 threshold check — must stay equal to the weight this
        // draw call actually renders (measure and draw share one style flag), or the reserved
        // caption span clips the glyph tail.
        const int titleStyle = 1;
        ctx.DrawText(
            _title,
            Tokens.FontFamily,
            Tokens.FontSizeMd,
            titleStyle,
            fg,
            left,
            contentArea.Y,
            width,
            contentArea.Height,
            hAlign: 0,
            vAlign: 1,
            trim: true
        );
    }

    private float ReservedRightWidth()
    {
        int count = 0;
        if (_showMinimize)
            count++;
        if (_showMaximize)
            count++;
        if (_showClose)
            count++;
        var chrome = ResolveChrome();
        return count * chrome.SystemButtonWidth;
    }

    /// <summary>
    /// Suppress the base <see cref="ContainerControl.PerformLayout"/> that would
    /// fill every child to the full title-bar bounds. The titlebar manages all
    /// child placement explicitly inside <see cref="ArrangeOverride"/>.
    /// </summary>
    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;
        ArrangeChildren(new Layout.Rectangle(0, 0, Width, Height));
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // base.ArrangeOverride sets X/Y/W/H and then invokes PerformLayout —
        // which we've overridden above to call ArrangeChildren rather than the
        // default fill-all-children pass.
        base.ArrangeOverride(bounds);
    }

    private void ArrangeChildren(Layout.Rectangle bounds)
    {
        var chrome = ResolveChrome();
        int btnW = chrome.SystemButtonWidth;
        int h = bounds.Height;

        // System buttons stack from right to left in the order: Close, Maximize, Minimize.
        int rightEdge = bounds.Width;
        if (_showClose)
        {
            CloseButton.ArrangeOverride(new Layout.Rectangle(rightEdge - btnW, 0, btnW, h));
            rightEdge -= btnW;
        }
        if (_showMaximize)
        {
            MaximizeButton.ArrangeOverride(new Layout.Rectangle(rightEdge - btnW, 0, btnW, h));
            rightEdge -= btnW;
        }
        if (_showMinimize)
        {
            MinimizeButton.ArrangeOverride(new Layout.Rectangle(rightEdge - btnW, 0, btnW, h));
            rightEdge -= btnW;
        }

        // Icon on the left edge with a small inset.
        int leftEdge = 0;
        if (_icon is not null)
        {
            // Measure first so the icon gets a TIGHT box. Without this its Width is 0 on the first
            // layout and it balloons to the full title-bar height; since Icon centres its glyph, that
            // pushes the glyph far from the left edge. A measured box keeps the glyph at the inset.
            var desired = _icon.Measure(new Layout.Size(h, h));
            int iconW = desired.Width > 0 ? desired.Width : h;
            int iconH = desired.Height > 0 ? desired.Height : h;
            int iconY = (h - iconH) / 2;
            _icon.ArrangeOverride(new Layout.Rectangle(leftEdge + Tokens.SpacingMd, iconY, iconW, iconH));
            leftEdge += Tokens.SpacingMd + iconW;
        }

        // Title text is painted in OnPaintContent — its space is reserved here.
        if (TitleVisible && !string.IsNullOrEmpty(_title))
        {
            int titleW = (int)ThemeRenderer.MeasureText(_title, Tokens.FontSizeMd).Width;
            leftEdge += Tokens.SpacingMd + titleW + Tokens.SpacingMd;
        }

        // Free-form content fills the gap, but an explicitly-sized child keeps its size.
        if (_content is not null)
        {
            int contentX = leftEdge;
            int contentW = _content.HasExplicitWidth ? _content.Width : Math.Max(0, rightEdge - contentX);
            int contentH = _content.HasExplicitHeight ? _content.Height : h;
            _content.ArrangeOverride(new Layout.Rectangle(contentX, 0, contentW, contentH));
        }
    }

    /// <summary>
    /// Hit-test a screen-space cursor against the system buttons. Returns the
    /// matching <c>HTMINBUTTON</c>/<c>HTMAXBUTTON</c>/<c>HTCLOSE</c> code, or
    /// <c>HTNOWHERE</c> if no button is under the point.
    /// </summary>
    internal int HitTestSystemButton(int clientX, int clientY)
    {
        // The title bar lives at (0, 0, Width, Height) within the window's client area.
        if (clientY < 0 || clientY >= Height)
            return NativeConstants.HTNOWHERE;
        if (_showClose && HitsBounds(CloseButton, clientX, clientY))
            return NativeConstants.HTCLOSE;
        if (_showMaximize && HitsBounds(MaximizeButton, clientX, clientY))
            return NativeConstants.HTMAXBUTTON;
        if (_showMinimize && HitsBounds(MinimizeButton, clientX, clientY))
            return NativeConstants.HTMINBUTTON;
        return NativeConstants.HTNOWHERE;
    }

    private static bool HitsBounds(SystemCaptionButton btn, int x, int y) =>
        x >= btn.X && x < btn.X + btn.Width && y >= btn.Y && y < btn.Y + btn.Height;

    /// <summary>
    /// Return the button whose hit code matches <paramref name="ncHitCode"/>,
    /// or null when the code isn't one of the system-button codes.
    /// </summary>
    internal SystemCaptionButton? FindButtonByHitCode(int ncHitCode) =>
        ncHitCode switch
        {
            NativeConstants.HTMINBUTTON => MinimizeButton,
            NativeConstants.HTMAXBUTTON => MaximizeButton,
            NativeConstants.HTCLOSE => CloseButton,
            _ => null,
        };

    /// <summary>
    /// Clear every system button's NC hover state. Called by <see cref="Window"/>
    /// on <c>WM_NCMOUSELEAVE</c>.
    /// </summary>
    internal void ClearNcHover()
    {
        MinimizeButton.NcHovered = false;
        MaximizeButton.NcHovered = false;
        CloseButton.NcHovered = false;
    }

    /// <summary>
    /// Clear every system button's NC press state. Called when a press is
    /// cancelled (e.g. mouse moves off the button before release).
    /// </summary>
    internal void ClearNcPress()
    {
        MinimizeButton.NcPressed = false;
        MaximizeButton.NcPressed = false;
        CloseButton.NcPressed = false;
    }

    /// <summary>
    /// Mark the button matching <paramref name="ncHitCode"/> as hovered and
    /// clear hover on every other system button.
    /// </summary>
    internal void SetHoveredFromHitCode(int ncHitCode)
    {
        MinimizeButton.NcHovered = ncHitCode == NativeConstants.HTMINBUTTON;
        MaximizeButton.NcHovered = ncHitCode == NativeConstants.HTMAXBUTTON;
        CloseButton.NcHovered = ncHitCode == NativeConstants.HTCLOSE;
    }

    /// <summary>
    /// Re-resolve the chrome-driven box style without animating. Called by
    /// the owning <see cref="Window"/> after <see cref="WindowChrome"/>
    /// fields change so the caption strip and system buttons repaint.
    /// </summary>
    internal void InvalidateBoxStyleNow()
    {
        InvalidateBoxStyle(animate: false);
        MinimizeButton.RefreshChromeStyle();
        MaximizeButton.RefreshChromeStyle();
        CloseButton.RefreshChromeStyle();
    }
}
