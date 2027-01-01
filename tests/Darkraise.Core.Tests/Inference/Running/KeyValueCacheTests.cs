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

    private CacheSlot Use(int first, int length)
    {
        int[] prompt = [.. Enumerable.Range(first, length)];
        CacheSlot slot = _cache.Take(prompt);
        slot.Tokens.AddRange(prompt[slot.Tokens.Count..]);
        return slot;
    }
}
