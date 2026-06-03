namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Text with one or more substrings highlighted — mirrors the web
/// template's <c>&lt;Highlight&gt;</c>. Common use is filtering search
/// results: render the full row text, with the matching query letters
/// rendered in primary accent over a subtle pill background.
/// </summary>
public class Highlight : Control
{
    public Highlight()
    {
        UsesBoxModel = true;
    }

    public string Text { get; set; } = "";
    public string Query { get; set; } = "";

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;
        // Single full-text paint. If Query is set and present in Text, paint
        // a subtle background pill behind the first occurrence and overlay
        // the matching substring in the primary accent. Multiple-match
        // highlighting is deferred — typical search UIs only highlight the
        // best match per row.
        ctx.DrawText(
            Text,
            Tokens.FontFamily,
            Tokens.FontSizeMd,
            fontStyle: 0,
            Tokens.Foreground,
            contentArea.X,
            contentArea.Y,
            contentArea.Width,
            contentArea.Height,
            hAlign: 0,
            vAlign: 1
        );

        if (string.IsNullOrEmpty(Query))
            return;
        int idx = Text.IndexOf(Query, System.StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
            return;
        var before = Text[..idx];
        var match = Text.Substring(idx, Query.Length);
        // Measure (and below, draw) the match at the SAME weight as the full text
        // painted above — the match is emphasised by the accent colour + pill, not
        // by weight. A bold overlay would be wider than the regular glyphs beneath
        // it and bleed over the trailing text.
        var (beforeW, _) = Renderer.MeasureText(before, Tokens.FontSizeMd);
        var (matchW, matchH) = Renderer.MeasureText(match, Tokens.FontSizeMd);
        float midY = contentArea.Y + (contentArea.Height - matchH) / 2f;
        ctx.FillRoundedRect(
            contentArea.X + beforeW - 2,
            midY,
            matchW + 4,
            matchH,
            Tokens.RadiusSm,
            new Color(Tokens.Primary.Base.R, Tokens.Primary.Base.G, Tokens.Primary.Base.B, 60)
        );
        ctx.DrawText(
            match,
            Tokens.FontFamily,
            Tokens.FontSizeMd,
            fontStyle: 0,
            Tokens.Primary.Base,
            contentArea.X + beforeW,
            contentArea.Y,
            (int)matchW + 4,
            contentArea.Height,
            hAlign: 0,
            vAlign: 1
        );
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        var (tw, th) = Renderer.MeasureText(Text, Tokens.FontSizeMd);
        return new Layout.Size(
            HasExplicitWidth ? Width : (int)System.Math.Ceiling(tw),
            HasExplicitHeight ? Height : (int)System.Math.Ceiling(th)
        );
    }
}
