using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jbig2;

namespace Darkraise.Imaging.Serving;

// A decoder's peak beyond its share: fixed bytes plus a multiple of one decoded row (stored width × bytes per pixel),
// the number of whole-image buffers it checks each against the whole limit, by which its share is divided, and the least
// it charges a byte it holds, where it counts its work and not its bytes, by which its share is multiplied.
internal readonly record struct DecoderAllowance(long FixedBytes, int RowMultiple, int Divisor, int UnitsPerByte = 1)
{
    // The bytes of a serve's decoder share this decoder may hold, and the MaxDecompressedBytes that holds it to them.
    public (long Bytes, long Limit) Share(long decoderShare)
    {
        long bytes = decoderShare / Divisor;
        return (bytes, bytes > long.MaxValue / UnitsPerByte ? long.MaxValue : bytes * UnitsPerByte);
    }
}

internal static class ServingDecoderTable
{
    // Copied from tests/assets/verification/serving-memory.json, which a test compares row by row.
    private static readonly Dictionary<string, DecoderAllowance> Rows = new(StringComparer.Ordinal)
    {
        ["jpeg"] = new(65_536, 64, 1),
        ["png"] = new(40_960, 0, 1),
        ["webp"] = new(0, 0, 1),
        ["gif"] = new(0, 0, 1),
        ["bmp"] = new(0, 0, 1),
        ["ico"] = new(0, 910, 1),
        ["cur"] = new(0, 910, 1),
        ["tga"] = new(0, 0, 1),
        ["pnm"] = new(0, 0, 1),
        ["qoi"] = new(0, 0, 1),
        ["avif"] = new(0, 0, 1),
        ["heic"] = new(0, 5, 1),
        ["tiff"] = new(53_248, 381, 1),
        ["jbig2"] = new(233_472, 334, 1, UnitsPerByte: 8),
        ["jpeg2000"] = new(307_200, 36, 1),
    };

    // A codec nobody measured, such as a host's, gets the row-wise maximum, and is taken to count bytes: a guess the README
    // states.
    private static readonly DecoderAllowance Unmeasured = new(
        Rows.Values.Max(row => row.FixedBytes),
        Rows.Values.Max(row => row.RowMultiple),
        Rows.Values.Max(row => row.Divisor)
    );

    public static IReadOnlyCollection<string> FormatIds => Rows.Keys;

    public static DecoderAllowance For(string formatId) =>
        Rows.TryGetValue(formatId, out DecoderAllowance row) ? row : Unmeasured;

    // The same for the codec that decodes. Only the framework's own JBIG2 codec counts units: a host's codec of that format
    // is given bytes, which is what DecodeLimits says MaxDecompressedBytes counts.
    public static DecoderAllowance For(string formatId, IImageCodec decoder) =>
        decoder is Jbig2Codec ? For(formatId) : For(formatId) with { UnitsPerByte = 1 };
}
