using System.Diagnostics;
using Darkraise.IO.Compression;

namespace Darkraise.Pdf.Filters;

internal static class LzwFilter
{
    // So few codes that what they stand for always fits: the decoder does not say where it stopped in its input.
    private const int Piece = 16;
    private const int MostOfPiece = 80 * 1024;

    /// <summary>Whether the data ended as it should.</summary>
    internal static bool Decode(ReadOnlySpan<byte> data, int earlyChange, FilterOutput output)
    {
        var decoder = new LzwDecoder(LzwOptions.Pdf(earlyChange == 0 ? 0 : 1));
        while (data.Length > 0)
        {
            int length = Math.Min(Piece, data.Length);
            LzwResult result = decoder.Decode(data[..length], output.GetSpan(MostOfPiece));
            Debug.Assert(result.Status != LzwStatus.OutputFull, "The codes of one piece overflowed the output.");
            output.Advance(result.Written);
            if (result.Status is LzwStatus.End or LzwStatus.Corrupt)
                return result.Status == LzwStatus.End;
            data = data[length..];
        }

        return true;
    }
}
