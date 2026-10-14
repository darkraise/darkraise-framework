using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Dialogs;

/// <summary>
/// Dialog forms in the v0.32 grammar (D72): labels right-aligned in one column to the left of their inputs,
/// and two short inputs on one row where they belong together.
/// </summary>
public static class FormLayout
{
    /// <summary>The name <see cref="Pair"/> gives its row: the one place a dialog input keeps a fixed width.</summary>
    public const string PairName = "form-pair";

    public static int Apply(Control body)
    {
        ArgumentNullException.ThrowIfNull(body);
        var tokens = ThemeManager.Current;
        var fields = Descendants<Field>(body).ToList();
        int widest = 0;
        foreach (var field in fields)
        {
            string text = field.Required ? field.Label + " *" : field.Label;
            var measured = ThemeRenderer.MeasureText(text, tokens.FontSizeSm, tokens.FontWeightBold);
            widest = Math.Max(widest, (int)MathF.Ceiling(measured.Width));
        }
        // An explicit LabelWidth adds no gap after the label (Field.ResolveLabelColumnWidth), so it is built in.
        int width = widest + ThemeTokens.FormLabelGap;
        foreach (var field in fields)
        {
            field.Orientation = Orientation.Horizontal;
            field.LabelTextAlign = LabelTextAlign.Right;
            field.LabelWidth = width;
        }
        return width;
    }

    public static Inline Pair(Control first, string separator, Control second, Control? trailing = null)
    {
        var row = new Inline { Gap = StackGap.Sm, Name = PairName };
        row.Add(first);
        row.Add(new Label { Text = separator, TextColor = ThemeColor.Muted });
        row.Add(second);
        if (trailing is not null)
            row.Add(trailing);
        return row;
    }

    private static IEnumerable<T> Descendants<T>(Control control)
        where T : Control
    {
        if (control is T match)
            yield return match;
        if (control is ContainerControl container)
            foreach (var child in container.Children)
            foreach (var found in Descendants<T>(child))
                yield return found;
    }
}
