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

    public int Size { get; set; }
    public int QuietZone { get; set; } = 4;
    public QrModuleShape ModuleShape { get; set; } = QrModuleShape.Square;
    public QrEyeStyle EyeStyle { get; set; } = QrEyeStyle.Square;
    public QrPalette Palette { get; set; } = QrPalette.Classic;
    public Color? Foreground { get; set; }
    public Color? Background { get; set; }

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

        for (int y = 0; y < matrix.Size; y++)
        for (int x = 0; x < matrix.Size; x++)
        {
            if (!matrix[x, y])
                continue;
            ctx.FillRectangle(baseX + x * ms, baseY + y * ms, ms, ms, fg);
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
