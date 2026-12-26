// Origin: https://dechifro.org/dcraw/dcraw.c (parse_makernote)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging.Formats.Raw.Cameras;

namespace Darkraise.Imaging.Formats.Raw.Nikon;

/// <summary>Finds the balance of the shot in a Nikon maker note, which has had four places for it.</summary>
internal static class NikonGains
{
    private const ushort Serial = 0x1D;
    private const ushort ColorBalance = 0x97;
    private const ushort ShutterCount = 0xA7;

    // Where the numbers lie in the encrypted block of versions 200 to 216. An odd place means the order green, red, blue, green.
    private static ReadOnlySpan<byte> EncryptedPlaces => [6, 6, 6, 6, 6, 14, 6, 6, 6, 11, 6, 17, 11, 10, 11, 5, 5];

    // Which byte the encryption starts from and how fast it runs: by the serial number, and by the count of shots.
    private static readonly byte[] s_serialKeys = Convert.FromHexString(
        "C1BF6D0D59C5139D83616B4FC77F3D3D5359E3C7E92F95A7951FDF7F2B29C70D"
            + "DF07EF71893D133D3B13FB0D89C1651FB30D6B29E3FBEFA36B477F9535A7474F"
            + "C7F1599535112961F13DB32B0D4389C19D9D8965F1E9DFBF3D7F5397E5E99517"
            + "1D3D8BFBC7E367A707F171A753B52989E52BA71729E94FC5656D6BEF0D89492F"
            + "B34353651D49A3138959EF6BEF651D0B5913E34F9DB329432B071D95595947FB"
            + "E5E961472F357F177FEF7F959571D3A30B71A3AD0B3BB5FBA3BF4F831DADE92F"
            + "7165A3E507353D0DB5E9E5473B9DEF35A3BFB3DF53D397534971073561712F43"
            + "2F11DF1797FB953B7F6BD325BFADC7C5C5B58BEF2FD3076B25499525496D71C7"
    );

    private static readonly byte[] s_countKeys = Convert.FromHexString(
        "A7BCC9AD91DF85E5D478D517467C294C4D03E925681186B3BDF76F6122A22634"
            + "2ABE1E4614689D4418C240F47E5F1BAD0B94B667B40BE1EA959C66DCE75D6C05"
            + "DAD5DF7AEFF6DB1F824CC06847A1BDEE3950564ADDDFA5F8C6DACA90CA01429D"
            + "8B0C7343750594DE24B38034E52CDC9B3FCA3345D0DB5FF552C321DAE222726B"
            + "3ED05BA8878C065D0FDD091993D0B9FC8B0F8460331C9B45F1F0A3943A127733"
            + "4D4478283C9EFD655716946BFB59D0C82236DBD2639843A1048786F7A626BBD6"
            + "594DBF6A2EAA2BEFE678B64EE02FDC7CBE5719327E2AD0B8BA29003C527DA849"
            + "3B2DEB2549FAA3AA39A7C5A7501136FBC6674AF5A512657EB0DFAF4EB3617F2F"
    );

    /// <summary>The gains of red, green and blue in some scale, or empty when no place holds three that are not 0.</summary>
    /// <param name="note">The maker note, or null.</param>
    /// <param name="model">The model without the maker's name.</param>
    public static double[] Read(MakerNote? note, string model)
    {
        if (note is null)
            return [];

        double[] gains = FromColorBalance(note);
        if (!AreGains(gains))
            gains = FromCoolpix(note);
        if (!AreGains(gains))
            gains = FromRatios(note);
        if (!AreGains(gains))
            return [];

        // What the D1 states is not relative to its own sensor.
        return model == "D1" ? [gains[0] * 256 / 527, gains[1], gains[2] * 256 / 317] : gains;
    }

    private static bool AreGains(double[] gains) => gains.Length != 0 && !gains.AsSpan().Contains(0);

    // Four fractions: red, blue and both greens.
    private static double[] FromRatios(MakerNote note)
    {
        const ushort Ratios = 0x0C;
        const int Fraction = 2 * sizeof(uint);
        byte[] bytes = note.Bytes(Ratios);
        return bytes.Length != 4 * Fraction ? [] : [Ratio(0), Ratio(2), Ratio(1)];

        double Ratio(int index)
        {
            uint divisor = Read32(note, bytes, index * Fraction + sizeof(uint));
            return divisor == 0 ? 0 : (double)Read32(note, bytes, index * Fraction) / divisor;
        }
    }

