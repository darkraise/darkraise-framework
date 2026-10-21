namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>The full-window layer the palette shows: a scrim, and a card holding the search field and rows.</summary>
internal sealed class CommandPaletteOverlay : ContainerControl
{
    internal const int CardWidth = 640;
    internal const int MaxCardHeight = 420;
    private const float ScrimBlur = 8f;

    private readonly CommandPaletteSession _session;
    private readonly Action<CommandPaletteItem> _choose;
    private readonly Action _close;

    internal CommandPaletteOverlay(CommandPaletteSession session, Action<CommandPaletteItem> choose, Action close)
    {
        _session = session;
        _choose = choose;
        _close = close;
        Search = new TextBox { PlaceholderWhileFocused = true };
        // The field re-raises TextChanged with unchanged text after an intercepted arrow key; rebuilding the
        // rows then would put the highlight back on the first row.
        Search.TextChanged += text =>
        {
            if (text != _session.Query)
                _session.SetQuery(text);
        };
        Search.Submitted += ChooseHighlighted;
        Search.KeyInterceptor = Intercept;
        List = new CommandPaletteList(row => _choose(row.Item));
        Add(Search);
        Add(List);
        _session.Changed += OnSessionChanged;
    }

    internal TextBox Search { get; }

    internal CommandPaletteList List { get; }

    internal override bool IsTopmostOverlay => true;

    private static int SearchBand => Tokens.Cell + 2 * Tokens.SpacingSm;

    private bool Intercept(int vk) =>
        vk switch
        {
            VirtualKeys.Up => List.Move(-1),
            VirtualKeys.Down => List.Move(1),
            VirtualKeys.Prior => List.Page(-1),
            VirtualKeys.Next => List.Page(1),
            _ => false,
        };

    private void ChooseHighlighted()
    {
        if (List.HighlightedRow is { } row)
            _choose(row.Item);
    }

    private void OnSessionChanged()
    {
        Search.Placeholder = _session.ActiveSource?.Placeholder ?? "";
        List.SetRows(_session.Rows, _session.Status);
        PerformLayout();
        Invalidate();
    }

    protected internal override bool OnKeyDown(int keyCode)
    {
        if (keyCode == VirtualKeys.Escape)
        {
            _close();
            return true;
        }
        return base.OnKeyDown(keyCode);
    }

    protected internal override void OnMouseDown(MouseButton button, int x, int y)
    {
        base.OnMouseDown(button, x, y);
        var card = CardRect();
        if (x < card.X || x >= card.X + card.Width || y < card.Y || y >= card.Y + card.Height)
            _close();
    }

    internal Rectangle CardRect()
    {
        int width = Math.Min(CardWidth, Math.Max(0, Width - 2 * Tokens.SpacingLg));
        int listHeight = Math.Min(List.DesiredHeight, MaxCardHeight - SearchBand);
        return new Rectangle((Width - width) / 2, (int)(Height * 0.2f), width, SearchBand + listHeight);
    }

    public override void PerformLayout()
    {
        if (Width <= 0 || Height <= 0)
            return;
        var card = CardRect();
        int pad = Tokens.SpacingSm;
        Search.ArrangeOverride(new Rectangle(card.X + pad, card.Y + pad, card.Width - 2 * pad, Tokens.Cell));
        int top = card.Y + SearchBand;
        List.ArrangeOverride(new Rectangle(card.X, top, card.Width, card.Y + card.Height - top));
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        ctx.FillRoundedRectBackdropBlur(
            0,
            0,
            Width,
            Height,
            Graphics.CornerRadius.Zero,
            ScrimBlur,
            ThemeTokens.ScrimModalBackdrop
        );
        var card = CardRect();
        ctx.FillRoundedRectWithBorder(
            card.X,
            card.Y,
            card.Width,
            card.Height,
            Tokens.RadiusLg,
            Tokens.SurfaceRaised,
            Tokens.Border,
            1f
        );
        ctx.DrawLine(card.X, card.Y + SearchBand, card.X + card.Width, card.Y + SearchBand, Tokens.BorderSubtle, 1f);
    }
}

