namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Icon : Control
{
    public Icon()
    {
        UsesBoxModel = true;
    }

    /// <summary>
    /// The SVG path data <paramref name="kind"/> is drawn from, in a 24 x 24 space, or null for a kind without any. Two
    /// kinds with equal data look the same.
    /// </summary>
    public static string? PathDataOf(IconKind kind) => IconData.GetPathData(kind);

    private IconKind _kind;
    private float _iconSize = 24f;
    private ThemeColor _color = ThemeColor.Default;
    private float _strokeThickness = IconPainter.DefaultStrokeWidth;

    private IPathBuilder? _cachedPath;
    private IconKind _cachedKind;
    private float _cachedScale;

    public IconKind Kind
    {
        get => _kind;
        set
        {
            if (_kind == value)
                return;
            _kind = value;
            InvalidateCachedPath();
            Invalidate();
        }
    }

    public float IconSize
    {
        get => _iconSize;
        set
        {
            if (_iconSize == value)
                return;
            _iconSize = value;
            InvalidateCachedPath();
            Invalidate();
            RequestHostLayout(); // MeasureOverride returns _iconSize — a repaint alone leaves the old footprint
        }
    }

    public ThemeColor Color
    {
        get => _color;
        set
        {
            _color = value;
            Invalidate();
        }
    }

    public float StrokeThickness
    {
        get => _strokeThickness;
        set
        {
            _strokeThickness = value;
            Invalidate();
        }
    }

    private Color? _colorOverride;

    /// <summary>
    /// Explicit stroke color, overriding <see cref="Color"/> and the title-bar
    /// caption-foreground adoption. Used by hosts (e.g. <see cref="WindowDialog"/>)
    /// that must tint the icon to a computed theme color not expressible as a
    /// <see cref="ThemeColor"/>.
    /// </summary>
    public Color? ColorOverride
    {
        get => _colorOverride;
        set
        {
            _colorOverride = value;
            Invalidate();
        }
    }

    /// <summary>Resolve the effective stroke color: explicit override, then caption adoption, then <see cref="Color"/>.</summary>
    internal Color ResolveIconColor() => _colorOverride ?? CaptionForegroundOverride() ?? ResolveColor(Color);

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Layout.Rectangle contentArea)
    {
        var pathData = IconData.GetPathData(Kind);
        if (pathData is null)
            return;

        var color = ResolveIconColor();
        float x = contentArea.X + (contentArea.Width - _iconSize) / 2f;
        float y = contentArea.Y + (contentArea.Height - _iconSize) / 2f;
        float scale = _iconSize / 24f;
        if (scale <= 0f)
            return;

        if (_cachedPath is null || _cachedKind != Kind || _cachedScale != scale)
        {
            _cachedPath?.Dispose();
            _cachedPath = ctx.CreatePath();
            SvgPathParser.ParseToPath(_cachedPath, pathData, scale);
            _cachedKind = Kind;
            _cachedScale = scale;
        }

        var state = ctx.SaveState();
        ctx.TranslateLocal(x, y);

        ctx.StrokePath(
            _cachedPath,
            color,
            IconPainter.DeviceStroke(_strokeThickness, scale),
            lineCap: NativeConstants.LineCapRound,
            lineJoin: NativeConstants.LineJoinRound
        );

        ctx.RestoreState(state);
    }

    // When this icon sits inside a WindowTitleBar whose caption is painted in the
    // accent color, its own ThemeColor (e.g. Primary, or a dark Default) would
    // clash with or vanish into the accent background, so it adopts the caption
    // foreground instead. Gated on the global accent flag to skip the ancestor
    // walk in the common case.
    private Color? CaptionForegroundOverride()
    {
        if (!Tokens.AccentTitleBar)
            return null;
        for (var p = Parent; p is not null; p = p.Parent)
            if (p is WindowTitleBar titleBar)
                return titleBar.AccentContentForeground();
        return null;
    }

    private void InvalidateCachedPath()
    {
        _cachedPath?.Dispose();
        _cachedPath = null;
    }

    protected override void OnDisposing()
    {
        InvalidateCachedPath();
        base.OnDisposing();
    }

    public override Size MeasureOverride(Size available)
    {
        int s = (int)_iconSize;
        var box = InflateByBoxInsets(new Size(s, s));
        return new Size(HasExplicitWidth ? AuthoredWidth : box.Width, HasExplicitHeight ? AuthoredHeight : box.Height);
    }
}
