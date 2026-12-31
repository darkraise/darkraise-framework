using Darkraise.IO;

namespace Darkraise.Archives.Reading;

/// <summary>What the content of an entry has to add up to.</summary>
internal abstract class Checksum
{
    internal abstract void Append(ReadOnlySpan<byte> data);

    internal abstract bool Matches();

    internal static Checksum? OfCrc(uint? expected) => expected is { } crc ? new CrcChecksum(crc) : null;

    private sealed class CrcChecksum(uint expected) : Checksum
    {
        private uint _crc = uint.MaxValue;

        internal override void Append(ReadOnlySpan<byte> data) => _crc = Crc32.Update(_crc, data);

        internal override bool Matches() => ~_crc == expected;
    }
}
