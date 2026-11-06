using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Controls;

/// <summary>Rows that share one label column, so their controls start at one x (v0.32, D72). Each row caps the column at 40% of its own width.</summary>
internal sealed class ControlRowGroup : StackPanel
{
    private readonly List<ControlRow> _rows = [];
    private readonly int _maxLabelWidth;

    public ControlRowGroup(int maxLabelWidth = int.MaxValue)
    {
        _maxLabelWidth = maxLabelWidth;
        Gap = StackGap.Xs;
    }

    public int LabelWidth { get; private set; }

    public ControlRow Add(ControlRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        _rows.Add(row);
        base.Add(row);
        return row;
    }

    public void AlignLabels() => LabelWidth = AlignRows(_rows, _maxLabelWidth);

    public static int AlignRows(IReadOnlyList<ControlRow> rows, int maxLabelWidth = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var tokens = ThemeManager.Current;
        int widest = 0;
        foreach (var row in rows)
        {
            var measured = ThemeRenderer.MeasureText(row.LabelControl.Text, tokens.FontSizeSm, tokens.FontWeightNormal);
            widest = Math.Max(widest, (int)MathF.Ceiling(measured.Width));
        }
        int width = Math.Min(maxLabelWidth, widest + tokens.SpacingSm);
        foreach (var row in rows)
            row.LabelWidth = width;
        return width;
    }
}
