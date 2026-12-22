namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A form of labelled rows that share one right-aligned label column, each label ending in a colon. The column is as
/// wide as the widest label, capped at <see cref="LabelColumnCap"/> of the grid's width; a label wider than that trims
/// with an ellipsis and its row's tooltip carries the full label. Span rows, headings and dividers sit between rows.
/// </summary>
public class FormGrid : Panel
{
    /// <summary>The largest share of the grid's width the label column may take.</summary>
    public const double LabelColumnCap = 0.4;

    private readonly List<Field> _rows = [];
    private readonly List<Panel> _spans = [];
    private StackLayout? _defaultLayout;

    public FormGrid()
    {
        // Only the grid's own stack follows the tokens: a layout the caller set stays.
        BindTokens(t =>
        {
            if (ReferenceEquals(Layout, _defaultLayout))
                Layout = _defaultLayout = new StackLayout(Orientation.Vertical, t.SpacingSm);
        });
    }

    /// <summary>Appends a row that labels <paramref name="field"/> and returns it.</summary>
    public Field AddRow(string label, Control field)
    {
        var row = new Field
        {
            Label = label.EndsWith(':') ? label : label + ":",
            Input = field,
            Orientation = Orientation.Horizontal,
            LabelTextAlign = LabelTextAlign.Right,
            TrimLabel = true,
        };
        _rows.Add(row);
        Add(row);
        return row;
    }

    /// <summary>Appends a row with no label whose control starts at the field column.</summary>
    public void AddSpan(Control control)
    {
        var span = new Panel { Layout = new DockLayout() };
        ((DockLayout)span.Layout!).SetDockPosition(control, DockPosition.Left);
        span.Add(control);
        _spans.Add(span);
        Add(span);
    }

    /// <summary>Appends a bold section heading and returns it.</summary>
    public Label AddHeading(string text)
    {
        var heading = new Label { Text = text, FontWeight = Tokens.FontWeightBold };
        Add(heading);
        return heading;
    }

    /// <summary>Appends a horizontal rule.</summary>
    public void AddDivider() => Add(new Divider());

    public override Size MeasureOverride(Size available)
    {
        // A horizontal parent offers an unbounded width; the grid's own Width or MaxWidth is then the width it will get.
        int bound = available.Width;
        if (HasExplicitWidth)
            bound = Math.Min(bound, AuthoredWidth);
        if (MaxWidth > 0)
            bound = Math.Min(bound, MaxWidth);
        available = new Size(bound, available.Height);

        var tokens = Tokens;
        int widest = 0;
        var natural = new int[_rows.Count];
        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            string text = row.Required ? row.Label + " *" : row.Label;
            natural[i] = (int)MathF.Ceiling(ThemeRenderer.MeasureText(text, tokens.FontSizeSm, tokens.FontWeightBold).Width);
            widest = Math.Max(widest, natural[i]);
        }
        int column = widest + ThemeTokens.FormLabelGap;
        // An unconstrained measure (no real width offered) has nothing to take a share of.
        if (available.Width is > 0 and < int.MaxValue / 2)
            column = Math.Min(column, (int)(available.Width * LabelColumnCap));

        for (int i = 0; i < _rows.Count; i++)
        {
            var row = _rows[i];
            row.LabelWidth = column;
            row.ToolTip = natural[i] > column - ThemeTokens.FormLabelGap ? row.Label : null;
            if (row.MinHeight != tokens.ControlHeight)
                row.MinHeight = tokens.ControlHeight;
            // A field taller than one line keeps its label on the first line rather than centred against it.
            bool tall = row.Input is { } input && input.Measure(available).Height > tokens.ControlHeight;
            var align = tall ? LabelAlign.Start : LabelAlign.Center;
            if (row.LabelAlign != align)
                row.LabelAlign = align;
        }
        foreach (var span in _spans)
            SetLeftInset(span, column);

        return base.MeasureOverride(available);
    }

    [ThemeExempt(
        "the inset is the measured label column, not a spacing choice; the other sides are literal zeros standing "
            + "for no inset"
    )]
    private static void SetLeftInset(Panel span, int column)
    {
        var padding = new Padding(column, 0, 0, 0);
        if (span.Padding != padding)
            span.Padding = padding;
    }
}