/// <summary>The palette's rows: group headers, highlight, match spans, detail and shortcut text.</summary>
internal sealed class CommandPaletteList : Control
{
    private const float IconSize = 16f;

    private readonly Action<CommandPaletteRow> _choose;
    private IReadOnlyList<CommandPaletteRow> _rows = [];
    private string _status = "";
    private int _highlight = -1;
    private int _scrollY;

    internal CommandPaletteList(Action<CommandPaletteRow> choose) => _choose = choose;

    internal CommandPaletteRow? HighlightedRow => _highlight >= 0 && _highlight < _rows.Count ? _rows[_highlight] : null;

    private static int RowHeight => Tokens.Cell;

    private static int HeaderHeight => Tokens.CellSm;

    private int StatusHeight => _status.Length > 0 ? Tokens.CellSm : 0;

    private int HeightOf(int index) => RowHeight + (_rows[index].GroupHeader is null ? 0 : HeaderHeight);

    private int TopOf(int index)
    {
        int y = StatusHeight;
        for (int i = 0; i < index; i++)
            y += HeightOf(i);
        return y;
    }

    internal int DesiredHeight => TopOf(_rows.Count) + Tokens.SpacingXs;

    internal int VisibleRowCount => Math.Max(1, (Height - StatusHeight) / RowHeight);

    internal void SetRows(IReadOnlyList<CommandPaletteRow> rows, string status)
    {
        _rows = rows;
        _status = status;
        _highlight = rows.Count > 0 ? 0 : -1;
        _scrollY = 0;
        Invalidate();
    }

    internal bool Move(int delta)
    {
        if (_rows.Count == 0)
            return true;
        _highlight = ((_highlight + delta) % _rows.Count + _rows.Count) % _rows.Count;
        EnsureVisible();
        Invalidate();
        return true;
    }

    internal bool Page(int direction)
    {
        if (_rows.Count == 0)
            return true;
        int visible = Math.Max(RowHeight, Height - StatusHeight);
        int next = Math.Max(0, _highlight);
        int used = 0;
        while (next + direction >= 0 && next + direction < _rows.Count)
        {
            used += HeightOf(next + direction);
            if (used > visible)
                break;
            next += direction;
        }
        if (next == _highlight)
            next = Math.Clamp(_highlight + direction, 0, _rows.Count - 1);
        _highlight = next;
        EnsureVisible();
        Invalidate();
        return true;
    }

    private void EnsureVisible()
    {
        int top = TopOf(_highlight);
        int bottom = top + HeightOf(_highlight);
        if (top - StatusHeight < _scrollY)
            _scrollY = Math.Max(0, top - StatusHeight);
        else if (bottom > _scrollY + Height)
            _scrollY = bottom - Height;
    }

    private int RowAt(int y)
    {
        if (y < StatusHeight)
            return -1;
        int at = y + _scrollY;
        for (int i = 0; i < _rows.Count; i++)
        {
            int top = TopOf(i) + (_rows[i].GroupHeader is null ? 0 : HeaderHeight);
            if (at >= top && at < top + RowHeight)
                return i;
        }
        return -1;
    }

    protected internal override void OnMouseMove(int x, int y)
    {
        base.OnMouseMove(x, y);
        int row = RowAt(y);
        if (row >= 0 && row != _highlight)
        {
            _highlight = row;
            Invalidate();
        }
    }

    protected internal override void OnMouseUp(MouseButton button, int x, int y)
    {
        base.OnMouseUp(button, x, y);
        int row = RowAt(y);
        if (button == MouseButton.Left && row >= 0)
            _choose(_rows[row]);
    }

    protected internal override bool OnMouseWheel(in MouseWheelInput e)
    {
        int max = Math.Max(0, DesiredHeight - Height);
        _scrollY = Math.Clamp(_scrollY - Math.Sign(e.Delta) * RowHeight, 0, max);
        Invalidate();
        return true;
    }

