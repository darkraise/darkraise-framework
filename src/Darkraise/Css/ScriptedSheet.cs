using Darkraise.Css.Cascade;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css;

/// <summary>
/// A style sheet that a script holds (CSSOM §6.2): that of a <c>style</c> or <c>link</c> element once a script asked for it, or one
/// a script made and gave to a document or to shadow trees. Its rules come and go one at a time.
/// </summary>
internal sealed class ScriptedSheet
{
    private StyleSheet? _sheet;
    private MediaQueryList? _mediaList;

    internal ScriptedSheet(IEnumerable<CssRule> rules) => Rules = [.. rules];

    internal List<CssRule> Rules { get; }

    /// <summary>The element it is of; null for one a script made, and once the element has another.</summary>
    internal HtmlElement? Owner { get; set; }

    /// <summary>What the addresses in it start from; null for those of the document.</summary>
    internal string? Source { get; init; }

    /// <summary>Whether the page may read its rules: not those of another origin that does not allow it (CSSOM §6.2, origin-clean).</summary>
    internal bool IsReadable { get; init; } = true;

    internal bool IsDisabled { get; set; }

    /// <summary>The media it is for as written; null follows the owner's attribute.</summary>
    internal string? MediaText
    {
        get;
        set
        {
            field = value;
            _mediaList = null;
        }
    }

    internal MediaQueryList? Media => MediaText is null ? null : _mediaList ??= StyleEngine.ParseMedia(MediaText);

    /// <summary>The bytes its rules were read into, about.</summary>
    internal long Bytes { get; set; }

    // What a script put into its rules, by the outermost rule.
    private readonly Dictionary<CssRule, long> _added = new(ReferenceEqualityComparer.Instance);

    /// <summary>The bytes of what a script put into the sheet of an element.</summary>
    internal long AddedBytes => Owner is null ? 0 : _addedBytes;

    private long _addedBytes;

    private const int EntryBytes = 48;

    internal void Insert(int index, CssRule rule, long bytes)
    {
        Rules.Insert(index, rule);
        Add(rule, bytes + EntryBytes);
    }

    internal void RemoveAt(int index)
    {
        if (_added.Remove(Rules[index], out long bytes))
            (Bytes, _addedBytes) = (Bytes - bytes, _addedBytes - bytes);
        Rules.RemoveAt(index);
    }

    /// <summary>Another rule stands in the place of one, with so many bytes more than it had.</summary>
    internal void Replace(CssRule rule, CssRule next, long more)
    {
        int at = Rules.FindIndex(other => ReferenceEquals(other, rule));
        if (at < 0)
            return;
        Rules[at] = next;
        if (_added.Remove(rule, out long bytes))
            _added.Add(next, bytes);
        // What the sheet was read from is not counted here, so nothing is taken off for it.
        more = Math.Max(more, -_added.GetValueOrDefault(next));
        if (more != 0)
            Add(next, more);
    }

    private void Add(CssRule rule, long bytes)
    {
        _added[rule] = _added.GetValueOrDefault(rule) + bytes;
        Bytes += bytes;
        _addedBytes += bytes;
    }

    internal void Clear()
    {
        Rules.Clear();
        _added.Clear();
        Bytes = _addedBytes = 0;
    }

    /// <summary>The documents and shadow roots that were given it.</summary>
    internal HashSet<HtmlNode> Adopters { get; } = new(ReferenceEqualityComparer.Instance);

    /// <summary>Its rules as a sheet, another object after each change.</summary>
    internal StyleSheet Sheet => _sheet ??= new StyleSheet([.. Rules], CssLimitHits.None) { Bytes = Bytes };

    internal void Changed() => _sheet = null;
}
