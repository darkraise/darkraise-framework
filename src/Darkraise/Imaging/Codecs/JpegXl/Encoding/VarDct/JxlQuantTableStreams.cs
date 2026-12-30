// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/enc_quant_weights.cc, enc_modular.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.JpegXl.Encoding.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Modular;
using Darkraise.Imaging.Codecs.JpegXl.VarDct;

namespace Darkraise.Imaging.Codecs.JpegXl.Encoding.VarDct;

// The quantisation tables that are not the library's, each a modular stream of its raw values, and their signalling. The
// encoder makes only a JPEG's tables: raw ones of an 8x8 transform.
internal static class JxlQuantTableStreams
{
    private const int Side = 8;
    private const int Size = Side * Side;

    // AddQuantTable. The raw values are the three channels' tables one after another.
    public static JxlModularStream Create(JxlStreamLayout layout, int table, JxlQuantEncoding encoding)
    {
        int[] values = Raw(table, encoding);
        var image = new JxlEncodeImage(Side, Side, bitDepth: 8);
        for (int c = 0; c < 3; c++)
        {
            image.Channels.Add(new JxlEncodeChannel(Side, Side, 0, 0, values.AsSpan(c * Size, Size).ToArray()));
        }

        return new JxlModularStream(layout.QuantTable(table), JxlModularStreamKind.QuantTable, image);
    }

    // DequantMatricesEncode.
    public static void Write(
        JxlBitWriter writer,
        IReadOnlyDictionary<int, JxlQuantEncoding> tables,
        JxlModularWriter modular,
        CancellationToken cancellationToken
    )
    {
        writer.WriteBool(tables.Count == 0);
        for (int i = 0; tables.Count != 0 && i < JxlQuantWeights.NumQuantTables; i++)
        {
            bool isRaw = tables.TryGetValue(i, out JxlQuantEncoding? encoding);
            writer.WriteBits((ulong)(isRaw ? JxlQuantMode.Raw : JxlQuantMode.Library), 3);
            if (isRaw)
            {
                writer.WriteF16(encoding!.RawDenominator);
                modular.WriteStream(writer, modular.Layout.QuantTable(i), cancellationToken);
            }
        }
    }

    // DequantMatricesEncodeDC: the steps of X, Y and B, or one bit for the library's.
    public static void WriteDc(JxlBitWriter writer, float[]? steps)
    {
        writer.WriteBool(steps is null);
        foreach (float step in steps ?? [])
        {
            writer.WriteF16(step * 128.0f);
        }
    }

    private static int[] Raw(int table, JxlQuantEncoding encoding) =>
        encoding is { Mode: JxlQuantMode.Raw, RawTable: { Length: 3 * Size } values }
            ? values
            : throw new ArgumentException($"The quantisation table {table} is not a raw 8x8 table.", nameof(encoding));
}
