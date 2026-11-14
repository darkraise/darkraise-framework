namespace Darkraise.Win32UI.Controls;

using Darkraise.Text.Matching;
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

    private IReadOnlyList<MatchSpan>? _ranges;

    /// <summary>
    /// Explicit matched runs, for fuzzy matches that are not one contiguous substring. When set it
    /// overrides <see cref="Query"/>.
    /// </summary>
    public IReadOnlyList<MatchSpan>? Ranges
    {
        get => _ranges;
        set
        {
            _ranges = value;
            Invalidate();
        }
    }

    private Color? _matchColor;

    /// <summary>
    /// The matched runs' text colour; null keeps the accent (<c>Primary.Base</c>). A fixed colour: set it again when the
    /// theme changes.
    /// </summary>
    public Color? MatchColor
    {
        get => _matchColor;
        set
        {
            _matchColor = value;
            Invalidate();
        }
    }

    private Color? _matchFill;

    /// <summary>
    /// The pill behind each matched run; null keeps <c>HighlightFill</c>. A fixed colour, like <see cref="MatchColor"/>.
    /// </summary>
    public Color? MatchFill
    {
        get => _matchFill;
        set
        {
            _matchFill = value;
            Invalidate();
        }
    }

    protected override BoxStyle ComputeBoxStyle() => BoxStyle.Default;

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        if (string.IsNullOrEmpty(Text))
            return;

        IReadOnlyList<MatchSpan> spans = Ranges ?? QuerySpans();
        HighlightPainter.Paint(
            ctx,
            Text,
            spans,
            contentArea,
            Tokens.Foreground,
            MatchColor ?? Tokens.Primary.Base,
            Tokens.FontSizeMd,
            MatchFill
        );
    }

    private IReadOnlyList<MatchSpan> QuerySpans()
    {
        int idx = string.IsNullOrEmpty(Query) ? -1 : Text.IndexOf(Query, System.StringComparison.OrdinalIgnoreCase);
        return idx < 0 ? [] : [new MatchSpan(idx, Query.Length)];
    }

    public override Layout.Size MeasureOverride(Layout.Size available)
    {
        var (tw, th) = ThemeRenderer.MeasureText(Text, Tokens.FontSizeMd);
        return new Layout.Size(
            HasExplicitWidth ? AuthoredWidth : (int)System.Math.Ceiling(tw),
            HasExplicitHeight ? AuthoredHeight : (int)System.Math.Ceiling(th)
        );
    }
}
