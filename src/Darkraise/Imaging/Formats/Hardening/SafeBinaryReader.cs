using Darkraise.Imaging;
using Darkraise.Imaging.Formats;

namespace Darkraise.Imaging.Formats.Hardening;

/// <summary>
/// Reads numbers from bytes nobody vouches for: a read past the end throws <see cref="MalformedFileException"/>.
/// </summary>
/// <param name="data">The bytes.</param>
internal ref struct SafeBinaryReader(ReadOnlySpan<byte> data)
{
    private readonly ReadOnlySpan<byte> _data = data;

    /// <summary>The place of the next read.</summary>
    public int Position { get; private set; }

    // Position is cast to long before adding count so a huge (near-int.MaxValue) count can
    // never wrap the bounds check into a false negative — the check must run before any
    // slice/advance, never after.
    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || (long)Position + count > _data.Length)
            throw new MalformedFileException($"Read of {count} at {Position} overruns {_data.Length}-byte input.");
        var slice = _data.Slice(Position, count);
        Position += count;
        return slice;
    }

    /// <summary>Reads a byte.</summary>
    public byte ReadU8() => Take(1)[0];

    /// <summary>Reads an unsigned 16-bit number, lowest byte first.</summary>
    public ushort ReadU16LE()
    {
        var s = Take(2);
        return (ushort)(s[0] | (s[1] << 8));
    }

    /// <summary>Reads an unsigned 16-bit number, highest byte first.</summary>
    public ushort ReadU16BE()
    {
        var s = Take(2);
        return (ushort)((s[0] << 8) | s[1]);
    }

    /// <summary>Reads an unsigned 32-bit number, lowest byte first.</summary>
    public uint ReadU32LE()
    {
        var s = Take(4);
        return (uint)(s[0] | (s[1] << 8) | (s[2] << 16) | (s[3] << 24));
    }

    /// <summary>Reads an unsigned 32-bit number, highest byte first.</summary>
    public uint ReadU32BE()
    {
        var s = Take(4);
        return (uint)((s[0] << 24) | (s[1] << 16) | (s[2] << 8) | s[3]);
    }

    // Signed reads for DNG/DCP SRATIONAL and SSHORT fields. Camera colour matrices carry negative
    // coefficients, so reading them unsigned yields values near 4 billion rather than small negatives.
    // Both go through Take, so they inherit the bounds check that makes this reader safe on untrusted
    // input.
    /// <summary>Reads a signed 16-bit number, lowest byte first.</summary>
    public short ReadI16LE() => unchecked((short)ReadU16LE());

    /// <summary>Reads a signed 32-bit number, lowest byte first.</summary>
    public int ReadI32LE() => unchecked((int)ReadU32LE());

    /// <summary>Reads bytes.</summary>
    /// <param name="count">The number of bytes.</param>
    public ReadOnlySpan<byte> ReadBytes(int count) => Take(count);

    /// <summary>Passes over bytes.</summary>
    /// <param name="count">The number of bytes.</param>
    public void Skip(int count) => Take(count);
}
