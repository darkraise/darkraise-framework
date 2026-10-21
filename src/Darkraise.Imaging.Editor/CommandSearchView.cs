using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// The command search (spec §8.1): a card at the top centre of the canvas overlay, a field over the ranked results.
/// It lives in the overlay rather than in a popup window, so a capture of the window shows it and a test drives it
/// without one. Up and Down move, Enter runs, Escape closes; the workspace routes those keys here while it is open.
/// </summary>
public sealed class CommandSearchView : IDisposable
{
    private const int MaxRows = 12;
    private const int VkReturn = 0x0D;
    private const int VkEscape = 0x1B;
    private const int VkUp = 0x26;
    private const int VkDown = 0x28;

    private readonly Func<ImmutableArray<CommandSearchEntry>> _collect;
    private readonly Func<ImmutableArray<string>> _recent;
    private readonly Action<string> _remember;
    private readonly Action _returnFocus;
    private readonly Action<string, Exception> _onFault;
    private readonly TextBox _field;
    private readonly StackPanel _list;
    private readonly List<CommandSearchRow> _rows = [];
    private ImmutableArray<CommandSearchEntry> _entries = [];
    private ImmutableArray<CommandSearchResult> _results = [];
    private string? _rankedQuery;
    private int _selected = -1;
    private bool _disposed;

    internal CommandSearchView(
        Func<ImmutableArray<CommandSearchEntry>> collect,
        Func<ImmutableArray<string>> recent,
        Action<string> remember,
        Action returnFocus,
        Action<string, Exception> onFault
    )
    {
        _collect = collect;
        _recent = recent;
        _remember = remember;
        _returnFocus = returnFocus;
        _onFault = onFault;

        var tokens = ThemeManager.Current;
        _field = new TextBox { Name = "command-search-field", Placeholder = "Search commands, tools and adjustments" };
        _field.TextChanged += _ => Requery();
        _field.Submitted += () => _ = RunSelectedAsync();
        _field.Cancelled += Close;
        _field.FocusLost += Close;
        // The field's native EDIT has keyboard focus while the card is open, so Up and Down reach its subclass and
        // never the window's preview that routes the workspace's keys here; the EDIT keeps every other key.
        _field.KeyInterceptor = vk => vk is VkUp or VkDown && HandleKey(new KeyChord(vk, false, false, false));
        _list = new StackPanel { Gap = StackGap.None };
        Root = new StackPanel
        {
            Name = "command-search",
            Gap = StackGap.Xs,
            Surface = SurfaceLevel.Overlay,
            ShowBorder = true,
            CornerRadius = tokens.RadiusMd,
            Padding = new Padding(tokens.SpacingSm),
            Width = EditorMetrics.SearchWidth,
            Visible = false,
        };
        Root.Add(BuildHeader(tokens));
        Root.Add(_list);
        Root.Add(BuildFooter());
    }

    private Panel BuildHeader(ThemeTokens tokens)
    {
        var dock = new DockLayout();
        var header = new Panel { Layout = dock };
        var glyph = new Icon
        {
            Kind = IconKind.Search,
            IconSize = EditorMetrics.Glyph,
            Color = ThemeColor.Muted,
            IsHitTestVisible = false,
            Margin = new Margin(tokens.SpacingSm, 0, tokens.SpacingXs, 0),
        };
        header.Add(glyph);
        dock.SetDockPosition(glyph, DockPosition.Left);
        header.Add(_field);
        dock.SetDockPosition(_field, DockPosition.Fill);
        return header;
    }

    private static Inline BuildFooter()
    {
        var tokens = ThemeManager.Current;
        var footer = new Inline { Gap = StackGap.Xs, Margin = new Margin(tokens.SpacingSm, tokens.SpacingXs, 0, 0) };
        AddHint(footer, ["↑", "↓"], "move", 0);
        AddHint(footer, ["Enter"], "run", tokens.SpacingSm);
        AddHint(footer, ["Esc"], "close", tokens.SpacingSm);
        return footer;
    }

    private static void AddHint(Inline footer, string[] keys, string verb, int leadingGap)
    {
        for (int i = 0; i < keys.Length; i++)
            footer.Add(
                new Kbd
                {
                    Text = keys[i],
                    Size = Kbd.KbdSize.Sm,
                    Margin = new Margin(i == 0 ? leadingGap : 0, 0, 0, 0),
                }
            );
        footer.Add(
            new Label
            {
                Text = verb,
                TextColor = ThemeColor.Muted,
                FontSizeKind = FontSize.Caption,
            }
        );
    }

