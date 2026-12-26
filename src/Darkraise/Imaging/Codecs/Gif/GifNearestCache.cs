using System.Numerics;

namespace Darkraise.Imaging.Codecs.Gif;

// The palette entry nearest to a colour, remembered in a table of fixed size: a dithered picture may ask for as many
// colours as it has pixels. A slot packs a 24-bit colour over its 8-bit entry, and a colour that finds another in its slot
// replaces it.
internal sealed class GifNearestCache
{
    private const int MostSlots = 1 << 20;
    private readonly byte[] _palette;
    private readonly int _count;
    private readonly uint[] _slots;
    private readonly int _shift;

    public GifNearestCache(byte[] palette, int count, int pixels)
    {
        _palette = palette;
        _count = count;
        _slots = new uint[BitOperations.RoundUpToPowerOf2((uint)Math.Clamp(pixels, 256, MostSlots))];
        _shift = 32 - BitOperations.Log2((uint)_slots.Length);
        // An empty slot reads as black, so black's own slot is filled first and no other colour's slot can answer for it.
        _slots[0] = (uint)GifQuantizer.Nearest(palette, count, 0);
    }

    // rgb is 0xRRGGBB.
    public byte Of(int rgb)
    {
        ref uint slot = ref _slots[((uint)rgb * 2_654_435_769u) >> _shift];
        if (slot >> 8 != (uint)rgb)
            slot = ((uint)rgb << 8) | (uint)GifQuantizer.Nearest(_palette, _count, rgb);
        return (byte)slot;
    }
}
