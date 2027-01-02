using System.Runtime.InteropServices;

namespace Darkraise.Inference.Running;

/// <summary>The part of the cache that holds one text. When the text is done, its tokens stay for one that begins with them.</summary>
/// <param name="index">The place among the slots.</param>
internal sealed class CacheSlot(int index)
{
    internal int Index => index;

    /// <summary>The tokens whose keys and values are there.</summary>
    internal List<int> Tokens { get; } = [];

    /// <summary>
    /// How many tokens of its prompt some slot had when it was taken, those included that it could not go on from because nothing was
    /// saved there.
    /// </summary>
    internal int Known { get; set; }

    /// <summary>The cell with what recurrent layers know of all its tokens.</summary>
    internal int Cell { get; set; } = TextCells.None;

    /// <summary>The cell that the running step writes.</summary>
    internal int NextCell { get; set; } = TextCells.None;

    /// <summary>What recurrent layers knew behind fewer tokens.</summary>
    internal List<SavedState> Saves { get; } = [];

    internal bool IsBusy { get; set; }

    /// <summary>When it was given back, by a counter; 0 for never.</summary>
    internal long LastUse { get; set; }
}

/// <summary>
/// Gives each text a slot of the cache, if possible with its beginning in it. Keys and values can be cut behind any token. What a
/// recurrent layer knows cannot: there a text goes on from the end of a slot or from a place where it was saved. One thread uses it.
/// </summary>
/// <param name="slots">How many there are.</param>
/// <param name="copy">Copies the first tokens of a slot to another one: the source, the target and their number.</param>
/// <param name="cells">
/// What the recurrent layers write to, four for each slot: two for the running step, and two for saves, which all slots share. Null
/// for a model without such layers.
/// </param>
internal sealed class KeyValueCache(int slots, Action<int, int, int> copy, TextCells? cells = null)
{
    /// <summary>A shorter beginning is not worth giving up what a slot has behind it.</summary>
    internal const int LeastShared = 16;

    /// <summary>The cells that each slot needs.</summary>
    internal const int CellsOfASlot = 4;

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
        int shared = LeastShared - 1,
            known = 0;
        foreach (CacheSlot slot in _slots)
        {
            if (!slot.IsBusy && (oldest is null || slot.LastUse < oldest.LastUse))
                oldest = slot;
            int common = prompt[..^1].CommonPrefixLength(CollectionsMarshal.AsSpan(slot.Tokens));
            known = Math.Max(known, common);
            common = UsableOf(slot, common);
            if (common > shared || (common == shared && best is { IsBusy: true } && !slot.IsBusy))
                (best, shared) = (slot, common);
        }

        CacheSlot taken = best is { IsBusy: false } ? best : oldest ?? throw new InvalidOperationException("No slot is free.");
        if (best is null)
        {
            Forget(taken);
        }
        else if (best == taken)
        {
            Cut(taken, shared);
        }
        else
        {
            Forget(taken);
            copy(best.Index, taken.Index, shared);
            taken.Tokens.AddRange(CollectionsMarshal.AsSpan(best.Tokens)[..shared]);
            CopyStates(best, taken, shared);
        }

