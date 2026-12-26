// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_icc_codec.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// Writes the ICC profile of an image header, at the bit after JxlHeaderFields.WriteImageHeader's last.
internal static class JxlIccWriter
{
    // From this length on the matches of LZ77 are not searched for their best combination.
    private const int MaxOptimalLength = 4096;

    // icc is the profile's bytes, not empty: predicted by JxlIccPredictor and entropy coded here.
    public static void Write(JxlBitWriter writer, ReadOnlySpan<byte> icc, CancellationToken cancellationToken)
    {
        if (icc.IsEmpty)
        {
            throw new ArgumentException("An ICC profile to write is not empty.", nameof(icc));
        }

        byte[] predicted = JxlIccPredictor.Predict(icc);
        writer.WriteU64((ulong)predicted.Length);
        var tokens = new JxlTokenBuffer();
        tokens.Reserve(predicted.Length);
        for (int i = 0; i < predicted.Length; i++)
        {
            byte last = i > 0 ? predicted[i - 1] : (byte)0;
            byte before = i > 1 ? predicted[i - 2] : (byte)0;
            tokens.Add((uint)JxlIccPredictor.Context(i, last, before), predicted[i]);
        }

        var parameters = new JxlHistogramParameters
        {
            Lz77 = predicted.Length < MaxOptimalLength ? JxlLz77Method.Optimal : JxlLz77Method.BackwardReferences,
            ForceHuffman = true,
        };
        JxlEntropyCodes codes = JxlEntropyEncoder.BuildCodes(
            parameters,
            JxlIccPredictor.Contexts,
            [tokens],
            writer,
            cancellationToken
        );
        JxlEntropyEncoder.WriteTokens(tokens.Tokens, codes, 0, writer, cancellationToken);
    }
}
