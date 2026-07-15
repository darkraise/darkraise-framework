namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Inline keycap label — mirrors the web template's <c>&lt;Kbd&gt;</c>.
/// Renders text in a monospace font on a muted surface with a 1px border
/// and a subtle inset bottom highlight so it reads as a physical key.
/// </summary>
public class Kbd : Control
{
    public enum KbdSize
    {
        Sm,
        Md,
        Lg,
    }

    public Kbd()
    {
        UsesBoxModel = true;
    }

    private string _text = "";
    private KbdSize _size = KbdSize.Md;

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            Invalidate();
            RequestHostLayout(); // measured width tracks the text
        }
    }

    public KbdSize Size
    {
        get => _size;
        set
        {
            if (_size == value)
                return;
            _size = value;
            Invalidate();
            RequestHostLayout(); // the size step drives font + padding, so the cap footprint changes
        }
    }

    protected override BoxStyle ComputeBoxStyle()
    {
        // Inset bottom highlight gives the keycap its physical look. The
        // shadow is white in light mode, but at the alpha used here it reads
        // as a subtle ridge on the muted surface in both modes.
        var inset = new BoxShadow(
            OffsetX: 0,
            OffsetY: -1,
            BlurRadius: 0,
            SpreadRadius: 0,
            Color: new Color(0, 0, 0, 26),
            Inset: true
        );
        return new BoxStyle
        {
            Background = Tokens.Surface3,
            BorderColor = Tokens.BorderHover,
            BorderWidth = 1f,
            Radius = new CornerRadius(Tokens.RadiusSm),
            Shadows = new System.ReadOnlyMemory<BoxShadow>(new[] { inset }),
        };
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;
        var fontSize = FontSizeFor(Size);
        // Monospace font — the framework's FontFamilyMono token (Cascadia Mono, falling
        // back to Consolas via FontRegistry). Web uses font-mono = JetBrains Mono.
        ctx.DrawText(
            Text,
            Tokens.FontFamilyMono,
            fontSize,
            fontStyle: 1,
            Tokens.Foreground,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 1,
            vAlign: 1
        );
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        if (HasExplicitWidth && HasExplicitHeight)
            return new Layout.Size(Width, Height);

        var fontSize = FontSizeFor(Size);
        var (padX, padY) = PaddingFor(Size);
        if (string.IsNullOrEmpty(Text))
            return new Layout.Size(padX * 2, (int)fontSize + padY * 2);

        // Measure with the same monospace family and bold weight used in
        // OnPaintContent; the proportional UI font would under-measure the
        // wider monospace glyphs and clip the keycap text.
        var (tw, th) = Renderer.MeasureText(Text, Tokens.FontFamilyMono, fontSize, fontWeight: Tokens.FontWeightBold);
        return new Layout.Size(
            HasExplicitWidth ? Width : (int)System.Math.Ceiling(tw) + padX * 2,
            HasExplicitHeight ? Height : (int)System.Math.Ceiling(th) + padY * 2
        );
    }

    public override void ArrangeOverride(Layout.Rectangle bounds)
    {
        // The keycap is a fixed surface sized to its text, so a wider box paints a stretched
        // key with the label floating in the centre. Cap to the natural (or explicit) size.
        var natural = Measure(new Layout.Size(bounds.Width, bounds.Height));
        base.ArrangeOverride(
            new Layout.Rectangle(
                bounds.X,
                bounds.Y,
                Math.Min(bounds.Width, natural.Width),
                Math.Min(bounds.Height, natural.Height)
            )
        );
    }

    private static float FontSizeFor(KbdSize s) =>
        s switch
        {
            KbdSize.Sm => ThemeManager.Current.FontSizeCaption,
            KbdSize.Md => 11f,
            KbdSize.Lg => 13f,
            _ => 11f,
        };

    private static (int X, int Y) PaddingFor(KbdSize s) =>
        s switch
        {
            KbdSize.Sm => (4, 1),
            KbdSize.Md => (6, 2),
            KbdSize.Lg => (8, 3),
            _ => (6, 2),
        };
}