        taken.Known = known;
        taken.IsBusy = true;
        return taken;
    }

    internal void Free(CacheSlot slot)
    {
        slot.IsBusy = false;
        slot.LastUse = ++_uses;
    }

    /// <summary>Empties a slot. It can still be busy.</summary>
    internal void Forget(CacheSlot slot)
    {
        slot.Tokens.Clear();
        EndStep(slot, hasWorked: false);
        cells?.Free(slot.Cell);
        slot.Cell = TextCells.None;
        DropSaves(slot, behind: 0);
    }

    /// <summary>Gives a slot the cell that the next step writes for it.</summary>
    internal void BeginStep(CacheSlot slot) => slot.NextCell = cells!.Take();

    /// <summary>Goes on from what the step has written, or stays as it was before.</summary>
    internal void EndStep(CacheSlot slot, bool hasWorked)
    {
        if (slot.NextCell == TextCells.None)
            return;
        cells!.Free(hasWorked ? slot.Cell : slot.NextCell);
        if (hasWorked)
            slot.Cell = slot.NextCell;
        slot.NextCell = TextCells.None;
    }

    /// <summary>
    /// Keeps what recurrent layers know of the tokens of a slot. When too much is kept, what was saved behind the result of a tool
    /// goes first, because the next question parts before it, and then what was not used for the longest time. Texts that were read
    /// together and begin alike have one save.
    /// </summary>
    internal void Save(CacheSlot slot, bool isBehindToolResult)
    {
        if (FindSave(slot, isBehindToolResult) is { } known)
        {
            known.LastUse = ++_uses;
            cells!.Share(known.Cell);
            slot.Saves.Add(known);
            return;
        }

        SavedState[] saved = [.. _slots.SelectMany(other => other.Saves).Distinct()];
        // Half of the cells are for the running step.
        if (saved.Length >= cells!.Count / 2)
        {
            SavedState dropped = saved.OrderBy(save => !save.IsBehindToolResult).ThenBy(save => save.LastUse).First();
            foreach (CacheSlot other in _slots)
            {
                if (other.Saves.Remove(dropped))
                    cells.Free(dropped.Cell);
            }
        }

        slot.Saves.Add(new SavedState(slot.Tokens.Count, cells.Share(slot.Cell), isBehindToolResult) { LastUse = ++_uses });
    }

    /// <summary>What another slot has saved behind the same tokens, unless it goes before what is to be saved now.</summary>
    private SavedState? FindSave(CacheSlot slot, bool isBehindToolResult)
    {
        ReadOnlySpan<int> tokens = CollectionsMarshal.AsSpan(slot.Tokens);
        foreach (CacheSlot other in _slots)
        {
            if (
                other != slot
                && other.Saves.Find(save => save.Position == slot.Tokens.Count) is { } save
                && (isBehindToolResult || !save.IsBehindToolResult)
                && CollectionsMarshal.AsSpan(other.Tokens).StartsWith(tokens)
            )
                return save;
        }

        return null;
    }

    /// <summary>How many of the first tokens of a slot a text can go on from.</summary>
    /// <param name="slot">The slot.</param>
    /// <param name="common">The tokens that the text begins with too.</param>
    private int UsableOf(CacheSlot slot, int common) =>
        cells is null || common == slot.Tokens.Count
            ? common
            : slot.Saves.Select(save => save.Position).Where(position => position <= common).DefaultIfEmpty().Max();

    private void Cut(CacheSlot slot, int tokens)
    {
        if (cells is not null && tokens < slot.Tokens.Count)
        {
            DropSaves(slot, tokens);
            cells.Free(slot.Cell);
            slot.Cell = Reuse(slot, tokens);
        }

        CollectionsMarshal.SetCount(slot.Tokens, tokens);
    }

    private void CopyStates(CacheSlot source, CacheSlot target, int tokens)
    {
        if (cells is null)
            return;
        target.Cell = tokens == source.Tokens.Count ? cells.Share(source.Cell) : Reuse(source, tokens);
        foreach (SavedState save in source.Saves.Where(save => save.Position <= tokens))
        {
            cells.Share(save.Cell);
            target.Saves.Add(save);
        }
    }

    private int Reuse(CacheSlot slot, int position)
    {
        SavedState save = slot.Saves.Find(save => save.Position == position)!;
        save.LastUse = ++_uses;
        return cells!.Share(save.Cell);
    }

    private void DropSaves(CacheSlot slot, int behind) =>
        slot.Saves.RemoveAll(save =>
        {
            if (save.Position <= behind)
                return false;
            cells!.Free(save.Cell);
            return true;
        });
}
