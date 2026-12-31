namespace Darkraise.Ocr.Network;

/// <summary>
/// What a network sees beyond the edges of a picture. It is not random: the same picture always gives the same text. The
/// numbers are those of <c>std::minstd_rand</c>, with which the models were made.
/// </summary>
internal sealed class Noise
{
    private const uint Modulus = 2147483647;

    private uint _state;

    internal Noise(int seed)
    {
        ulong start = (ulong)(seed * 0x10000001L) % Modulus;
        _state = start == 0 ? 1 : (uint)start;
        Next();
    }

    internal void Fill(FeatureMap map, int place, int offset, int count)
    {
        if (map.IsBytes)
        {
            foreach (ref sbyte value in map.Bytes(place).Slice(offset, count))
            {
                double number = Next(sbyte.MaxValue);
                value = (sbyte)(number >= 0 ? (int)(number + 0.5) : -(int)(-number + 0.5));
            }
        }
        else
        {
            foreach (ref float value in map.Floats(place).Slice(offset, count))
                value = (float)Next(1);
        }
    }

    private double Next(double range) => range * 2.0 * Next() / int.MaxValue - range;

    private uint Next() => _state = (uint)(_state * 48271UL % Modulus);
}
