namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The shared visual for floating notifications — a rounded raised card with a variant icon,
/// a built-in title/message body OR arbitrary rich <see cref="Content"/>, and an
/// optional close button. Hosted by both <see cref="Toast"/> (window-scoped) and
/// <see cref="NotificationBanner"/> (screen-scoped); it owns the look so the two read identically.
/// </summary>
public class NotificationCard : ContainerControl
{
    public const int DefaultWidth = 360;
    private const int PadV = 14;
    private const int CloseSize = 24;
    private const int CloseGlyph = 11;
    private const int CloseInset = 8;
    private const int IconSize = 18;
    private const int MinCardHeight = 56;

    private SemanticVariant _variant = SemanticVariant.Default;
    private bool _variantBorder;
    private bool _suppressBorder;
    private string _title = "";
    private string _message = "";
    private Control? _content;
    private bool _closeHover;

    public NotificationCard()
    {
        UsesBoxModel = true;
        Width = DefaultWidth;
    }

    public SemanticVariant Variant
    {
        get => _variant;
        set
        {
            _variant = value;
            if (_variantBorder)
                InvalidateBoxStyle(animate: false); // the border colour follows the variant
            Invalidate();
        }
    }

    /// <summary>
    /// When true, the card's outer border is painted in the <see cref="Variant"/> colour
    /// (matching the variant icon) instead of the neutral surface border. Opt-in per message.
    /// </summary>
    public bool VariantBorder
    {
        get => _variantBorder;
        set
        {
            if (_variantBorder == value)
                return;
            _variantBorder = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>
    /// When true, the card paints no border of its own — a host that supplies its own panel edge sets
    /// this. The <see cref="NotificationBanner"/> uses it because its popup window is sized exactly to
    /// the card, so a self-painted edge border would be clipped; the banner draws the real border on the
    /// window frame via DWM instead. The window-scoped <see cref="Toast"/> leaves it off and the card's
    /// own box-model border is the real panel edge.
    /// </summary>
    internal bool SuppressBorder
    {
        get => _suppressBorder;
        set
        {
            if (_suppressBorder == value)
                return;
            _suppressBorder = value;
            InvalidateBoxStyle(animate: false);
        }
    }

    /// <summary>Optional bold heading shown above <see cref="Message"/> (ignored when <see cref="Content"/> is set).</summary>
    public string Title
    {
        get => _title;
        set
        {
            _title = value ?? "";
            RequestHostLayout();
        }
    }

    /// <summary>Body text (ignored when <see cref="Content"/> is set).</summary>
    public string Message
    {
        get => _message;
        set
        {
            _message = value ?? "";
            RequestHostLayout();
        }
    }

    /// <summary>Rich content — when set, replaces the built-in title/message body entirely.</summary>
    public Control? Content
    {
        get => _content;
        set
        {
            if (ReferenceEquals(_content, value))
                return;
            if (_content is { } old)
            {
                _content = null;
                Remove(old);
            }
            _content = value;
            if (value is not null)
                Add(value);
            RequestHostLayout();
        }
    }

    public bool ShowClose { get; set; } = true;

    /// <summary>Raised when the close button is clicked (the host begins its leave animation).</summary>
    public event Action? CloseRequested;

    /// <summary>Bubbles pointer enter/leave to the host — the hover source for <see cref="Toast"/>'s
    /// Sonner deck (expand on hover, pause dwell clocks). The card is the only reliably hit-testable
    /// surface of a toast (the toast node itself is hit-invisible), so hover originates here.</summary>
    internal event Action<bool>? HoverChanged;

    /// <summary>
    /// Apply the persistence guard: a persistent notification (non-positive duration) must stay
    /// closable to avoid becoming stuck and un-dismissable. If duration ≤ 0, force ShowClose on
    /// regardless of the caller's intent. Called by both Toast.ShowCore and NotificationBanner.ShowCore.
    /// </summary>
    internal void ApplyPersistenceGuard(TimeSpan duration)
    {
        if (duration <= TimeSpan.Zero)
            ShowClose = true;
    }

    private int RightInset => ShowClose ? CloseSize + CloseInset + 4 : 12;

    // No accent stripe (removed — semantics carry via the variant icon + opt-in VariantBorder, per
    // feedback.md's "Set rationalization"): icon inset (SpacingLg) + icon (IconSize) + gap (SpacingMd).
    private static int ContentLeft => Tokens.SpacingLg + IconSize + Tokens.SpacingMd;

    private int ContentWidthFor(int width) => Math.Max(0, width - ContentLeft - RightInset);

    // How the leading icon and close button lay out vertically. Derived in ONE place from
    // (has rich content, has title) and consumed by MeasureOverride, PerformLayout, OnPaintContent and
    // CloseRect/CloseHit so the painted header row and the close hit-test can never drift apart.
    private enum HeaderMode
    {
        Title, // icon / title / close share the title's first-line row
        MessageOnly, // icon / close centre on the message's first line
        RichContent, // icon / close top-align at PadV beside the hosted Content
    }

    private HeaderMode Mode =>
        _content is not null ? HeaderMode.RichContent
        : string.IsNullOrEmpty(_title) ? HeaderMode.MessageOnly
        : HeaderMode.Title;

    protected override BoxStyle ComputeBoxStyle() =>
        new()
        {
            Background = Tokens.SurfaceRaised,
            // The card's real (box-model) border: the variant accent when VariantBorder is on, the
            // neutral surface border otherwise. SuppressBorder drops it for a host that draws its own
            // panel edge instead (the banner's DWM window border).
            BorderColor =
                _suppressBorder ? null
                : _variantBorder ? NotificationVisuals.Resolve(_variant, Tokens).Accent
                : Tokens.Border,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusLg),
            Shadows = Tokens.Raise1,
        };

    public override Size MeasureOverride(Size available)
    {
        int w = HasExplicitWidth ? AuthoredWidth : DefaultWidth;
        int contentW = ContentWidthFor(w);

        int bodyH;
        if (Mode == HeaderMode.RichContent)
        {
            bodyH = _content!.Measure(new Size(contentW, available.Height)).Height;
        }
        else
        {
            float th = string.IsNullOrEmpty(_title)
                ? 0
                : ThemeRenderer.MeasureText(_title, Tokens.FontSizeMd, Tokens.FontWeightBold, contentW, wordWrap: true).Height;
            float mh = string.IsNullOrEmpty(_message)
                ? 0
                : ThemeRenderer
                    .MeasureText(_message, Tokens.FontSizeSm, Tokens.FontWeightNormal, contentW, wordWrap: true)
                    .Height;
            float gap = th > 0 && mh > 0 ? 3 : 0;
            bodyH = (int)MathF.Ceiling(th + gap + mh);
        }

        int h = Math.Max(MinCardHeight, bodyH + 2 * PadV);
        return new Size(w, h);
    }

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0 || Mode != HeaderMode.RichContent)
            return;
        _content!.IsVisualNode = true;
        int contentW = ContentWidthFor(Width);
        _content.ArrangeOverride(new Rectangle(ContentLeft, PadV, contentW, Math.Max(0, Height - 2 * PadV)));
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var (accent, icon) = NotificationVisuals.Resolve(_variant, Tokens);
        var geo = HeaderGeometry(contentArea);

