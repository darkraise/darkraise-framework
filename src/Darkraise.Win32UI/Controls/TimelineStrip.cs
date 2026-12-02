namespace Darkraise.Win32UI.Controls;

using System.Globalization;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// A one-line timeline of dated items: a tick per item along a month axis, labelled under the axis, with the selected
/// item marked in the accent colour. A click or drag selects the item nearest by date; Left and Right step through
/// the items.
/// </summary>
public sealed class TimelineStrip : Control
{
    // Ticks whose positions are closer than this merge into one taller tick.
    private const int MergeDistance = 2;

    private IReadOnlyList<DateTimeOffset> _items = [];
    private int _selectedIndex = -1;
    private bool _dragging;

    public TimelineStrip()
    {
        Focusable = true;
        Height = StripHeight;
    }

    private static int StripHeight => Tokens.Cell + 8;

    /// <summary>The items, oldest first. Setting them selects the last one, or nothing when there are none.</summary>
    public IReadOnlyList<DateTimeOffset> Items
    {
        get => _items;
        set
        {
            _items = value ?? [];
            Invalidate();
            SelectedIndex = _items.Count - 1;
        }
    }

    /// <summary>The selected item's index in <see cref="Items"/>, or -1 when there are no items.</summary>
    public int SelectedIndex
    {
        get => _selectedIndex;
        set
        {
            int clamped = _items.Count == 0 ? -1 : Math.Clamp(value, 0, _items.Count - 1);
            if (clamped == _selectedIndex)
                return;
            _selectedIndex = clamped;
            Invalidate();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public event EventHandler? SelectionChanged;

    /// <summary>The drawn ticks, left to right: each tick's X and height.</summary>
    internal IReadOnlyList<(int X, int Height)> TickLayout => ComputeTicks().Select(t => (t.X, t.Height)).ToList();

    private readonly record struct Axis(DateTimeOffset Start, DateTimeOffset End, int Left, int Right)
    {
        public int XOf(DateTimeOffset when) =>
            Left + (int)Math.Round((when - Start).Ticks / (double)(End - Start).Ticks * (Right - Left));

        public DateTimeOffset TimeAt(int x) =>
            Start
            + TimeSpan.FromTicks(
                (long)((Math.Clamp(x, Left, Right) - Left) / (double)Math.Max(1, Right - Left) * (End - Start).Ticks)
            );
    }

    private Axis? CurrentAxis()
    {
        if (_items.Count == 0)
            return null;
        var first = _items.Min();
        var last = _items.Max();
        var start = new DateTimeOffset(first.Year, first.Month, 1, 0, 0, 0, first.Offset);
        var end = new DateTimeOffset(last.Year, last.Month, 1, 0, 0, 0, last.Offset).AddMonths(1);
        int inset = Tokens.SpacingSm;
        return new Axis(start, end, inset, Math.Max(inset + 1, Width - inset));
    }

    // The band ticks stand in, above the axis; the month labels sit below it.
    private int AxisY => Height / 2;

    private int TickBand => Math.Max(1, AxisY - Tokens.SpacingXs);

    private List<(int X, int Height, List<int> Items)> ComputeTicks()
    {
        var ticks = new List<(int X, int Height, List<int> Items)>();
        if (CurrentAxis() is not { } axis)
            return ticks;
        var order = Enumerable.Range(0, _items.Count).OrderBy(i => axis.XOf(_items[i])).ThenBy(i => i).ToList();
        foreach (int i in order)
        {
            int x = axis.XOf(_items[i]);
            if (ticks.Count > 0 && x - ticks[^1].X < MergeDistance)
                ticks[^1].Items.Add(i);
            else
                ticks.Add((x, 0, [i]));
        }
        int single = Math.Max(1, TickBand / 3);
        for (int t = 0; t < ticks.Count; t++)
            ticks[t] = ticks[t] with { Height = Math.Min(TickBand, single * ticks[t].Items.Count) };
        return ticks;
    }

    private int NearestItem(int x)
    {
        if (CurrentAxis() is not { } axis)
            return -1;
        var when = axis.TimeAt(x);
        int best = 0;
        for (int i = 1; i < _items.Count; i++)
            if ((_items[i] - when).Duration() < (_items[best] - when).Duration())
                best = i;
        return best;
    }

    protected internal override void OnThemeChanged()
    {
        base.OnThemeChanged();
        Height = StripHeight;
        Invalidate();
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        if (button != MouseButton.Left || !Enabled || _items.Count == 0)
            return;
        _dragging = true;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.Capture(this);
        SelectedIndex = NearestItem(x);
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        if (_dragging)
            SelectedIndex = NearestItem(x);
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        if (button != MouseButton.Left || !_dragging)
            return;
        _dragging = false;
        if (IsVisualNode)
            (OwnerWindow ?? FindOwnerWindow())?.InputRouter?.ReleaseCapture();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (_items.Count > 0 && keyCode is VirtualKeys.Left or VirtualKeys.Right)
        {
            SelectedIndex += keyCode == VirtualKeys.Left ? -1 : 1;
            return true;
        }
        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        // With no item there is nothing of its own to ring, so the control's whole box shows the ring.
        if (_items.Count == 0 && IsFocusVisible)
            VisualTreeRenderer.PaintFocusRing(
                ctx,
                Width,
                Height,
                new BoxStyle { FocusRing = FocusRing.Default(Tokens), Radius = new CornerRadius(Tokens.RadiusSm) }
            );
        if (CurrentAxis() is not { } axis)
            return;
        int axisY = AxisY;
        ctx.DrawLine(axis.Left, axisY, axis.Right, axisY, Tokens.Border);

        PaintLabels(ctx, axis, axisY);

        foreach (var tick in ComputeTicks())
            ctx.FillRectangle(tick.X, axisY - tick.Height, 1, tick.Height, Tokens.ForegroundMuted);

        if (_selectedIndex >= 0)
        {
            int x = axis.XOf(_items[_selectedIndex]);
            int band = TickBand;
            ctx.FillRectangle(x - 1, axisY - band, 3, band + 1, Tokens.Primary.Base);
            if (IsFocusVisible)
            {
                var ring = FocusRing.Default(Tokens);
                VisualTreeRenderer.PaintFocusRingAt(
                    ctx,
                    x - 3,
                    axisY - band - 2,
                    7,
                    band + 5,
                    new CornerRadius(Tokens.RadiusSm),
                    ring,
                    ring.Width
                );
            }
        }
    }

    // Month labels, thinned to quarters and then years when neighbours would overlap.
    private void PaintLabels(IDrawingContext ctx, Axis axis, int axisY)
    {
        float size = Tokens.FontSizeSm;
        int gap = Tokens.SpacingSm;
        int top = axisY + Tokens.SpacingXs;
        int bandHeight = Math.Max(1, Height - top);
        foreach (int step in (int[])[1, 3, 12])
        {
            var labels = new List<(int X, string Text, float Width)>();
            for (var month = axis.Start; month < axis.End; month = month.AddMonths(1))
            {
                if ((month.Month - 1) % step != 0)
                    continue;
                string text =
                    step == 12 || month.Month == 1
                        ? month.ToString("yyyy", CultureInfo.CurrentCulture)
                        : month.ToString("MMM", CultureInfo.CurrentCulture);
                labels.Add((axis.XOf(month), text, ThemeRenderer.MeasureText(ctx, text, size).Width));
            }
            bool fits = true;
            for (int i = 1; i < labels.Count && fits; i++)
                fits = labels[i - 1].X + labels[i - 1].Width + gap <= labels[i].X;
            if (!fits && step != 12)
                continue;
            foreach (var label in labels)
                ThemeRenderer.DrawText(
                    ctx,
                    label.Text,
                    Tokens.ForegroundMuted,
                    label.X,
                    top,
                    label.Width + gap,
                    bandHeight,
                    fontSize: size
                );
            return;
        }
    }
}
