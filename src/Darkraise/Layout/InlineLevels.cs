using System.Buffers;
using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Text.Unicode;

namespace Darkraise.Layout;

/// <summary>
/// Resolves the embedding level of each character of a block container's inline content (CSS Writing Modes 4 §2.4, UAX #9): each
/// stretch between forced breaks is a paragraph, and the inline boxes with a <c>unicode-bidi</c> of their own stand in it as the
/// control characters that mean the same.
/// </summary>
/// <remarks>
/// The control characters are in a buffer of this class alone, never in the content's text, whose places everything else goes by.
/// </remarks>
internal sealed class InlineLevels
{
    // UAX #9 ignores what is embedded deeper.
    private const int MostOpen = 125;

    // How many control characters there may be: the boxes around a paragraph are opened anew in each one. Once they are used up
    // the rest of the text is ordered without boxes.
    private const int ControlsPerCharacter = 4;
    private const int SpareControls = 64 * 1024;

    // Every character with a Bidi_Class of R or AL, or that embeds or overrides from right to left. Without one, all levels of a
    // paragraph from left to right are even and nothing moves.
    private static readonly SearchValues<char> RightToLeft = SearchValues.Create(RightToLeftCharacters());

    private static readonly SearchValues<char> Removed = SearchValues.Create(
        "\u00AD\u200B\u202A\u202B\u202C\u202D\u202E\u2060\u2061\u2062\u2063\u2064\uFEFF"
    );

    private readonly LayoutBox _container;
    private readonly string _text;
    private readonly List<InlineItem> _items;
    private readonly List<CharFlags> _flags;
    private readonly LayoutContext _context;
    private readonly byte[] _levels;
    private readonly byte _base;
    private readonly bool _isPlaintext;

    private readonly byte[] _itemLevels;

    // The paragraph being read: its characters among the control characters, and the place of each in the text; -1 for a control
    // or a block, and below it for an item without a character.
    private readonly List<char> _scratch = [];
    private readonly List<int> _places = [];

    // The boxes that are open, by item, and what opens and closes each one; empty for one that changes nothing.
    private readonly List<(int Item, string Open, string Close)> _open = [];

    // The items at which boxes start in the paragraph, and those at which ones with control characters end, each with the place in
    // it that has their level.
    private readonly List<(int Item, int Place)> _edges = [];
    private int _openControls;
    private long _controlsLeft;
    private int _paragraph;
    private int _firstItem;
    private bool _hasBegun;

    private InlineLevels(LayoutBox container, string text, List<InlineItem> items, List<CharFlags> flags, LayoutContext context)
    {
        (_container, _text, _items, _flags, _context) = (container, text, items, flags, context);
        _levels = new byte[text.Length];
        _itemLevels = new byte[items.Count];
        _base = container.Flow.IsRightToLeft ? (byte)1 : (byte)0;
        _isPlaintext = container.Style.Keyword(FlowProperties.UnicodeBidi) == "plaintext";
        _controlsLeft = ControlsPerCharacter * (long)text.Length + SpareControls;
        Own = _isPlaintext ? [] : null;
    }

    /// <summary>Where each paragraph ends and its level, for a container whose paragraphs go by their own first letters.</summary>
    private List<(int End, byte Level)>? Own { get; }

    /// <summary>
    /// Whether the text has to be ordered at all: the lines of the container or of an inline box in it run from right to left, or
    /// a character does.
    /// </summary>
    internal static bool AreNeeded(LayoutBox container, bool hasRightToLeftBox, string text) =>
        container.Flow.IsRightToLeft || hasRightToLeftBox || Characters.MayJoin(text) && HasRightToLeft(text);

    /// <summary>Whether a text holds a character that runs, or makes others run, from right to left.</summary>
    internal static bool HasRightToLeft(ReadOnlySpan<char> text) => text.ContainsAny(RightToLeft);

    /// <summary>
    /// Whether an inline box has control characters, and whether they make what is around it see it as one neutral thing.
    /// </summary>
    internal static bool HasControls(ComputedStyle style, out bool isolates)
    {
        string value = style.Keyword(FlowProperties.UnicodeBidi);
        isolates = value is "isolate" or "isolate-override" or "plaintext";
        return value != "normal";
    }

