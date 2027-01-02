using System.Runtime.InteropServices;
using Darkraise.Css.Cascade;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

/// <summary>
/// The positions <c>:nth-*()</c> reads, counted once per parent while the document and the element states stay as they
/// are, where walking the siblings of every element would cost the square of a long list. The directions that texts give
/// (<c>:dir()</c>) are kept with them, for the same reason.
/// </summary>
internal sealed class SiblingIndexes
{
    // What a place of a family takes, about.
    private const int PlaceBytes = 64;

    // Past this many places kept for `of` lists they are dropped and counted again.
    private const int MaxCursors = 65_536;

    private readonly Dictionary<HtmlNode, Family> _families = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(HtmlNode Parent, ComplexSelector[] Of), Cursor> _cursors = [];
    private readonly Dictionary<HtmlElement, bool> _directions = new(ReferenceEqualityComparer.Instance);

    internal void Clear()
    {
        _families.Clear();
        _cursors.Clear();
        _directions.Clear();
    }

    /// <summary>Whether the text of an element whose direction follows it starts from right to left.</summary>
    internal bool IsRightToLeft(HtmlElement element, ISelectorMeter? meter)
    {
        if (!_directions.TryGetValue(element, out bool isRightToLeft))
        {
            isRightToLeft = ElementDirection.IsRightToLeft(element, meter);
            meter?.Allocate(PlaceBytes);
            _directions[element] = isRightToLeft;
        }
        return isRightToLeft;
    }

    /// <summary>The element's 1-based index among the siblings the kind counts, from the end for the last kinds.</summary>
    internal int IndexOf(HtmlElement element, NthKind kind, SelectorContext context)
    {
        if (element.ParentNode is not { } parent)
            return 1;
        Family family = FamilyOf(parent, context.Meter);
        (int child, int ofType) = family.Places[element];
        return kind switch
        {
            NthKind.Child => child,
            NthKind.LastChild => family.Places.Count - child + 1,
            NthKind.OfType => ofType,
            _ => family.Types[element.LocalName] - ofType + 1,
        };
    }

    /// <summary>The same among the siblings that match <paramref name="of"/>, which the element does.</summary>
    internal int IndexOf(HtmlElement element, bool fromEnd, ComplexSelector[] of, SelectorContext context, HtmlElement? anchor)
    {
        if (element.ParentNode is not { } parent)
            return 1;
        Family family = FamilyOf(parent, context.Meter);
        int Counts(HtmlElement sibling)
        {
            context.Meter?.Step(1);
            return SelectorMatcher.MatchesAny(of, sibling, context, anchor) ? 1 : 0;
        }

        if (!_cursors.TryGetValue((parent, of), out Cursor? cursor))
        {
            if (_cursors.Count >= MaxCursors)
                _cursors.Clear();
            _cursors[(parent, of)] = cursor = new Cursor(family.First, Counts(family.First));
        }
        // Elements are asked for in document order, or going back from one: a step from the last one asked for.
        int from = family.Places[cursor.At].Child;
        int to = family.Places[element].Child;
        for (; from < to; from++)
            cursor.Index += Counts(cursor.At = context.NextOf(cursor.At)!);
        for (; from > to; from--)
        {
            cursor.Index -= Counts(cursor.At);
            cursor.At = context.PreviousOf(cursor.At)!;
        }
        if (!fromEnd)
            return cursor.Index;
        if (cursor.Total < 0)
        {
            cursor.Total = cursor.Index;
            for (HtmlElement? next = context.NextOf(element); next is not null; next = context.NextOf(next))
                cursor.Total += Counts(next);
        }
        return cursor.Total - cursor.Index + 1;
    }

    private Family FamilyOf(HtmlNode parent, ISelectorMeter? meter)
    {
        if (!_families.TryGetValue(parent, out Family? family))
            _families[parent] = family = new Family(parent, meter);
        return family;
    }

    private sealed class Family
    {
        internal Family(HtmlNode parent, ISelectorMeter? meter)
        {
            for (HtmlNode? node = parent.FirstChild; node is not null; node = node.NextSibling)
            {
                meter?.Step(1);
                if (node is not HtmlElement child)
                    continue;
                meter?.Allocate(PlaceBytes);
                First ??= child;
                int ofType = ++CollectionsMarshal.GetValueRefOrAddDefault(Types, child.LocalName, out _);
                Places.Add(child, (Places.Count + 1, ofType));
            }
        }

        internal HtmlElement First { get; } = null!;

        internal Dictionary<HtmlElement, (int Child, int OfType)> Places { get; } = new(ReferenceEqualityComparer.Instance);

        internal Dictionary<string, int> Types { get; } = new(StringComparer.Ordinal);
    }

    private sealed class Cursor(HtmlElement at, int index)
    {
        internal HtmlElement At { get; set; } = at;

        internal int Index { get; set; } = index;

        internal int Total { get; set; } = -1;
    }
}
