using System.Buffers;
using System.Runtime.InteropServices;
using Darkraise.Css;
using Darkraise.Text.Unicode;

namespace Darkraise.Layout;

/// <summary>
/// Resolves the embedding level of each character of a block container's inline content (CSS Writing Modes 4 §2.4, UAX #9): each
/// stretch between forced breaks and blocks inside inlines is a paragraph, and the inline boxes with a <c>unicode-bidi</c> of
/// their own stand in it as the control characters that mean the same.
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

    private readonly LayoutBox _container;
    private readonly string _text;
    private readonly List<InlineItem> _items;
    private readonly List<CharFlags> _flags;
    private readonly LayoutContext _context;
    private readonly byte[] _levels;
    private readonly byte _base;
    private readonly bool _isPlaintext;

    private readonly byte[] _itemLevels;

    // The paragraph being read: its characters among the control characters, and the place of each in the text; -1 for a control,
    // and below it for an item without a character.
    private readonly List<char> _scratch = [];
    private readonly List<int> _places = [];

    // What opens and closes each box that is open; empty for one that changes nothing.
    private readonly List<(string Open, string Close)> _open = [];
    private int _openControls;
    private long _controlsLeft;
    private int _paragraph;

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
        container.Flow.IsRightToLeft || hasRightToLeftBox || Characters.MayJoin(text) && text.AsSpan().ContainsAny(RightToLeft);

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
                    Open(ControlsOf(item.Style, isBlock: false));
                    break;
                case InlineItemKind.Close:
                    Close();
                    break;
                case InlineItemKind.BlockInInline:
                    End(item.Start);
                    _levels[item.Start] = _base;
                    Own?.Add((item.End, _base));
                    _paragraph = item.End;
                    break;
                default:
                    for (int c = item.Start; c < item.End; c++)
                        if (_flags[c] == CharFlags.ForcedBreak)
                            End(c + 1);
                        else
                            Append(_text[c], c);
                    break;
            }
        }
        End(_text.Length);
    }

    private void Open((string Open, string Close) controls)
    {
        if (controls.Open.Length > 0 && _openControls >= MostOpen)
            controls = ("", "");
        _open.Add(controls);
        if (controls.Open.Length == 0)
            return;
        _openControls++;
        if (_places.Count > 0)
            AddControls(controls.Open);
    }

    private void Close()
    {
        (_, string close) = _open[^1];
        _open.RemoveAt(_open.Count - 1);
        if (close.Length == 0)
            return;
        _openControls--;
        if (_places.Count > 0)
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

    private void Append(char unit, int place)
    {
        if (_places.Count == 0)
        {
            AddControls(ControlsOf(_container.Style, isBlock: true).Open);
            foreach ((string open, _) in _open)
                AddControls(open);
        }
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
            ReadOnlySpan<byte> levels = resolved.Levels;
            for (int i = 0; i < _places.Count; i++)
            {
                int place = _places[i];
                if (place >= 0)
                    _levels[place] = _flags[place] == CharFlags.Joined && place > 0 ? _levels[place - 1] : levels[i];
                else if (place < -1)
                    _itemLevels[~(place + 1)] = levels[i];
            }
            _scratch.Clear();
            _places.Clear();
        }
        ResetTabs(_paragraph, end, paragraph);
        Own?.Add((end, paragraph));
        _paragraph = end;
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