    /// <summary>The card, for the workspace to add to the canvas overlay and place.</summary>
    public StackPanel Root { get; }

    /// <summary>Whether the search is showing.</summary>
    public bool IsOpen => Root.Visible;

    /// <summary>The text in the field. Setting it ranks the results again, as typing does.</summary>
    public string Query
    {
        get => _field.Text;
        set
        {
            _field.Text = value ?? "";
            Requery();
        }
    }

    internal ImmutableArray<CommandSearchResult> Results => _results;

    internal int SelectedIndex => _selected;

    /// <summary>Opens the search with an empty field over what can run right now, and puts the keyboard in the field.</summary>
    public void Open()
    {
        _entries = _collect();
        _rankedQuery = null;
        _field.Text = "";
        Root.Visible = true;
        Requery();
        for (var ancestor = Root.Parent; ancestor is not null; ancestor = ancestor.Parent)
            if (ancestor is Window window)
            {
                window.SetFocus(_field);
                break;
            }
    }

    /// <summary>Closes the search and hands the keyboard back to the canvas. Does nothing while closed.</summary>
    public void Close()
    {
        if (!IsOpen)
            return;
        Root.Visible = false;
        _returnFocus();
    }

    /// <summary>
    /// Hides the card without handing the keyboard back, and disposes it with its field and list. For a workspace
    /// being torn down: the canvas the keyboard would go back to is going too.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        // Hidden first, so the field's focus loss on the way out finds the card closed and returns no focus.
        Root.Visible = false;
        Root.Dispose();
        // Idempotent: Root has disposed both as its children.
        _field.Dispose();
        _list.Dispose();
    }

    /// <summary>
    /// The keys the search answers while it is open: Up and Down move, Enter runs, Escape closes. False for any other
    /// key, a key with Ctrl or Alt, and every key while closed, so the workspace's shortcuts see it instead.
    /// </summary>
    public bool HandleKey(KeyChord chord)
    {
        if (!IsOpen || chord.Ctrl || chord.Alt)
            return false;
        switch (chord.KeyCode)
        {
            case VkUp:
                Move(-1);
                return true;
            case VkDown:
                Move(1);
                return true;
            case VkReturn:
                _ = RunSelectedAsync();
                return true;
            case VkEscape:
                Close();
                return true;
            default:
                return false;
        }
    }

    private void Requery()
    {
        string query = _field.Text;
        if (!IsOpen || query == _rankedQuery)
            return;
        _rankedQuery = query;
        _results = CommandSearchModel.Rank(query, _entries, _recent());
        _selected = _results.IsEmpty ? -1 : 0;
        Rebuild();
    }

    private void Rebuild()
    {
        foreach (var child in _list.Children.ToArray())
            _list.Remove(child);
        _rows.Clear();

        CommandSearchGroup? group = null;
        for (int i = 0; i < _results.Length && i < MaxRows; i++)
        {
            var result = _results[i];
            if (result.Group != group)
            {
                group = result.Group;
                _list.Add(
                    new Label
                    {
                        Text = HeaderFor(result.Group),
                        TextColor = ThemeColor.Subtle,
                        FontSizeKind = FontSize.Caption,
                        IsHitTestVisible = false,
                    }
                );
            }
            int index = i;
            var row = new CommandSearchRow(result) { IsSelected = i == _selected };
            row.Click += () =>
            {
                Select(index);
                _ = RunSelectedAsync();
            };
            row.MouseEntered += () => Select(index);
            _rows.Add(row);
            _list.Add(row);
        }

        (Root.Parent as ContainerControl)?.PerformLayout();
    }

    private static string HeaderFor(CommandSearchGroup group) =>
        group switch
        {
            CommandSearchGroup.Recent => "RECENT",
            CommandSearchGroup.Adjustments => "ADJUSTMENTS",
            CommandSearchGroup.Tools => "TOOLS",
            _ => "COMMANDS",
        };

    private void Move(int delta)
    {
        int count = Math.Min(_results.Length, MaxRows);
        if (count == 0)
            return;
        Select(((_selected < 0 ? 0 : _selected) + delta + count) % count);
    }

    private void Select(int index)
    {
        if (index == _selected)
            return;
        _selected = index;
        for (int i = 0; i < _rows.Count; i++)
            _rows[i].IsSelected = i == index;
    }

    private async Task RunSelectedAsync()
    {
        if (!IsOpen || _selected < 0 || _selected >= _results.Length)
            return;
        var entry = _results[_selected].Entry;
        Close();
        _remember(entry.Key);
        try
        {
            await entry.Run().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            // The card's call sites discard this Task, so a fault must be surfaced here or it is lost.
            _onFault(entry.Title, ex);
        }
    }
}