    protected internal override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var state = ctx.SaveState();
        ctx.SetClip(0, 0, Width, Height);
        int pad = Tokens.SpacingMd;

        if (_status.Length > 0)
            ThemeRenderer.DrawText(
                ctx,
                _status,
                Tokens.ForegroundMuted,
                pad,
                0,
                Width - 2 * pad,
                StatusHeight,
                Tokens.FontSizeCaption,
                Tokens.FontWeightNormal,
                hAlign: 0,
                vAlign: 1,
                trim: true
            );

        ctx.SetClip(0, StatusHeight, Width, Height - StatusHeight);
        for (int i = 0; i < _rows.Count; i++)
        {
            int y = TopOf(i) - _scrollY;
            if (y + HeightOf(i) <= 0)
                continue;
            if (y >= Height)
                break;

            var row = _rows[i];
            if (row.GroupHeader is { } header)
            {
                ThemeRenderer.DrawText(
                    ctx,
                    header,
                    Tokens.ForegroundSubtle,
                    pad,
                    y,
                    Width - 2 * pad,
                    HeaderHeight,
                    Tokens.FontSizeCaption,
                    Tokens.FontWeightNormal,
                    hAlign: 0,
                    vAlign: 1,
                    trim: true
                );
                y += HeaderHeight;
            }

            if (i == _highlight)
                ctx.FillRoundedRect(
                    Tokens.SpacingXs,
                    y,
                    Width - 2 * Tokens.SpacingXs,
                    RowHeight,
                    Tokens.RadiusSm,
                    Tokens.Surface3
                );

            float x = pad;
            if (row.Item.Icon is { } icon)
            {
                IconPainter.Stroke(ctx, icon, x, y + (RowHeight - IconSize) / 2f, IconSize, Tokens.ForegroundMuted);
                x += IconSize + Tokens.SpacingSm;
            }

            float right = Width - pad;
            if (row.Item.Shortcut is { Length: > 0 } shortcut)
            {
                float shortcutWidth = ThemeRenderer.MeasureText(ctx, shortcut, Tokens.FontSizeSm).Width;
                ThemeRenderer.DrawText(
                    ctx,
                    shortcut,
                    Tokens.ForegroundMuted,
                    right - shortcutWidth,
                    y,
                    shortcutWidth,
                    RowHeight,
                    Tokens.FontSizeSm,
                    Tokens.FontWeightNormal,
                    hAlign: 2,
                    vAlign: 1
                );
                right -= shortcutWidth + Tokens.SpacingMd;
            }

            float labelWidth = ThemeRenderer.MeasureText(ctx, row.Item.Label, Tokens.FontSizeMd).Width;
            float labelRight = Math.Min(right, x + labelWidth);
            HighlightPainter.Paint(
                ctx,
                row.Item.Label,
                row.Spans,
                new Rectangle((int)x, y, Math.Max(0, (int)(labelRight - x)), RowHeight),
                Tokens.Foreground,
                Tokens.Primary.Base,
                Tokens.FontSizeMd
            );

            if (row.Item.Detail is { Length: > 0 } detail)
            {
                float detailX = labelRight + Tokens.SpacingSm;
                if (right - detailX > 0)
                    ThemeRenderer.DrawText(
                        ctx,
                        detail,
                        Tokens.ForegroundMuted,
                        detailX,
                        y,
                        right - detailX,
                        RowHeight,
                        Tokens.FontSizeSm,
                        Tokens.FontWeightNormal,
                        hAlign: 0,
                        vAlign: 1,
                        trim: true
                    );
            }
        }
        ctx.RestoreState(state);
    }

    internal IReadOnlyList<CommandPaletteRow> RowsForTest => _rows;

    internal string StatusForTest => _status;

    internal int HighlightedIndexForTest => _highlight;

    internal int VisibleRowCountForTest => VisibleRowCount;

    internal int StatusHeightForTest => StatusHeight;

    internal int RowAtForTest(int y) => RowAt(y);
}
