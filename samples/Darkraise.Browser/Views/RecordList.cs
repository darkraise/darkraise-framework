using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Browser.Views;

/// <summary>A row of a list: every text is safe to show.</summary>
/// <param name="Icon">Its icon.</param>
/// <param name="Title">What it is called.</param>
/// <param name="Detail">What stands below it, or beside it in a list of one line a row.</param>
/// <param name="Trailing">What stands at the end of the row.</param>
internal sealed record Record(IconKind Icon, string Title, string Detail, string Trailing = "")
{
    /// <summary>How far something is, from 0 to 1, as a line at the foot of the row; null for none.</summary>
    public double? Progress { get; init; }

    /// <summary>Whether the detail tells of a failure.</summary>
    public bool IsFailure { get; init; }

    /// <summary>Whether it is only a title over the rows below it, which nothing is done with.</summary>
    public bool IsHeading { get; init; }

    public string Spoken => string.Join(", ", new[] { Title, Detail, Trailing }.Where(text => text.Length > 0));
}

/// <summary>A list of records with an icon, two texts and a note at the end.</summary>
internal sealed class RecordList : Panel
{
    private const int Inset = 12;
    private const int IconSide = 16;
    private const int TrailingWidth = 132;

    private readonly bool _isCompact;
    private IReadOnlyList<Record> _records = [];

    public RecordList(string name, bool isCompact)
    {
        _isCompact = isCompact;
        List = new ListBox
        {
            AutomationName = name,
            ShowBorder = false,
            ActivateOnClick = true,
            ItemHeight = isCompact ? 32 : 52,
            ItemTemplate = Paint,
            SelectionMode = ListSelectionMode.One,
            IsItemHoverable = IsRow,
        };
        List.ItemActivated += index =>
        {
            if (IsRow(index))
                Activated?.Invoke(index);
        };
        Add(List);
    }

    /// <summary>Raised when the user chose a row, by a click or with Enter.</summary>
    public event Action<int>? Activated;

    internal ListBox List { get; }

    public IReadOnlyList<Record> Records => _records;

    /// <summary>What a right click and the menu key show for a row.</summary>
    public Func<int, IReadOnlyList<MenuItem>>? MenuOf
    {
        set =>
            List.ItemContextMenu = index =>
            {
                if (value is null || !IsRow(index))
                    return null;
                var menu = new ContextMenu();
                menu.Items.AddRange(value(index));
                return menu;
            };
    }

    public int SelectedIndex
    {
        get => List.SelectedIndex;
        set => List.SelectedIndex = value;
    }

    /// <summary>Shows other rows, one of them selected; -1 for none.</summary>
    public void Show(IReadOnlyList<Record> records, int selected)
    {
        _records = records;
        List.Items.Clear();
        List.Items.AddRange(records.Select(record => record.Spoken));
        List.SelectedIndex = selected;
        List.Invalidate();
    }

    /// <summary>Whether a row stands there that is no heading.</summary>
    public bool IsRow(int index) => index >= 0 && index < _records.Count && !_records[index].IsHeading;

    public int HeightOf(int count) => List.HeightForRows(count);

    private void Paint(IDrawingContext ctx, ListBoxItemContext row)
    {
        if (row.Index >= _records.Count)
            return;
        Record record = _records[row.Index];
        ThemeTokens tokens = row.Tokens;
        Rectangle at = row.Bounds;
        float x = at.X + Inset;
        if (record.IsHeading)
        {
            float width = at.Width - 2 * Inset;
            Text(ctx, record.Title, tokens.ForegroundMuted, x, at.Y + 12, width, at.Height - 12, tokens.FontSizeEmphasis, 0);
            return;
        }
        ListBoxItemContext.DrawIcon(
            ctx,
            record.Icon,
            x,
            at.Y + (at.Height - IconSide) / 2f,
            IconSide,
            record.IsFailure ? tokens.Destructive.Base : tokens.ForegroundMuted
        );
        x += IconSide + Inset;
        float end = at.X + at.Width - Inset;
        if (record.Trailing.Length > 0 && at.Width > 2 * TrailingWidth)
        {
            float from = end - TrailingWidth;
            Text(ctx, record.Trailing, tokens.ForegroundMuted, from, at.Y, TrailingWidth, at.Height, tokens.FontSizeSmall, 2);
            end = from - Inset;
        }
        Color detail = record.IsFailure ? tokens.Destructive.Base : tokens.ForegroundMuted;
        if (_isCompact)
        {
            float wanted = ThemeRenderer.MeasureText(ctx, record.Title, tokens.FontSizeBody, 0).Width + 1;
            float title = Math.Min(wanted, record.Detail.Length == 0 ? end - x : (end - x) * 0.6f);
            Text(ctx, record.Title, tokens.Foreground, x, at.Y, title, at.Height, tokens.FontSizeBody, 0);
            if (record.Detail.Length > 0)
                Text(
                    ctx,
                    record.Detail,
                    detail,
                    x + title + Inset,
                    at.Y,
                    end - x - title - Inset,
                    at.Height,
                    tokens.FontSizeSmall,
                    0
                );
            return;
        }
        float half = at.Height / 2f;
        Text(ctx, record.Title, tokens.Foreground, x, at.Y + 6, end - x, half - 6, tokens.FontSizeBody, 0);
        Text(ctx, record.Detail, detail, x, at.Y + half, end - x, half - 6, tokens.FontSizeSmall, 0);
        if (record.Progress is { } progress)
        {
            float y = at.Y + at.Height - 5;
            ctx.FillRoundedRect(x, y, end - x, 3, 1.5f, tokens.BorderSubtle);
            ctx.FillRoundedRect(x, y, (end - x) * (float)Math.Clamp(progress, 0, 1), 3, 1.5f, tokens.Primary.Base);
        }
    }

    private static void Text(
        IDrawingContext ctx,
        string text,
        Color color,
        float x,
        float y,
        float width,
        float height,
        float size,
        int align
    )
    {
        if (width > 0)
            ThemeRenderer.DrawText(ctx, text, color, x, y, width, height, size, 0, align, 1, wordWrap: false, trim: true);
    }
}
