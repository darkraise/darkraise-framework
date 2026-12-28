namespace Darkraise.Audio.Mpeg;

/// <summary>Reads the bits of a frame.</summary>
/// <param name="data">The bytes, behind whose end all bits are 0.</param>
internal ref struct MpegBits(ReadOnlySpan<byte> data)
{
    internal readonly ReadOnlySpan<byte> Data { get; } = data;

    /// <summary>The place of the next bit.</summary>
    internal int Position { get; set; }

    internal readonly int Length => Data.Length * 8;

    internal readonly bool IsOver => Position > Length;

    internal int Read(int count)
    {
        int at = Position;
        Position += count;
        if (Position > Length || count == 0)
            return 0;
        int value = 0;
        for (int i = at >> 3; i <= (Position - 1) >> 3; i++)
            value = value << 8 | Data[i];
        return value >> (-Position & 7) & ((1 << count) - 1);
    }
}
