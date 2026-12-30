using Darkraise.Imaging;

namespace Darkraise.Video.H264;

/// <summary>Reads numbers whose codes stand in a table.</summary>
internal sealed class H264Vlc
{
    private const int Peeked = 16;

    // Codes that are longer all begin with six zeros, so that the bits behind those choose them.
    private const int MostNear = 10;

    // The number, and how long its code is.
    private readonly ushort[] _near;
    private readonly ushort[]? _far;
    private readonly int _shift;

    /// <param name="codes">For each number the length of its code above 16 bits of its value; 0 when it has none.</param>
    internal H264Vlc(ReadOnlySpan<int> codes)
    {
        int longest = 0;
        foreach (int code in codes)
            longest = Math.Max(longest, code >> Peeked);
        int near = Math.Min(longest, MostNear);
        _shift = Peeked - near;
        _near = new ushort[1 << near];
        _far = longest > MostNear ? new ushort[1 << MostNear] : null;
        for (int number = 0; number < codes.Length; number++)
        {
            int length = codes[number] >> Peeked,
                value = codes[number] & 0xFFFF;
            if (length == 0)
                continue;
            ushort entry = (ushort)(number << 8 | length);
            if (length <= near)
                _near.AsSpan(value << near - length, 1 << near - length).Fill(entry);
            if (_far is not null && value << Peeked - length < _far.Length)
                _far.AsSpan(value << Peeked - length, 1 << Peeked - length).Fill(entry);
        }
    }

    /// <summary>For how many coefficients a block has and how many of the last are ones, by the blocks beside it.</summary>
    internal static H264Vlc[] CoeffTokens { get; } = Split(H264Tables.CoeffTokens, 68);

    internal static H264Vlc[] TotalZeros { get; } = Split(H264Tables.TotalZeros, 16);

    internal static H264Vlc[] TotalZerosOf4 { get; } = Split(H264Tables.TotalZerosOf4, 4);

    internal static H264Vlc[] TotalZerosOf8 { get; } = Split(H264Tables.TotalZerosOf8, 8);

    internal static H264Vlc[] RunBefore { get; } = Split(H264Tables.RunBefore, 15);

    internal int Read(H264Bits bits)
    {
        uint next = bits.Peek() >> Peeked;
        int entry = _far is null || next >= _far.Length ? _near[next >> _shift] : _far[next];
        if (entry == 0)
            throw new MalformedFileException("A code of H.264 is not known.");
        bits.Skip(entry & 0xFF);
        return entry >> 8;
    }

    private static H264Vlc[] Split(ReadOnlySpan<int> codes, int each)
    {
        var tables = new H264Vlc[codes.Length / each];
        for (int i = 0; i < tables.Length; i++)
            tables[i] = new H264Vlc(codes.Slice(i * each, each));
        return tables;
    }
}
