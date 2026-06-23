namespace Darkraise.Win32UI.Controls;

using System;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The shared visual for floating notifications — a rounded raised card with a left accent stripe,
/// a variant icon, a built-in title/message body OR arbitrary rich <see cref="Content"/>, and an
/// optional close button. Hosted by both <see cref="Toast"/> (window-scoped) and
/// <see cref="NotificationBanner"/> (screen-scoped); it owns the look so the two read identically.
/// </summary>
public class NotificationCard : ContainerControl
{
    public const int DefaultWidth = 360;
    private const int StripeWidth = 4;
    private const int ContentLeft = 44; // stripe + icon + gap
    private const int PadV = 14;
    private const int CloseSize = 24;
    private const int CloseGlyph = 11;
    private const int CloseInset = 8;
    private const int IconSize = 18;
    private const int MinHeight = 56;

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
    /// (matching the left accent stripe) instead of the neutral surface border. Opt-in per message.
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

    private int RightInset => ShowClose ? CloseSize + CloseInset + 4 : 12;

    private int ContentWidthFor(int width) => Math.Max(0, width - ContentLeft - RightInset);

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
            Shadows = Tokens.CardElevationMedium,
        };

    public override Size MeasureOverride(Size available)
    {
        int w = HasExplicitWidth ? Width : DefaultWidth;
        int contentW = ContentWidthFor(w);

        int bodyH;
        if (_content is not null)
        {
            bodyH = _content.MeasureOverride(new Size(contentW, available.Height)).Height;
        }
        else
        {
            float th = string.IsNullOrEmpty(_title)
                ? 0
                : Renderer.MeasureText(_title, Tokens.FontSizeMd, 600, contentW, wordWrap: true).Height;
            float mh = string.IsNullOrEmpty(_message)
                ? 0
                : Renderer.MeasureText(_message, Tokens.FontSizeSm, Tokens.FontWeightNormal, contentW, wordWrap: true).Height;
            float gap = th > 0 && mh > 0 ? 3 : 0;
            bodyH = (int)MathF.Ceiling(th + gap + mh);
        }

        int h = Math.Max(MinHeight, bodyH + 2 * PadV);
        return new Size(w, h);
    }

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0 || _content is null)
            return;
        _content.IsVisualNode = true;
        int contentW = ContentWidthFor(Width);
        _content.ArrangeOverride(new Rectangle(ContentLeft, PadV, contentW, Math.Max(0, Height - 2 * PadV)));
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle area)
    {
        var (accent, icon) = NotificationVisuals.Resolve(_variant, Tokens);
        float x = area.X;
        float h = area.Height;

        // Left accent stripe — clipped to the card's rounded inner shape so its top/bottom corners follow
        // the card's corner radius instead of poking out past the rounded corners. The renderer does NOT
        // clip OnPaintContent to the box, and a 4px-wide bar can't carry the card's larger corner radius
        // on its own, so the clip is what makes the stripe hug the rounded corners.
        var style = CurrentBoxStyle;
        var bt = style.PaintedBorderThickness;
        var innerRadius = style.EffectiveRadius.Inner(bt.IsUniform ? bt.Uniform : 0f);
        bool clipStripe = innerRadius.HasRounding;
        if (clipStripe)
            ctx.SetClipRoundedRect(bt.Left, bt.Top, Width - bt.Horizontal, Height - bt.Vertical, innerRadius);
        ctx.FillRoundedRectSides(x, area.Y, StripeWidth, h, 2, accent, roundLeft: true, roundRight: false);
        if (clipStripe)
            ctx.ResetClip();

        // Variant icon, vertically centred near the top for tall (multi-line) cards.
        float iconY = area.Y + (Math.Min((int)h, MinHeight) - IconSize) / 2f;
        DrawIcon(ctx, icon, accent, x + 16, iconY);

        // Built-in title/message body (skipped when rich Content is hosted).
        if (_content is null)
        {
            float tx = x + ContentLeft;
            float tw = ContentWidthFor(Width);
            float ty = area.Y + PadV;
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
                float remaining = area.Bottom - PadV - ty;
                Renderer.DrawText(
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

        // Close button (top-right).
        if (ShowClose)
            PaintClose(ctx, CloseRect(area));
    }

    private void PaintClose(IDrawingContext ctx, Rectangle close)
    {
        if (_closeHover)
        {
            var fg = Tokens.Foreground;
            ctx.FillRoundedRect(close.X, close.Y, close.Width, close.Height, 6f, new Color(fg.R, fg.G, fg.B, 26));
        }
        var glyph = _closeHover ? Tokens.Foreground : Tokens.ForegroundMuted;
        float cx = close.X + close.Width / 2f;
        float cy = close.Y + close.Height / 2f;
        float g = CloseGlyph / 2f;
        ctx.DrawLine(cx - g, cy - g, cx + g, cy + g, glyph, 1.5f);
        ctx.DrawLine(cx - g, cy + g, cx + g, cy - g, glyph, 1.5f);
    }

    private Rectangle CloseRect(Rectangle area) =>
        new((int)area.Right - CloseInset - CloseSize, (int)area.Y + CloseInset, CloseSize, CloseSize);

    private void DrawIcon(IDrawingContext ctx, IconKind kind, Color color, float x, float y)
    {
        var pathData = IconData.GetPathData(kind);
        if (pathData is null)
            return;
        float scale = IconSize / 24f;
        var state = ctx.SaveState();
        ctx.Translate(x, y);
        using var path = ctx.CreatePath();
        SvgPathParser.ParseToPath(path, pathData, scale);
        ctx.StrokePath(path, color, 2f, lineCap: NativeConstants.LineCapRound, lineJoin: NativeConstants.LineJoinRound);
        ctx.RestoreState(state);
    }

    // Hit-test the close button in node coordinates (the renderer's content area is border-inset,
    // but children/hit-tests use node space; a 1px difference is immaterial for a 24px target).
    private bool CloseHit(int x, int y)
    {
        if (!ShowClose)
            return false;
        var r = CloseRect(new Rectangle(0, 0, Width, Height));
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

    protected internal override void OnMouseLeave()
    {
        base.OnMouseLeave();
        if (_closeHover)
        {
            _closeHover = false;
            Invalidate();
        }
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        InvalidateBoxStyle();
    }

    internal void ClickCloseForTest() => CloseRequested?.Invoke();

    internal bool HasContentForTest => _content is not null;
}
