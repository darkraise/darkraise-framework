namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Controls.CommitGraphGeometry;

public sealed partial class CommitGraph
{
    // Date text extents of the rows painted last, relative to the row's left edge; recorded only for a DateTooltipFor.
    private readonly Dictionary<int, (float X, float Width)> _dateTexts = [];
    private Func<DateTimeOffset, string>? _dateFormatter;
    private Func<CommitGraphRow, string?>? _dateTooltipFor;
    private UnfadedTooltip? _dateTooltip;

    // The row the date tip is attached for, open, waiting or dismissed by a press; -1 while it is detached.
    private int _dateTooltipRow = -1;

    /// <summary>
    /// The text of the date column, from the row's own <see cref="CommitGraphRow.When"/> (convert it to the zone to
    /// show). Null, a null result or a hook that throws paints the local time as "04 Oct 2026 20:53". With
    /// <see cref="MeasureColumns"/> the column fits the wider of this text and that one for a sample date.
    ///
    /// <para>
    /// It is asked at paint time, for painted rows only. Dates that are ages change with the clock and not with the
    /// rows: call <see cref="InvalidateDecorations"/> when they do. A row under the pointer repaints alone, so take
    /// every age from one "now" that moves with that call.
    /// </para>
    /// </summary>
    public Func<DateTimeOffset, string>? DateFormatter
    {
        get => _dateFormatter;
        set
        {
            _dateFormatter = value;
            Invalidate();
        }
    }

    /// <summary>
    /// The tool tip of a row's date, such as the exact time behind an age, or null or empty for none. It shows over the
    /// date's text only, after the pointer has rested there as long as any <see cref="Tooltip"/> asks for, and goes when
    /// the pointer leaves the text, on a press, on a scroll and with the row. Null (the default) shows none.
    ///
    /// <para>
    /// It is asked when the pointer comes over a date and, while it rests there, on every repaint, so an open tip
    /// follows <see cref="InvalidateDecorations"/>.
    /// </para>
    /// </summary>
    public Func<CommitGraphRow, string?>? DateTooltipFor
    {
        get => _dateTooltipFor;
        set
        {
            _dateTooltipFor = value;
            Invalidate();
        }
    }

    internal Tooltip? DateTooltipForTest => _dateTooltip;

    private string DateText(DateTimeOffset when) => Ask(_dateFormatter, when) ?? FormatDate(when, TimeZoneInfo.Local);

    private float MeasureDateColumn(IDrawingContext ctx, ThemeTokens tokens)
    {
        var sample = new DateTimeOffset(2026, 12, 28, 23, 58, 0, TimeSpan.Zero);
        var width = Measure(FormatDate(sample, TimeZoneInfo.Utc));
        return Ask(_dateFormatter, sample) is { } formatted ? MathF.Max(width, Measure(formatted)) : width;

        float Measure(string text) => ThemeRenderer.MeasureText(ctx, text, tokens.FontSizeSmall, tokens.FontWeightNormal).Width;
    }

    private void PaintDate(
        IDrawingContext ctx,
        ThemeTokens tokens,
        int index,
        float left,
        float top,
        ColumnLayout columns,
        float fontSize
    )
    {
        var text = DateText(_rows[index].When);
        var width = columns.DateRight - columns.DateX;
        ThemeRenderer.DrawText(
            ctx,
            text,
            tokens.ForegroundMuted,
            left + columns.DateX,
            top,
            width,
            RowHeight,
            fontSize,
            tokens.FontWeightNormal,
            hAlign: 2,
            vAlign: 1,
            trim: true
        );
        if (_dateTooltipFor is null)
            return;
        var textWidth = MathF.Min(width, ThemeRenderer.MeasureText(ctx, text, fontSize, tokens.FontWeightNormal).Width);
        _dateTexts[index] = (columns.DateRight - textWidth, textWidth);
    }

    // The row whose painted date text is under the pointer, or -1. Its height is a badge's, which holds the text's line.
    private int DateTextRowAt(int row, float x, float y)
    {
        if (row < 0 || !_dateTexts.TryGetValue(row, out var bounds))
            return -1;
        var content = Content;
        var top = content.Y + row * RowHeight - _offset + (RowHeight - BadgeHeight) / 2f;
        var left = content.X + bounds.X;
        return y >= top && y < top + BadgeHeight && x >= left && x < left + bounds.Width ? row : -1;
    }

    // One tip for every date: it is attached for the date under the pointer, waits its dwell there, and is detached,
    // which closes it, as the pointer leaves that text.
    private void SyncDateTooltip(int row, int x, int y)
    {
        var target = DateTextRowAt(row, x, y);
        if (target == _dateTooltipRow)
            return;
        CloseDateTooltip();
        if (target < 0)
            return;
        // A warm tip opens at once, and a popup needs a shown window (the TreeView.RowTooltipWithoutWindowForTest rule).
        if (!HwndFreeTooltipForTest && (OwnerWindow ?? FindOwnerWindow()) is not { Handle: not 0 })
            return;
        if (Ask(_dateTooltipFor, _rows[target]) is not { Length: > 0 } text)
            return;

        var tip = PointDateTooltip(target, text);
        tip.Target = this;
        tip.BeginHover(); // attached under the pointer: its MouseEntered has already passed
    }

    private UnfadedTooltip PointDateTooltip(int row, string text)
    {
        _dateTooltip ??= new UnfadedTooltip { AnchorToCursor = false, HwndFreeOpenForTest = HwndFreeTooltipForTest };
        _dateTooltipRow = row;
        _dateTooltip.Text = text;
        var bounds = _dateTexts[row];
        var content = Content;
        _dateTooltip.AnchorRect = new Rectangle(
            (int)(content.X + bounds.X),
            (int)(content.Y + row * RowHeight - _offset + (RowHeight - BadgeHeight) / 2f),
            (int)MathF.Ceiling(bounds.Width),
            (int)BadgeHeight
        );
        return _dateTooltip;
    }

    // After a paint: the tip goes when its date or its text is gone from under the pointer, and takes a changed text.
    // An open popup never reads its text again, so it opens anew; one still waiting, or dismissed by a press, does not.
    private void RefreshDateTooltip()
    {
        if (_dateTooltipRow < 0)
            return;
        var row = _pointer is { } pointer ? DateTextRowAt(_dateTooltipRow, pointer.X, pointer.Y) : -1;
        if (row < 0 || Ask(_dateTooltipFor, _rows[row]) is not { Length: > 0 } text)
        {
            CloseDateTooltip();
            return;
        }
        if (text == _dateTooltip!.Text)
            return;
        // Assigning Target would stop the dwell, so only an open tip is detached.
        if (!_dateTooltip.IsOpen)
        {
            PointDateTooltip(row, text);
            return;
        }
        _dateTooltip.Target = null;
        var tip = PointDateTooltip(row, text);
        tip.Target = this;
        tip.IsOpen = true;
    }

    private void CloseDateTooltip()
    {
        _dateTooltipRow = -1;
        if (_dateTooltip is not null)
            _dateTooltip.Target = null;
    }

    protected override void OnDisabled()
    {
        base.OnDisabled();
        CloseDateTooltip(); // a disabled control hears no leave, and the dwell would go on
    }
}
