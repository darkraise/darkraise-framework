using Darkraise.Inference.Running;

namespace Darkraise.Tests.Inference.Running;

public sealed class KeyValueCacheTests
{
    private readonly List<(int Source, int Target, int Count)> _copies = [];
    private readonly KeyValueCache _cache;

    public KeyValueCacheTests() => _cache = new KeyValueCache(3, (source, target, count) => _copies.Add((source, target, count)));

    [Fact]
    public void The_slot_that_is_free_for_the_longest_time_is_taken_for_a_new_text()
    {
        CacheSlot[] slots = [Use(100, 20), Use(200, 20), Use(300, 20)];
        Assert.Equal([0, 1, 2], slots.Select(slot => slot.Index));
        Assert.Equal(0, _cache.FreeSlots);
        foreach (int index in new[] { 1, 2, 0 })
            _cache.Free(slots[index]);

        Assert.Equal(1, Use(400, 20).Index);
        Assert.Equal(2, Use(500, 20).Index);
        Assert.Equal(1, _cache.FreeSlots);
        Assert.Empty(_copies);
    }

    [Fact]
    public void The_free_slot_with_the_longest_beginning_is_taken_and_cut()
    {
        foreach (CacheSlot slot in new[] { Use(0, 20), Use(0, 40), Use(900, 9) })
            _cache.Free(slot);
        _copies.Clear();

        Assert.Equal((1, 30), IndexAndLength([.. Enumerable.Range(0, 30), 7, 7]));
        // The same prompt once more still has its last token to be read.
        Assert.Equal((0, 19), IndexAndLength([.. Enumerable.Range(0, 20)]));
        Assert.Empty(_copies);

        (int, int) IndexAndLength(int[] prompt)
        {
            CacheSlot slot = _cache.Take(prompt);
            Assert.Equal(prompt[..slot.Tokens.Count], slot.Tokens);
            return (slot.Index, slot.Tokens.Count);
        }
    }

    [Theory]
    [InlineData(15, 0)]
    [InlineData(16, 16)]
    public void The_beginning_of_a_busy_slot_is_copied_when_it_is_long_enough(int shared, int copied)
    {
        Use(0, 50);

        CacheSlot slot = _cache.Take([.. Enumerable.Range(0, shared), 999, 999]);

        Assert.Equal((1, copied), (slot.Index, slot.Tokens.Count));
        Assert.Equal(copied == 0 ? [] : [(0, 1, 16)], _copies);
    }

    [Fact]
    public void A_free_slot_goes_before_a_busy_one_with_the_same_beginning()
    {
        CacheSlot[] slots = [Use(0, 30), Use(0, 30)];
        Assert.Single(_copies);
        _cache.Free(slots[1]);

        Assert.Equal(1, _cache.Take([.. Enumerable.Range(0, 30), 5]).Index);
        Assert.Single(_copies);
    }

    [Fact]
    public void A_cell_lets_a_text_go_on_only_from_the_end_and_from_saves()
    {
        TextCells cells = new(12);
        KeyValueCache cache = new(3, (source, target, count) => _copies.Add((source, target, count)), cells);
        CacheSlot first = cache.Take([.. Enumerable.Range(0, 60)]);
        Read(cache, first, 30, isSaved: true);
        Read(cache, first, 60);
        Assert.Equal((TextCells.None, 2), (first.NextCell, cells.InUse));

        // The slot is busy, so the second text gets its keys and values, and has the same cells.
        CacheSlot second = cache.Take([.. Enumerable.Range(0, 50), 999, 999]),
            third = cache.Take([.. Enumerable.Range(0, 70)]);

        Assert.Equal([(0, 1, 30), (0, 2, 60)], _copies);
        Assert.Equal((30, 50, first.Saves[0].Cell), (second.Tokens.Count, second.Known, second.Cell));
        Assert.Equal((60, 60, first.Cell), (third.Tokens.Count, third.Known, third.Cell));
        Assert.Equal(2, cells.InUse);

        // What lies behind a cut is given back once nobody has it.
        Read(cache, first, 62, isSaved: true);
        Assert.Equal(3, cells.InUse);
        cache.Free(first);
        Assert.Same(first, cache.Take([.. Enumerable.Range(0, 40), 999]));
        Assert.Equal((30, 2), (Assert.Single(first.Saves).Position, cells.InUse));
        foreach (CacheSlot slot in new[] { first, second, third })
            cache.Forget(slot);
        Assert.Equal(0, cells.InUse);
    }