        // Variant icon, placed on the shared header row (see HeaderOffsets): centred on the title's or
        // message's first line, or top-aligned at PadV beside rich content. The icon (plus the opt-in
        // VariantBorder) is the sole semantic carrier — no left accent stripe (feedback.md's "Set
        // rationalization": the stripe predates the §2 spine removal and is retired here).
        DrawIcon(ctx, icon, accent, contentArea.X + Tokens.SpacingLg, geo.IconY);

        // Built-in title/message body (skipped when rich Content is hosted).
        if (Mode != HeaderMode.RichContent)
        {
            float tx = contentArea.X + ContentLeft;
            float tw = ContentWidthFor(Width);
            float ty = contentArea.Y + PadV;
            if (!string.IsNullOrEmpty(_title))
            {
                var ts = ctx.MeasureText(_title, Tokens.FontFamily, Tokens.FontSizeMd, 1, tw, wordWrap: true);
                ctx.DrawText(
                    _title,
                    Tokens.FontFamily,
                    Tokens.FontSizeMd,
                    1,
                    Tokens.Foreground,
                    tx,
                    ty,
                    tw,
                    ts.Height,
                    0,
                    0,
                    true
                );
                ty += ts.Height + 3;
            }
            if (!string.IsNullOrEmpty(_message))
            {
                float remaining = contentArea.Bottom - PadV - ty;
                ThemeRenderer.DrawText(
                    ctx,
                    _message,
                    string.IsNullOrEmpty(_title) ? Tokens.Foreground : Tokens.ForegroundMuted,
                    tx,
                    ty,
                    tw,
                    Math.Max(0, remaining),
                    Tokens.FontSizeSm,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: string.IsNullOrEmpty(_title) ? 1 : 0,
                    wordWrap: true
                );
            }
        }