/// <summary>One result: its title with the matched letters bold, its menu path in the subtle ink, its chord at the right.</summary>
internal sealed class CommandSearchRow : Control
{
    private const byte SelectedFillAlpha = 0x33;
    private const int PathLinePadding = 2;

    private bool _isSelected;

    public CommandSearchRow(CommandSearchResult result)
    {
        Result = result;
        Cursor = CursorType.Hand;
    }

    public CommandSearchResult Result { get; }

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value)
                return;
            _isSelected = value;
            Invalidate();
        }
    }

    internal void PaintForTest(IDrawingContext ctx, Rectangle area) => OnPaintContent(ctx, area);

    public override Size MeasureOverride(Size available) =>
        new(
            available.Width is > 0 and < int.MaxValue ? available.Width : EditorMetrics.SearchWidth,
            Result.Entry.Path is null ? Tokens.ControlHeight : Tokens.CellLg
        );

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
    {
        var tokens = Tokens;
        if (_isSelected)
            ctx.FillRoundedRect(
                contentArea.X,
                contentArea.Y,
                contentArea.Width,
                contentArea.Height,
                tokens.RadiusSm,
                tokens.Primary.Base.WithAlpha(SelectedFillAlpha)
            );

        float inset = tokens.SpacingSm;
        float right = contentArea.X + contentArea.Width - inset;
        if (Result.Entry.Chord is { } chord)
        {
            var (chordWidth, _) = ThemeRenderer.MeasureText(ctx, chord, tokens.FontSizeSm);
            ThemeRenderer.DrawText(
                ctx,
                chord,
                tokens.ForegroundMuted,
                right - chordWidth,
                contentArea.Y,
                chordWidth,
                contentArea.Height,
                fontSize: tokens.FontSizeSm,
                vAlign: 1
            );
            right -= chordWidth + inset;
        }

        float x = contentArea.X + inset;
        var titleArea = contentArea;
        if (Result.Entry.Path is { } path)
        {
            int line = (contentArea.Height - 2 * PathLinePadding) / 2;
            titleArea = new Rectangle(contentArea.X, contentArea.Y + PathLinePadding, contentArea.Width, line);
            DrawRun(
                ctx,
                path,
                x,
                right,
                new Rectangle(contentArea.X, titleArea.Y + line, contentArea.Width, line),
                bold: false,
                tokens.ForegroundSubtle,
                tokens.FontSizeSm
            );
        }
        string title = Result.Entry.Title;
        int cursor = 0;
        foreach (var range in Result.Bold)
        {
            x = DrawRun(ctx, title[cursor..range.Start], x, right, titleArea, bold: false, tokens.Foreground);
            x = DrawRun(ctx, title.Substring(range.Start, range.Length), x, right, titleArea, bold: true, tokens.Foreground);
            cursor = range.Start + range.Length;
        }
        DrawRun(ctx, title[cursor..], x, right, titleArea, bold: false, tokens.Foreground);
    }

    private static float DrawRun(
        IDrawingContext ctx,
        string text,
        float x,
        float right,
        Rectangle area,
        bool bold,
        Color color,
        float? size = null
    )
    {
        if (text.Length == 0 || x >= right)
            return x;
        var tokens = Tokens;
        float fontSize = size ?? tokens.FontSizeMd;
        int weight = bold ? tokens.FontWeightBold : tokens.FontWeightNormal;
        ThemeRenderer.DrawText(
            ctx,
            text,
            color,
            x,
            area.Y,
            right - x,
            area.Height,
            fontSize: fontSize,
            fontWeight: weight,
            vAlign: 1,
            trim: true
        );
        return x + ThemeRenderer.MeasureText(ctx, text, fontSize, weight).Width;
    }
}
