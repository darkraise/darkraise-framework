namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public enum QrModuleShape
{
    Square,
    Rounded,
    Dots,
}

public enum QrEyeStyle
{
    Square,
    Rounded,
}

public enum QrPalette
{
    Classic,
    Inverted,
    Accent,
}

/// <summary>
/// Scannable QR code display — encodes <see cref="Text"/> with <see cref="QrEncoder"/> and renders
/// the matrix centered with a quiet zone, supporting module-shape, finder-eye, palette, and size
/// variants. Mirrors the web template's &lt;QrCode&gt;.
/// </summary>
public class QrCode : Control
{
    private const int DefaultSize = 160;

    private string _text = "";
    private QrEcc _ecc = QrEcc.M;
    private QrMatrix? _matrix;
    private bool _encodeFailed;

    public QrCode()
    {
        UsesBoxModel = true;
    }

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            _matrix = null;
            _encodeFailed = false;
            Invalidate();
        }
    }

    public QrEcc ErrorCorrection
    {
        get => _ecc;
        set
        {
            if (_ecc == value)
                return;
            _ecc = value;
            _matrix = null;
            _encodeFailed = false;
            Invalidate();
        }
    }

    private int _size;
    private int _quietZone = 4;
    private QrModuleShape _moduleShape = QrModuleShape.Square;
    private QrEyeStyle _eyeStyle = QrEyeStyle.Square;
    private QrPalette _palette = QrPalette.Classic;
    private Color? _foreground;
    private Color? _background;

    public int Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            RequestHostLayout();
        }
    }

    public int QuietZone
    {
        get => _quietZone;
        set
        {
            if (_quietZone == value)
                return;
            _quietZone = value;
            RequestHostLayout();
        }
    }

    public QrModuleShape ModuleShape
    {
        get => _moduleShape;
        set
        {
            if (_moduleShape == value)
                return;
            _moduleShape = value;
            Invalidate();
        }
    }

    public QrEyeStyle EyeStyle
    {
        get => _eyeStyle;
        set
        {
            if (_eyeStyle == value)
                return;
            _eyeStyle = value;
            Invalidate();
        }
    }

    public QrPalette Palette
    {
        get => _palette;
        set
        {
            if (_palette == value)
                return;
            _palette = value;
            Invalidate();
        }
    }

    public Color? Foreground
    {
        get => _foreground;
        set
        {
            if (_foreground == value)
                return;
            _foreground = value;
            Invalidate();
        }
    }

    public Color? Background
    {
        get => _background;
        set
        {
            if (_background == value)
                return;
            _background = value;
            Invalidate();
        }
    }

    private int SideOrDefault => Size > 0 ? Size : DefaultSize;

    private Color FgColor =>
        Foreground
        ?? Palette switch
        {
            QrPalette.Inverted => new Color(255, 255, 255),
            QrPalette.Accent => Tokens.Primary.Base,
            _ => new Color(0, 0, 0),
        };

    private Color BgColor =>
        Background
        ?? Palette switch
        {
            QrPalette.Inverted => Tokens.Surface1,
            _ => new Color(255, 255, 255),
        };

    private QrMatrix? Encoded()
    {
        if (_matrix is { } cached)
            return cached;
        if (_encodeFailed)
            return null;
        if (string.IsNullOrWhiteSpace(_text))
            return null;
        try
        {
            _matrix = QrEncoder.Encode(_text, _ecc);
            _encodeFailed = false;
        }
        catch (System.ArgumentException)
        {
            _matrix = null;
            _encodeFailed = true;
        }
        return _matrix;
    }

    /// <summary>Centered origin + per-module pixel size for a given box. Falls back to a v1 grid when
    /// the text is empty/over-capacity so the quiet-zone background still centers sensibly.</summary>
    internal (int OriginX, int OriginY, int ModuleSize) LayoutForTest(int boxW, int boxH)
    {
        int matrixSize = Encoded()?.Size ?? 21;
        int total = matrixSize + 2 * QuietZone;
        int boxSide = System.Math.Min(boxW, boxH);
        int ms = System.Math.Max(1, boxSide / total);
        int rendered = total * ms;
        return ((boxW - rendered) / 2, (boxH - rendered) / 2, ms);
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.FillRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, BgColor);

        var enc = Encoded();
        if (enc is not { } matrix)
            return;

        var (ox, oy, ms) = LayoutForTest(contentArea.Width, contentArea.Height);
        float baseX = contentArea.X + ox + QuietZone * ms;
        float baseY = contentArea.Y + oy + QuietZone * ms;
        var fg = FgColor;

        int s = matrix.Size;
        bool InFinder(int x, int y) =>
            (x < 7 && y < 7) || (x >= s - 7 && y < 7) || (x < 7 && y >= s - 7);

        // Crisp finder rings (drawn separately so data shapes never degrade the scan anchors).
        DrawFinder(ctx, baseX, baseY, ms, fg);
        DrawFinder(ctx, baseX + (s - 7) * ms, baseY, ms, fg);
        DrawFinder(ctx, baseX, baseY + (s - 7) * ms, ms, fg);

        for (int y = 0; y < s; y++)
        for (int x = 0; x < s; x++)
        {
            if (!matrix[x, y] || InFinder(x, y))
                continue;
            float mx = baseX + x * ms,
                my = baseY + y * ms;
            switch (ModuleShape)
            {
                case QrModuleShape.Dots:
                    ctx.FillEllipse(mx, my, ms, ms, fg);
                    break;
                case QrModuleShape.Rounded:
                    ctx.FillRoundedRect(mx, my, ms, ms, ms * 0.3f, fg);
                    break;
                default:
                    ctx.FillRectangle(mx, my, ms, ms, fg);
                    break;
            }
        }
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        Invalidate(); // Inverted/Accent palettes resolve from Tokens; repaint on theme switch
    }

    // A 7x7 finder ring: outer foreground square, inner 5x5 background hole, center 3x3 foreground.
    private void DrawFinder(IDrawingContext ctx, float x, float y, int ms, Color fg)
    {
        var bg = BgColor;
        if (EyeStyle == QrEyeStyle.Rounded)
        {
            ctx.FillRoundedRect(x, y, ms * 7, ms * 7, ms * 1.5f, fg);
            ctx.FillRoundedRect(x + ms, y + ms, ms * 5, ms * 5, ms * 1.1f, bg);
            ctx.FillRoundedRect(x + ms * 2, y + ms * 2, ms * 3, ms * 3, ms * 0.8f, fg);
        }
        else
        {
            ctx.FillRectangle(x, y, ms * 7, ms * 7, fg);
            ctx.FillRectangle(x + ms, y + ms, ms * 5, ms * 5, bg);
            ctx.FillRectangle(x + ms * 2, y + ms * 2, ms * 3, ms * 3, fg);
        }
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        int side = SideOrDefault;
        return new Layout.Size(HasExplicitWidth ? Width : side, HasExplicitHeight ? Height : side);
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        int side = SideOrDefault;
        int w = HasExplicitWidth ? Width : side;
        int h = HasExplicitHeight ? Height : side;
        base.ArrangeOverride(new Layout.Rectangle(bounds.X, bounds.Y, System.Math.Min(bounds.Width, w), System.Math.Min(bounds.Height, h)));
    }

    internal void PaintContentForTest(IDrawingContext ctx, Rectangle contentArea) => OnPaintContent(ctx, contentArea);
}