    internal static byte[] Resolve(
        LayoutBox container,
        string text,
        List<InlineItem> items,
        List<CharFlags> flags,
        LayoutContext context,
        out byte[] itemLevels,
        out List<(int End, byte Level)>? own
    )
    {
        var levels = new InlineLevels(container, text, items, flags, context);
        levels.Walk();
        own = levels.Own;
        itemLevels = levels._itemLevels;
        return levels._levels;
    }

    private void Walk()
    {
        for (int i = 0; i < _items.Count; i++)
        {
            InlineItem item = _items[i];
            switch (item.Kind)
            {
                // What has no place in the text stands in it as a neutral object, as in Chrome.
                case InlineItemKind.OutOfFlow:
                case InlineItemKind.Float:
                    Append('\uFFFC', ~i - 1);
                    break;
                case InlineItemKind.Open:
                    Open(i, ControlsOf(item.Style, isBlock: false));
                    break;
                case InlineItemKind.Close:
                    Close(i);
                    break;
                // It has a line to itself, but the text goes on behind it, as in Chrome, unless each line asks its own first letters.
                case InlineItemKind.BlockInInline when _isPlaintext:
                    End(item.Start);
                    _levels[item.Start] = _base;
                    Own!.Add((item.End, _base));
                    (_paragraph, _firstItem) = (item.End, i + 1);
                    break;
                case InlineItemKind.BlockInInline:
                    Append('\uFFFC', -1);
                    _levels[item.Start] = _base;
                    break;
                default:
                    for (int c = item.Start; c < item.End; c++)
                        if (_flags[c] == CharFlags.ForcedBreak)
                        {
                            End(c + 1);
                            _firstItem = i + 1;
                        }
                        else
                            Append(_text[c], c);
                    break;
            }
        }
        End(_text.Length);
    }

    private void Open(int item, (string Open, string Close) controls)
    {
        if (controls.Open.Length > 0 && _openControls >= MostOpen)
            controls = ("", "");
        _open.Add((item, controls.Open, controls.Close));
        if (controls.Open.Length > 0)
            _openControls++;
        if (!_hasBegun)
            return;
        _edges.Add((item, _places.Count));
        AddControls(controls.Open);
    }

    private void Close(int end)
    {
        (int item, _, string close) = _open[^1];
        if (!_hasBegun && item >= _firstItem)
            Begin();
        _open.RemoveAt(_open.Count - 1);
        if (close.Length == 0)
            return;
        _openControls--;
        if (!_hasBegun)
            return;
        _edges.Add((end, _places.Count));
        AddControls(close);
    }

    private void AddControls(string controls)
    {
        _controlsLeft -= controls.Length;
        if (_controlsLeft < 0)
            return;
        foreach (char control in controls)
        {
            _scratch.Add(control);
            _places.Add(-1);
        }
    }

    // Opens the boxes around what the paragraph begins with. One that holds nothing does not come here, so that the boxes around
    // many forced breaks are not opened for each.
    private void Begin()
    {
        _hasBegun = true;
        _context.Step(_open.Count);
        AddControls(ControlsOf(_container.Style, isBlock: true).Open);
        foreach ((int item, string open, _) in _open)
        {
            if (item >= _firstItem)
                _edges.Add((item, _places.Count));
            AddControls(open);
        }
    }

    private void Append(char unit, int place)
    {
        if (!_hasBegun)
            Begin();
        // These end a paragraph of UAX #9, and none of CSS.
        _scratch.Add(unit is '\n' or '\r' or (>= '\u001C' and <= '\u001E') or '\u0085' or '\u2029' ? ' ' : unit);
        _places.Add(place);
    }