    private static double[] FromCoolpix(MakerNote note)
    {
        const int EarlyLength = 2560;
        const int EarlyPlace = 1248;
        ReadOnlySpan<byte> bytes = note.Bytes(NikonLevels.Coolpix);
        if (bytes.Length == EarlyLength)
        {
            return
            [
                BinaryPrimitives.ReadUInt16BigEndian(bytes[EarlyPlace..]) / 256.0,
                1,
                BinaryPrimitives.ReadUInt16BigEndian(bytes[(EarlyPlace + sizeof(ushort))..]) / 256.0,
            ];
        }

        // Red, two greens, blue.
        if (!bytes.StartsWith("NRW "u8))
            return [];
        int place = NikonLevels.IsFirstCoolpixForm(bytes) ? 1556 : 56;
        return bytes.Length < place + 4 * sizeof(uint)
            ? []
            :
            [
                Read32(note, bytes, place) * 4.0,
                (double)Read32(note, bytes, place + 4) + Read32(note, bytes, place + 8),
                Read32(note, bytes, place + 12) * 4.0,
            ];
    }

    private static double[] FromColorBalance(MakerNote note)
    {
        ReadOnlySpan<byte> bytes = note.Bytes(ColorBalance);
        int version = 0;
        for (int i = 0; i < Math.Min(sizeof(uint), bytes.Length); i++)
            version = version * 10 + bytes[i] - '0';

        return version switch
        {
            100 => Read(bytes, 72, 0, 2, 1),
            102 => Read(bytes, 10, 0, 1, 3),
            103 => Read(bytes, 20, 0, 1, 2),
            >= 200 and <= 216 => FromEncrypted(note, bytes, version),
            _ => [],
        };

        double[] Read(ReadOnlySpan<byte> from, int place, int red, int green, int blue) =>
            from.Length < place + 4 * sizeof(ushort)
                ? []
                :
                [
                    Read16(note, from, place + red * sizeof(ushort)),
                    Read16(note, from, place + green * sizeof(ushort)),
                    Read16(note, from, place + blue * sizeof(ushort)),
                ];
    }

    // The keys are the camera's serial number and its count of shots.
    private static double[] FromEncrypted(MakerNote note, ReadOnlySpan<byte> bytes, int version)
    {
        const int First = 200;
        const int UnencryptedStart = 280;
        const int VersionWithoutStart = 205;
        const byte FirstStep = 0x60;
        int place = sizeof(uint) + (version == VersionWithoutStart ? 0 : UnencryptedStart);
        int numbers = EncryptedPlaces[version - First];
        int start = numbers & ~1;
        Span<byte> plain = stackalloc byte[start + 4 * sizeof(ushort)];
        ReadOnlySpan<byte> count = note.Bytes(ShutterCount);
        if (bytes.Length < place + plain.Length || count.Length < sizeof(uint))
            return [];

        byte step = s_serialKeys[SerialNumber(note)];
        byte sum = s_countKeys[count[0] ^ count[1] ^ count[2] ^ count[3]];
        byte factor = FirstStep;
        for (int i = 0; i < plain.Length; i++)
        {
            sum += (byte)(step * factor++);
            plain[i] = (byte)(bytes[place + i] ^ sum);
        }

        (int red, int green, int blue) = numbers == start ? (0, 1, 3) : (1, 0, 2);
        return
        [
            Read16(note, plain, start + red * sizeof(ushort)),
            Read16(note, plain, start + green * sizeof(ushort)),
            Read16(note, plain, start + blue * sizeof(ushort)),
        ];
    }

    // Its lowest eight bits; a letter counts as its code's last digit.
    private static byte SerialNumber(MakerNote note)
    {
        byte number = 0;
        foreach (byte character in note.Bytes(Serial))
        {
            if (character == 0)
                break;
            number = (byte)(number * 10 + (char.IsAsciiDigit((char)character) ? character - '0' : character % 10));
        }

        return number;
    }

    private static ushort Read16(MakerNote note, ReadOnlySpan<byte> bytes, int place) =>
        note.LittleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(bytes[place..])
            : BinaryPrimitives.ReadUInt16BigEndian(bytes[place..]);

    private static uint Read32(MakerNote note, ReadOnlySpan<byte> bytes, int place) =>
        note.LittleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(bytes[place..])
            : BinaryPrimitives.ReadUInt32BigEndian(bytes[place..]);
}
