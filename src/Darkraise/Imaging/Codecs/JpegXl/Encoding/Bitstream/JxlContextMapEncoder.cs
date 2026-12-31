// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_context_map.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;

// Writes which histogram each context uses.
internal static class JxlContextMapEncoder
{
    private static readonly JxlHistogramParameters Parameters = new() { UintMethod = JxlUintMethod.ContextMap };

    // EncodeContextMap: contextMap, whose entries are below histograms, as it is or after a move-to-front transform,
    // entropy coded or in a fixed count of bits, whichever is the shortest.
    public static void Write(
        JxlBitWriter writer,
        ReadOnlySpan<byte> contextMap,
        int histograms,
        CancellationToken cancellationToken
    )
    {
        if (histograms == 1)
        {
            // The simple form with no bits for an entry.
            writer.WriteBits(1, 3);
            return;
        }

        byte[] moved = MoveToFront(contextMap);
        long plainCost = Cost(contextMap);
        long movedCost = Cost(moved);
        int entryBits = JxlBitReader.CeilLog2Nonzero((uint)histograms);
        long simpleCost = (long)entryBits * contextMap.Length;
        if (entryBits < 4 && simpleCost < plainCost && simpleCost < movedCost)
        {
            writer.WriteBool(true);
            writer.WriteBits((uint)entryBits, 2);
            foreach (byte entry in contextMap)
            {
                writer.WriteBits(entry, entryBits);
            }

            return;
        }

        bool useMoved = movedCost < plainCost;
        writer.WriteBool(false);
        writer.WriteBool(useMoved);
        JxlTokenBuffer tokens = Tokenize(useMoved ? moved : contextMap);
        JxlEntropyCodes codes = JxlEntropyEncoder.BuildCodes(Parameters, 1, [tokens], writer, cancellationToken);
        JxlEntropyEncoder.WriteTokens(tokens.Tokens, codes, 0, writer, cancellationToken);

        long Cost(ReadOnlySpan<byte> entries) =>
            JxlEntropyEncoder.BuildCodes(Parameters, 1, [Tokenize(entries)], null, cancellationToken).Cost;
    }

    // EncodeBlockCtxMap. The library's default map is written in full, as libjxl does: it has 39 entries, and libjxl's test
    // for its short form expects 21.
    public static void WriteBlockContexts(JxlBitWriter writer, JxlBlockContexts contexts, CancellationToken cancellationToken)
    {
        writer.WriteBool(false);
        foreach (int[] thresholds in contexts.DcThresholds)
        {
            writer.WriteBits((uint)thresholds.Length, 4);
            foreach (int threshold in thresholds)
            {
                writer.WriteU32(
                    (uint)((threshold << 1) ^ (threshold >> 31)),
                    JxlU32.BitsOffset(4, 0),
                    JxlU32.BitsOffset(8, 16),
                    JxlU32.BitsOffset(16, 272),
                    JxlU32.BitsOffset(32, 65808)
                );
            }
        }

        writer.WriteBits((uint)contexts.QuantFieldThresholds.Length, 4);
        foreach (uint threshold in contexts.QuantFieldThresholds)
        {
            writer.WriteU32(
                threshold - 1,
                JxlU32.BitsOffset(2, 0),
                JxlU32.BitsOffset(3, 4),
                JxlU32.BitsOffset(5, 12),
                JxlU32.BitsOffset(8, 44)
            );
        }

        Write(writer, contexts.Map.Length == 0 ? DefaultMap() : contexts.Map, contexts.Count, cancellationToken);
    }

    private static byte[] DefaultMap()
    {
        JxlBlockContextMap map = JxlBlockContextMap.Default;
        var entries = new byte[3 * JxlCoeffOrder.NumOrders];
        for (int i = 0; i < entries.Length; i++)
        {
            // The entries are by Y, X and B, the channels' numbers by X, Y and B.
            int channel = i / JxlCoeffOrder.NumOrders;
            channel = channel < 2 ? channel ^ 1 : channel;
            entries[i] = (byte)map.Context(0, 0, i % JxlCoeffOrder.NumOrders, channel);
        }

        return entries;
    }

    private static JxlTokenBuffer Tokenize(ReadOnlySpan<byte> entries)
    {
        var tokens = new JxlTokenBuffer();
        tokens.Reserve(entries.Length);
        foreach (byte entry in entries)
        {
            tokens.Add(0, entry);
        }

        return tokens;
    }

    // MoveToFrontTransform: each entry as its place in the list of values, to whose front it then moves.
    private static byte[] MoveToFront(ReadOnlySpan<byte> entries)
    {
        Span<byte> values = stackalloc byte[256];
        for (int i = 0; i < values.Length; i++)
        {
            values[i] = (byte)i;
        }

        var places = new byte[entries.Length];
        for (int i = 0; i < places.Length; i++)
        {
            byte value = entries[i];
            int place = values.IndexOf(value);
            places[i] = (byte)place;
            values[..place].CopyTo(values[1..]);
            values[0] = value;
        }

        return places;
    }
}
