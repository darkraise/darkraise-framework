namespace Darkraise.Win32UIShowcase.Shared;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;

/// <summary>
/// Letter-tile app mark (shared doc §2.4): a rounded-rect tile filled with a vertical
/// Primary → Primary.Pressed gradient and a centered bold letter. Used as the titlebar
/// icon by the letter-mark apps ("Df", "N", "H", "D") and on the launcher cards.
/// </summary>
public sealed class AppMark : Control
{
    private string _letter = "";
    private int _tileSize = 18;

    public AppMark() => IsHitTestVisible = false;

    public string Letter
    {
        get => _letter;
        set
        {
            if (_letter == value)
                return;
            _letter = value;
            Invalidate();
        }
    }

    /// <summary>Tile edge in pixels (16–20 per the shared doc).</summary>
    public int TileSize
    {
        get => _tileSize;
        set
        {
            if (_tileSize == value)
                return;
            _tileSize = value;
            Invalidate();
            RequestHostLayout();
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    public override Size MeasureOverride(Size available) => new(_tileSize, _tileSize);

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.FillRoundedRectGradient(
            0,
            0,
            Width,
            Height,
            new CornerRadius(Tokens.RadiusSm),
            LinearGradient.Vertical(Tokens.Primary.Base, Tokens.Primary.Pressed)
        );
        if (string.IsNullOrEmpty(_letter))
            return;
        // Mockup ratio: an 11px/600 letter on an 18px tile.
        float fontSize = _tileSize * 11f / 18f;
        ctx.DrawText(
            _letter,
            Tokens.FontFamily,
            fontSize,
            fontStyle: 1,
            Tokens.Primary.Foreground,
            0,
            0,
            Width,
            Height,
            hAlign: 1,
            vAlign: 1
        );
    }
}