    [Fact]
    public void A_step_that_fails_changes_no_cell()
    {
        TextCells cells = new(4);
        KeyValueCache cache = new(1, (_, _, _) => { }, cells);
        CacheSlot slot = cache.Take([1, 2, 3]);
        Read(cache, slot, 1);
        int before = slot.Cell;

        cache.BeginStep(slot);
        Assert.NotEqual(before, slot.NextCell);
        cache.EndStep(slot, hasWorked: false);

        Assert.Equal((before, TextCells.None, 1), (slot.Cell, slot.NextCell, cells.InUse));
    }

    [Fact]
    public void Saves_behind_tool_results_go_first_and_then_the_oldest()
    {
        TextCells cells = new(8);
        KeyValueCache cache = new(2, (_, _, _) => { }, cells);
        CacheSlot slot = cache.Take([.. Enumerable.Range(0, 200)]);
        List<string> kept = [];
        foreach (
            (int position, bool isTool) in new[] { (20, false), (30, true), (40, false), (50, true), (60, false), (70, true) }
        )
        {
            Read(cache, slot, position, isSaved: true, isTool);
            kept.Add(string.Join(' ', slot.Saves.Select(save => save.Position)));
        }

        Assert.Equal(["20", "20 30", "20 30 40", "20 30 40 50", "20 40 50 60", "20 40 60 70"], kept);

        // The first one is used again, so the next ones are older.
        CacheSlot other = cache.Take([.. Enumerable.Range(0, 25), 999]);
        Assert.Equal(20, other.Tokens.Count);
        Read(cache, slot, 80, isSaved: true);
        Read(cache, slot, 90, isSaved: true);
        Assert.Equal([20, 60, 80, 90], slot.Saves.Select(save => save.Position));
        // Six are used: four saves, one of which is the end of the slot, and those of a running step come beside them.
        Assert.InRange(cells.InUse, 4, 6);
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(false, true, 1)]
    // The save of the one would go before that of the other.
    [InlineData(true, false, 2)]
    public void Texts_that_are_read_together_save_the_same_beginning_once(bool isFirstTool, bool isSecondTool, int saves)
    {
        TextCells cells = new(12);
        KeyValueCache cache = new(3, (_, _, _) => { }, cells);
        CacheSlot first = cache.Take([.. Enumerable.Range(0, 60)]),
            second = cache.Take([.. Enumerable.Range(0, 60)]),
            other = cache.Take([.. Enumerable.Range(100, 60)]);
        Read(cache, first, 40, isSaved: true, isFirstTool);
        cache.BeginStep(other);
        cache.EndStep(other, hasWorked: true);
        other.Tokens.AddRange(Enumerable.Range(100, 40));
        cache.Save(other, isBehindToolResult: false);
        Read(cache, second, 40, isSaved: true, isSecondTool);

        Assert.Equal(40, Assert.Single(second.Saves).Position);
        Assert.Equal(saves, first.Saves.Concat(second.Saves).Distinct().Count());
        Assert.NotEqual(first.Saves[0].Cell, other.Saves[0].Cell);
        foreach (CacheSlot slot in new[] { first, second, other })
            cache.Forget(slot);
        Assert.Equal(0, cells.InUse);
    }

    [Theory]
    // Nothing is known, and only the place before the answer is saved.
    [InlineData(0, 0, new[] { 200 })]
    // The prompts part in a text that began shortly before.
    [InlineData(0, 130, new[] { 120, 200 })]
    // They part far behind its beginning.
    [InlineData(0, 190, new[] { 190, 200 })]
    // What is saved lies too near.
    [InlineData(100, 130, new[] { 200 })]
    [InlineData(126, 190, new[] { 190, 200 })]
    [InlineData(127, 190, new[] { 200 })]
    [InlineData(200, 203, new int[0])]
    public void A_place_is_saved_where_later_prompts_will_part(int used, int known, int[] places)
    {
        GenerationPrompt prompt = new(new int[210]) { AnswerStart = 200, TextStarts = [5, 120] };

        Assert.Equal(places, prompt.FindSaves(used, known));
    }

    private static void Read(KeyValueCache cache, CacheSlot slot, int end, bool isSaved = false, bool isTool = false)
    {
        cache.BeginStep(slot);
        cache.EndStep(slot, hasWorked: true);
        slot.Tokens.AddRange(Enumerable.Range(slot.Tokens.Count, end - slot.Tokens.Count));
        if (isSaved)
            cache.Save(slot, isTool);
    }

    private CacheSlot Use(int first, int length)
    {
        int[] prompt = [.. Enumerable.Range(first, length)];
        CacheSlot slot = _cache.Take(prompt);
        slot.Tokens.AddRange(prompt[slot.Tokens.Count..]);
        return slot;
    }
}