        // Close button — shares the header row with the leading icon (same HeaderGeometry).
        if (ShowClose)
            PaintClose(ctx, geo.Close);
    }

    private void PaintClose(IDrawingContext ctx, Rectangle close)
    {
        if (_closeHover)
            ctx.FillRoundedRect(close.X, close.Y, close.Width, close.Height, Tokens.RadiusSm, Tokens.SubtleHoverFill);
        var glyph = _closeHover ? Tokens.Foreground : Tokens.ForegroundMuted;
        float cx = close.X + close.Width / 2f;
        float cy = close.Y + close.Height / 2f;
        float g = CloseGlyph / 2f;
        ctx.DrawLine(cx - g, cy - g, cx + g, cy + g, glyph, 1.5f);
        ctx.DrawLine(cx - g, cy + g, cx + g, cy - g, glyph, 1.5f);
    }

    // The renderer's CSS content box (border + padding inset), reconstructed in node space to mirror
    // VisualTreeRenderer.ComputeContentArea. OnPaintContent already receives this exact rectangle as its
    // `area`; the off-paint-pass hit-test rebuilds it here so CloseRect returns the SAME rectangle the X
    // is painted into — the paint == hit invariant.
    private Rectangle ContentArea()
    {
        var bt = CurrentBoxStyle.EffectiveBorderThickness;
        int l = (int)MathF.Ceiling(bt.Left),
            t = (int)MathF.Ceiling(bt.Top),
            r = (int)MathF.Ceiling(bt.Right),
            b = (int)MathF.Ceiling(bt.Bottom);
        return new Rectangle(
            l + Padding.Left,
            t + Padding.Top,
            Width - l - r - Padding.Horizontal,
            Height - t - b - Padding.Vertical
        );
    }

    // The icon's and close button's vertical offsets from the content-area top, derived once from
    // HeaderMode so both sit on one row. Title: centred on the title's first line at PadV. Message-only:
    // centred on the (vertically centred) message's first line. Rich content: top-aligned at PadV.
    private (float Icon, float Close) HeaderOffsets(int contentHeight)
    {
        float center;
        switch (Mode)
        {
            case HeaderMode.Title:
                center = PadV + TextLineHeight(_title, Tokens.FontSizeMd, Tokens.FontWeightBold) / 2f;
                break;
            case HeaderMode.MessageOnly:
            {
                float line = TextLineHeight(_message, Tokens.FontSizeSm, Tokens.FontWeightNormal);
                float block = string.IsNullOrEmpty(_message)
                    ? line
                    : ThemeRenderer
                        .MeasureText(_message, Tokens.FontSizeSm, Tokens.FontWeightNormal, ContentWidthFor(Width), wordWrap: true)
                        .Height;
                // The message is vertically centred in its box (padded PadV top and bottom), so its
                // block is centred in the content area; back out to the FIRST line's centre.
                center = contentHeight / 2f - (block - line) / 2f;
                break;
            }
            default: // RichContent — icon and close top-align beside the hosted content.
                return (PadV, PadV);
        }
        return (center - IconSize / 2f, center - CloseSize / 2f);
    }

    // One line's height for header alignment, measured off the paint pass via DirectWrite (so paint and
    // hit-test agree). Empty text still yields the font's line box so a bare card centres sanely.
    private float TextLineHeight(string text, float fontSize, int fontWeight) =>
        ThemeRenderer
            .MeasureText(string.IsNullOrEmpty(text) ? "A" : text, fontSize, fontWeight, ContentWidthFor(Width), wordWrap: false)
            .Height;

    // The icon draw origin (Y) and the close-button rectangle for a given content-area rectangle.
    // OnPaintContent calls it with its `area`; CloseRect calls it with the reconstructed ContentArea().
    // The two rectangles are equal, so what is painted is exactly what is hit-tested.
    private (float IconY, Rectangle Close) HeaderGeometry(Rectangle area)
    {
        var (iconOff, closeOff) = HeaderOffsets(area.Height);
        var close = new Rectangle(area.Right - CloseInset - CloseSize, (int)MathF.Round(area.Y + closeOff), CloseSize, CloseSize);
        return (area.Y + iconOff, close);
    }

    private Rectangle CloseRect() => HeaderGeometry(ContentArea()).Close;

    private static void DrawIcon(IDrawingContext ctx, IconKind kind, Color color, float x, float y)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;
        float scale = IconSize / 24f;
        var state = ctx.SaveState();
        ctx.Translate(x, y);
        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(
            path,
            color,
            IconPainter.DeviceStroke(IconPainter.DefaultStrokeWidth, scale),
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );
        ctx.RestoreState(state);
    }

    // Hit-test the close button against the SAME rectangle OnPaintContent draws the X into
    // (see CloseRect / ContentArea) so paint and hit-test cannot diverge across the three header modes.
    private bool CloseHit(int x, int y)
    {
        if (!ShowClose)
            return false;
        var r = CloseRect();
        return x >= r.X && x < r.Right && y >= r.Y && y < r.Bottom;
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button == MouseButton.Left && CloseHit(x, y))
            CloseRequested?.Invoke();
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        bool over = CloseHit(x, y);
        Cursor = over ? CursorType.Hand : CursorType.Arrow;
        if (over != _closeHover)
        {
            _closeHover = over;
            Invalidate();
        }
    }

    protected internal override void OnMouseEnter()
    {
        base.OnMouseEnter();
        HoverChanged?.Invoke(true);
    }

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_closeHover)
        {
            _closeHover = false;
            Invalidate();
        }
        HoverChanged?.Invoke(false);
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    internal void ClickCloseForTest() => CloseRequested?.Invoke();

    internal bool HasContentForTest => _content is not null;

    // Header-geometry hooks for the paint == hit tests (mirror what OnPaintContent draws, since both
    // route through HeaderGeometry(ContentArea())).
    internal Rectangle ContentAreaForTest() => ContentArea();

    internal Rectangle CloseRectForTest() => CloseRect();

    internal float IconTopForTest() => HeaderGeometry(ContentArea()).IconY;

    internal float IconCenterYForTest() => HeaderGeometry(ContentArea()).IconY + IconSize / 2f;

    internal float CloseCenterYForTest()
    {
        var c = CloseRect();
        return c.Y + c.Height / 2f;
    }
}
