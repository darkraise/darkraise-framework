using System.Numerics;

namespace Darkraise.Imaging.Codecs.Gif;

// Distinct colours in order of first appearance, each with its pixel count. A picture of noise has as many colours as
// pixels, so an entry costs its 12 bytes and at most three 4-byte hash slots, against some 60 in a dictionary and lists.
internal sealed class GifColourTable(int most)
{
    private const int FirstCapacity = 256;

    // Drawn once a process, so that no picture can be made whose colours crowd one run of slots. The slots' order never
    // reaches the output.
    private static readonly uint Seed = (uint)Random.Shared.NextInt64(1L << 32);

    // Each slot holds a colour's number plus one, or zero; at most three in four are taken.
    private int[] _slots = new int[FirstCapacity * 2];
    private GifColorCount[] _colours = new GifColorCount[Math.Min(FirstCapacity, most)];

    public int Count { get; private set; }

    public ReadOnlySpan<GifColorCount> Colours => _colours.AsSpan(0, Count);

    // Counts one pixel of rgb and returns the colour's number.
    public int Add(uint rgb)
    {
        int slot = SlotOf(rgb);
        if (_slots[slot] is var taken and not 0)
        {
            ref GifColorCount colour = ref _colours[taken - 1];
            colour = colour with { Count = colour.Count + 1 };
            return taken - 1;
        }

        if (Count == _colours.Length)
            Array.Resize(ref _colours, (int)Math.Min(most, 2L * Count));
        _colours[Count++] = new GifColorCount(rgb, 1);
        if (Count > _slots.Length / 4 * 3)
            Grow();
        else
            _slots[slot] = Count;
        return Count - 1;
    }

    // The colour's number, or -1.
    public int Find(uint rgb) => _slots[SlotOf(rgb)] - 1;

    private int SlotOf(uint rgb)
    {
        uint hash = (rgb ^ Seed) * 2_654_435_769u;
        hash = (hash ^ (hash >> 15) ^ Seed) * 2_246_822_519u;
        int slot = (int)(hash >> (32 - BitOperations.Log2((uint)_slots.Length)));
        while (_slots[slot] is var taken and not 0 && _colours[taken - 1].Rgb != rgb)
            slot = (slot + 1) & (_slots.Length - 1);
        return slot;
    }

    private void Grow()
    {
        int length = _slots.Length * 2;
        _slots = [];
        _slots = new int[length];
        for (int c = 0; c < Count; c++)
            _slots[SlotOf(_colours[c].Rgb)] = c + 1;
    }
}
