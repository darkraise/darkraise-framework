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

    private string _text = "";
    private string _query = "";

    public string Text
    {
        get => _text;
        set
        {
            if (_text == value)
                return;
            _text = value;
            RequestHostLayout();
            Invalidate();
        }
    }

    public string Query
    {
        get => _query;
        set
        {
            if (_query == value)
                return;
            _query = value;
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;

        int idx = string.IsNullOrEmpty(Query) ? -1 : Text.IndexOf(Query, System.StringComparison.OrdinalIgnoreCase);
        if (idx < 0)
        {
            // No match — paint the whole string in a single run.
            DrawRun(ctx, Text, Tokens.Foreground, contentArea.X, contentArea);
            return;
        }

        // Split into three runs (before / match / after) painted left-to-right, each
        // ONCE, so the match shares the exact font of the surrounding text and is set
        // apart only by the accent colour + pill. Drawing the full text and overlaying
        // the match on top instead misaligns the two (an isolated substring measurement
        // never matches its advance inside the full-string layout), so the offset glyphs
        // ghost and read as a different font. Measure with the same context that draws so
        // the runs abut cleanly. Multiple-match highlighting is deferred — typical search
        // UIs only highlight the best match per row.
        var before = Text[..idx];
        var match = Text.Substring(idx, Query.Length);
        var after = Text[(idx + Query.Length)..];

        float x = contentArea.X;
        if (before.Length > 0)
        {
            DrawRun(ctx, before, Tokens.Foreground, x, contentArea);
            x += Renderer.MeasureText(ctx, before, Tokens.FontSizeMd).Width;
        }

        var (matchW, matchH) = Renderer.MeasureText(ctx, match, Tokens.FontSizeMd);
        float midY = contentArea.Y + (contentArea.Height - matchH) / 2f;
        ctx.FillRoundedRect(
            x - 2,
            midY,
            matchW + 4,
            matchH,
            Tokens.RadiusSm,
            new Color(Tokens.Primary.Base.R, Tokens.Primary.Base.G, Tokens.Primary.Base.B, 60)
        );
        DrawRun(ctx, match, Tokens.Primary.Base, x, contentArea);
        x += matchW;

        if (after.Length > 0)
            DrawRun(ctx, after, Tokens.Foreground, x, contentArea);
    }

    private void DrawRun(IDrawingContext ctx, string text, Color color, float x, Rectangle contentArea)
    {
        float w = contentArea.X + contentArea.Width - x;
        if (w <= 0)
            return;
        ctx.DrawText(
            text,
            Tokens.FontFamily,
            Tokens.FontSizeMd,
            fontStyle: 0,
            color,
            x,
            contentArea.Y,
            w,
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