    // Gives the characters read since the last paragraph their levels; the forced break that may end them has the paragraph's.
    private void End(int end)
    {
        byte paragraph = _isPlaintext ? (byte)0 : _base;
        if (_places.Count > 0)
        {
            _context.Step(_scratch.Count);
            long steps = 0;
            BidiParagraph resolved = BidiParagraph.CreateCounting(
                CollectionsMarshal.AsSpan(_scratch),
                _isPlaintext ? BidiDirection.Auto
                    : _base == 1 ? BidiDirection.RightToLeft
                    : BidiDirection.LeftToRight,
                ref steps,
                CancellationToken.None
            );
            _context.Step((int)Math.Min(int.MaxValue, steps));
            paragraph = resolved.ParagraphLevel;
            byte[] levels = resolved.Levels.ToArray();
            SetRemoved(levels, paragraph);
            for (int i = 0; i < _places.Count; i++)
            {
                int place = _places[i];
                if (place >= 0)
                    _levels[place] = _flags[place] == CharFlags.Joined && place > 0 ? _levels[place - 1] : levels[i];
                else if (place < -1)
                    _itemLevels[~(place + 1)] = levels[i];
            }
            foreach ((int item, int place) in _edges)
                _itemLevels[item] = place < levels.Length ? levels[place] : paragraph;
            _scratch.Clear();
            _places.Clear();
        }
        else
        {
            foreach ((int item, _) in _edges)
                _itemLevels[item] = paragraph;
            for (int i = _open.Count - 1; i >= 0 && _open[i].Item >= _firstItem; i--)
                _itemLevels[_open[i].Item] = paragraph;
        }
        _edges.Clear();
        _hasBegun = false;
        ResetTabs(_paragraph, end, paragraph);
        Own?.Add((end, paragraph));
        _paragraph = end;
    }

    // The characters that rule X9 removes have no level. They get one as in Chrome: a soft hyphen between two directions the one
    // around both, as a neutral character would, and the borders of a box that of what comes behind them. At the paragraph's end,
    // all that shows nothing is beyond it (rule L1).
    private void SetRemoved(byte[] levels, byte paragraph)
    {
        ReadOnlySpan<char> text = CollectionsMarshal.AsSpan(_scratch);
        for (int i = text.IndexOfAny(Removed); i >= 0 && i < text.Length; )
        {
            int end = i;
            while (end < text.Length && Removed.Contains(text[end]))
                end++;
            byte before = i > 0 ? levels[i - 1] : paragraph;
            byte after = end < text.Length ? levels[end] : paragraph;
            for (int c = i; c < end; c++)
                levels[c] = _places[c] == -1 ? after : Math.Min(before, after);
            int next = text[end..].IndexOfAny(Removed);
            i = next < 0 ? -1 : end + next;
        }
        for (int i = text.Length - 1; i >= 0 && (_places[i] == -1 || text[i] == ' ' || Removed.Contains(text[i])); i--)
            levels[i] = paragraph;
    }

    // UAX #9 rule L1 for what the ends of the lines do not change: a tab has the paragraph's level, and so does the white space in
    // front of one.
    private void ResetTabs(int start, int end, byte paragraph)
    {
        bool isReset = false;
        for (int c = end - 1; c >= start; c--)
        {
            CharFlags flags = _flags[c];
            isReset =
                flags is CharFlags.Tab or CharFlags.ForcedBreak
                || isReset && flags is CharFlags.CollapsibleSpace or CharFlags.PreservedSpace;
            if (isReset)
                _levels[c] = paragraph;
        }
    }

    // CSS Writing Modes 4 §2.4.2. A block is a paragraph already, so of its own values only the overrides count.
    private static (string Open, string Close) ControlsOf(ComputedStyle style, bool isBlock)
    {
        bool isRightToLeft = style.Flow.IsRightToLeft;
        return style.Keyword(FlowProperties.UnicodeBidi) switch
        {
            "bidi-override" => (isRightToLeft ? "\u202E" : "\u202D", "\u202C"),
            "isolate-override" when isBlock => (isRightToLeft ? "\u202E" : "\u202D", "\u202C"),
            "isolate-override" => (isRightToLeft ? "\u2067\u202E" : "\u2066\u202D", "\u202C\u2069"),
            "embed" when !isBlock => (isRightToLeft ? "\u202B" : "\u202A", "\u202C"),
            "isolate" when !isBlock => (isRightToLeft ? "\u2067" : "\u2066", "\u2069"),
            "plaintext" when !isBlock => ("\u2068", "\u2069"),
            _ => ("", ""),
        };
    }

    // The blocks of the scripts from right to left in the first plane, and the high surrogates of those in the second.
    private static char[] RightToLeftCharacters()
    {
        var characters = new List<char> { '\u200F', '\u202B', '\u202E', '\u2067' };
        Add('\u0590', '\u08FF');
        Add('\uFB1D', '\uFDFF');
        Add('\uFE70', '\uFEFE');
        Add('\uD802', '\uD803');
        Add('\uD83A', '\uD83B');
        return [.. characters];

        void Add(char first, char last)
        {
            for (int c = first; c <= last; c++)
                characters.Add((char)c);
        }
    }
}
