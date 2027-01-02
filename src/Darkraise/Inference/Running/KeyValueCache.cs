using System.Runtime.InteropServices;

namespace Darkraise.Inference.Running;

/// <summary>The part of the cache that holds one text. When the text is done, its tokens stay for one that begins with them.</summary>
/// <param name="index">The place among the slots.</param>
internal sealed class CacheSlot(int index)
{
    internal int Index => index;

    /// <summary>The tokens whose keys and values are there.</summary>
    internal List<int> Tokens { get; } = [];

    internal bool IsBusy { get; set; }

    /// <summary>When it was given back, by a counter; 0 for never.</summary>
    internal long LastUse { get; set; }
}

/// <summary>Gives each text a slot of the cache, if possible with its beginning in it. One thread uses it.</summary>
/// <param name="slots">How many there are.</param>
/// <param name="copy">Copies the first tokens of a slot to another one: the source, the target and their number.</param>
internal sealed class KeyValueCache(int slots, Action<int, int, int> copy)
{
    /// <summary>A shorter beginning is not worth giving up what a slot has behind it.</summary>
    internal const int LeastShared = 16;

    private readonly CacheSlot[] _slots = [.. Enumerable.Range(0, slots).Select(index => new CacheSlot(index))];
    private long _uses;

    internal int FreeSlots => _slots.Count(slot => !slot.IsBusy);

    /// <summary>
    /// Takes the free slot with the longest beginning of the prompt, or copies it from a busy one, or takes the slot that is free
    /// for the longest time. At least the last token is left to be read, because its logits are wanted.
    /// </summary>
    /// <returns>A slot with the tokens that the prompt begins with.</returns>
    internal CacheSlot Take(ReadOnlySpan<int> prompt)
    {
        CacheSlot? oldest = null,
            best = null;
        int shared = LeastShared - 1;
        foreach (CacheSlot slot in _slots)
        {
            if (!slot.IsBusy && (oldest is null || slot.LastUse < oldest.LastUse))
                oldest = slot;
            int common = prompt[..^1].CommonPrefixLength(CollectionsMarshal.AsSpan(slot.Tokens));
            if (common > shared || (common == shared && best is { IsBusy: true } && !slot.IsBusy))
                (best, shared) = (slot, common);
        }

        CacheSlot taken = best is { IsBusy: false } ? best : oldest ?? throw new InvalidOperationException("No slot is free.");
        if (best is null)
        {
            taken.Tokens.Clear();
        }
        else if (best == taken)
        {
            CollectionsMarshal.SetCount(taken.Tokens, shared);
        }
        else
        {
            taken.Tokens.Clear();
            copy(best.Index, taken.Index, shared);
            taken.Tokens.AddRange(CollectionsMarshal.AsSpan(best.Tokens)[..shared]);
        }

        taken.IsBusy = true;
        return taken;
    }

    internal void Free(CacheSlot slot)
    {
        slot.IsBusy = false;
        slot.LastUse = ++_uses;
    }
}
