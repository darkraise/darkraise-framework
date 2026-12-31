using System.Runtime.CompilerServices;
using Darkraise.Text.Html.Core;

namespace Darkraise.Css.Selectors;

/// <summary>
/// Whether an element matches a list of selectors, for the lists of one evaluation. It is emptied for each element that is
/// styled, and that costs what it held rather than what it can hold.
/// </summary>
internal sealed class ListMemo
{
    private const int FirstSize = 64;

    // A table grown past it by one large evaluation is not kept for the next.
    private const int MaxKept = 4096;

    private (ComplexSelector[]? List, HtmlElement? Element, bool Result)[] _entries = new (
        ComplexSelector[]?,
        HtmlElement?,
        bool
    )[FirstSize];

    private int[] _used = new int[FirstSize / 2];
    private int _count;

    internal bool TryGet(ComplexSelector[] list, HtmlElement element, out bool result)
    {
        result = false;
        if (_count == 0)
            return false;
        ref (ComplexSelector[]? List, HtmlElement? Element, bool Result) entry = ref _entries[SlotOf(list, element)];
        result = entry.Result;
        return entry.List is not null;
    }

    internal void Set(ComplexSelector[] list, HtmlElement element, bool result)
    {
        int slot = SlotOf(list, element);
        if (_entries[slot].List is null)
        {
            if (_count == _used.Length)
            {
                Grow();
                slot = SlotOf(list, element);
            }
            _used[_count++] = slot;
        }
        _entries[slot] = (list, element, result);
    }

    internal void Clear()
    {
        if (_entries.Length > MaxKept)
            (_entries, _used) = (new (ComplexSelector[]?, HtmlElement?, bool)[FirstSize], new int[FirstSize / 2]);
        else
            for (int i = 0; i < _count; i++)
                _entries[_used[i]] = default;
        _count = 0;
    }

    // The entry of the pair, or the empty one it goes to: at most half of them are taken.
    private int SlotOf(ComplexSelector[] list, HtmlElement element)
    {
        int mask = _entries.Length - 1;
        int hash = (RuntimeHelpers.GetHashCode(list) * 31) ^ RuntimeHelpers.GetHashCode(element);
        int slot = (hash ^ (hash >> 15)) & mask;
        while (
            _entries[slot].List is { } known
            && !(ReferenceEquals(known, list) && ReferenceEquals(_entries[slot].Element, element))
        )
            slot = (slot + 1) & mask;
        return slot;
    }

    private void Grow()
    {
        (ComplexSelector[]? List, HtmlElement? Element, bool Result)[] entries = _entries;
        int[] used = _used;
        _entries = new (ComplexSelector[]?, HtmlElement?, bool)[entries.Length * 2];
        _used = new int[used.Length * 2];
        for (int i = 0; i < _count; i++)
        {
            (ComplexSelector[]? list, HtmlElement? element, bool result) = entries[used[i]];
            int slot = SlotOf(list!, element!);
            _entries[slot] = (list, element, result);
            _used[i] = slot;
        }
    }
}
