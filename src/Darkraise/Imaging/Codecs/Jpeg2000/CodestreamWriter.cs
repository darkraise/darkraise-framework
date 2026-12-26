// Origin: https://github.com/uclouvain/openjpeg/blob/v2.5.4/src/lib/openjp2/j2k.c
// Version: OpenJPEG 2.5.4, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// Writes marker segments as OpenJPEG orders and fills them. Every method appends to output.
internal static class CodestreamWriter
{
    // One TLM segment holds no more: 4 + 6 * 10921 is the last length under 65536.
    private const int MaxTileParts = 10921;

    private const int MaxSegment = 65535;

    // SOC, SIZ, COD, QCD, the COC and QCC of components that differ from the first, TLM when tileParts is not empty, and
    // COM when comment is not empty.
    // tileParts: every tile-part of the codestream in file order, at most 10,921, with the length WriteTilePartHeader
    // gave it. The header's own length does not depend on their Length values. comment: Latin-1, at most 65,531
    // characters.
    internal static void WriteMainHeader(
        Stream output,
        CodestreamHeader header,
        TileCoding coding,
        ReadOnlySpan<(int Tile, uint Length)> tileParts,
        string comment
    )
    {
        if (tileParts.Length > MaxTileParts)
            throw new ArgumentException(
                $"A JPEG 2000 codestream can list at most {MaxTileParts} tile-parts, not {tileParts.Length}.",
                nameof(tileParts)
            );
        if (comment.Length > MaxSegment - 4)
            throw new ArgumentException("The comment is longer than a marker segment.", nameof(comment));

        WriteMarker(output, CodestreamMarkers.StartOfCodestream);
        WriteSize(output, header);

        ComponentCoding first = coding.Components[0];
        var data = new SegmentBuilder(CodestreamMarkers.CodingDefault);
        data.U8((HasPrecincts(first) ? 1 : 0) | (coding.StartMarkers ? 2 : 0) | (coding.EndMarkers ? 4 : 0));
        data.U8((int)coding.Progression);
        data.U16(coding.Layers);
        data.U8(coding.MultiComponentTransform ? 1 : 0);
        AddBlockCoding(data, first);
        data.WriteTo(output);

        data = new SegmentBuilder(CodestreamMarkers.QuantizationDefault);
        AddQuantization(data, first);
        data.WriteTo(output);

        for (int i = 1; i < coding.Components.Count; i++)
            if (!HasSameBlocks(first, coding.Components[i]))
            {
                data = new SegmentBuilder(CodestreamMarkers.CodingComponent);
                AddComponent(data, i, coding.Components.Count);
                data.U8(HasPrecincts(coding.Components[i]) ? 1 : 0);
                AddBlockCoding(data, coding.Components[i]);
                data.WriteTo(output);
            }
        for (int i = 1; i < coding.Components.Count; i++)
            if (!HasSameQuantization(first, coding.Components[i]))
            {
                data = new SegmentBuilder(CodestreamMarkers.QuantizationComponent);
                AddComponent(data, i, coding.Components.Count);
                AddQuantization(data, coding.Components[i]);
                data.WriteTo(output);
            }

        if (tileParts.Length > 0)
            WriteTilePartLengths(output, tileParts);
        if (comment.Length > 0)
        {
            data = new SegmentBuilder(CodestreamMarkers.Comment);
            // The registration value of Latin-1 text.
            data.U16(1);
            foreach (byte character in Encoding.Latin1.GetBytes(comment))
                data.U8(character);
            data.WriteTo(output);
        }
    }

    // SOT, the PLT segments when packetLengths is not empty, and SOD; the caller writes the packets next. part: from 0;
    // parts: the tile's tile-parts, 1 to 255. packetBytes: the length of the tile-part's packets, packetLengths their
    // lengths one by one. Returns the length of the whole tile-part from SOT on, packets included.
    // Throws ArgumentException when that passes the 32 bits SOT has for it, or the lengths fill over 256 PLT segments.
    internal static uint WriteTilePartHeader(
        Stream output,
        int tile,
        int part,
        int parts,
        long packetBytes,
        ReadOnlySpan<int> packetLengths
    )
    {
        List<SegmentBuilder> lengths = PacketLengths(packetLengths);
        long length = 12 + 2 + packetBytes;
        foreach (SegmentBuilder segment in lengths)
            length += segment.Length;
        if (length > uint.MaxValue)
            throw new ArgumentException($"A tile-part of {length} bytes is too long for its header.", nameof(packetBytes));

        var start = new SegmentBuilder(CodestreamMarkers.StartOfTilePart);
        start.U16(tile);
        start.U32((uint)length);
        start.U8(part);
        start.U8(parts);
        start.WriteTo(output);
        foreach (SegmentBuilder segment in lengths)
            segment.WriteTo(output);
        WriteMarker(output, CodestreamMarkers.StartOfData);
        return (uint)length;
    }

    // EOC.
    internal static void WriteEnd(Stream output) => WriteMarker(output, CodestreamMarkers.EndOfCodestream);

    private static void WriteSize(Stream output, CodestreamHeader header)
    {
        var data = new SegmentBuilder(CodestreamMarkers.Size);
        // No profile.
        data.U16(0);
        data.U32((uint)header.Image.Right);
        data.U32((uint)header.Image.Bottom);
        data.U32((uint)header.Image.X);
        data.U32((uint)header.Image.Y);
        data.U32((uint)header.Tile.Width);
        data.U32((uint)header.Tile.Height);
        data.U32((uint)header.Tile.X);
        data.U32((uint)header.Tile.Y);
        data.U16(header.Components.Count);
        foreach (CodestreamComponent component in header.Components)
        {
            data.U8(component.Precision - 1 | (component.Signed ? 0x80 : 0));
            data.U8(component.Dx);
            data.U8(component.Dy);
        }
        data.WriteTo(output);
    }

    private static void WriteTilePartLengths(Stream output, ReadOnlySpan<(int Tile, uint Length)> tileParts)
    {
        // The tile takes one byte while there are at most 255 tile-parts; 0x40 says that the length takes four.
        bool isByte = tileParts.Length <= 255;
        var data = new SegmentBuilder(CodestreamMarkers.TilePartLengths);
        data.U8(0);
        data.U8(isByte ? 0x50 : 0x60);
        foreach (var (tile, length) in tileParts)
        {
            if (isByte)
                data.U8(tile);
            else
                data.U16(tile);
            data.U32(length);
        }
        data.WriteTo(output);
    }

    private static List<SegmentBuilder> PacketLengths(ReadOnlySpan<int> packetLengths)
    {
        var segments = new List<SegmentBuilder>();
        SegmentBuilder? current = null;
        foreach (int length in packetLengths)
        {
            // Seven bits a byte, the first ones first; every byte but the last has its top bit set.
            int count = 1;
            for (int rest = length >> 7; rest > 0; rest >>= 7)
                count++;
            // Length counts the marker, which the segment's own length leaves out.
            if (current is null || current.Length - 2 + count > MaxSegment)
            {
                if (segments.Count > byte.MaxValue)
                    throw new ArgumentException(
                        "A tile-part's packet lengths need more than 256 marker segments.",
                        nameof(packetLengths)
                    );
                current = new SegmentBuilder(CodestreamMarkers.PacketLengths);
                current.U8(segments.Count);
                segments.Add(current);
            }
            for (int i = count - 1; i >= 0; i--)
                current.U8(length >> 7 * i & 0x7F | (i > 0 ? 0x80 : 0));
        }
        return segments;
    }

    private static void AddComponent(SegmentBuilder data, int component, int componentCount)
    {
        if (CodestreamSegments.ComponentRoom(componentCount) == 1)
            data.U8(component);
        else
            data.U16(component);
    }

    private static void AddBlockCoding(SegmentBuilder data, ComponentCoding coding)
    {
        data.U8(coding.Levels);
        data.U8(coding.BlockWidthLog2 - 2);
        data.U8(coding.BlockHeightLog2 - 2);
        data.U8((int)coding.Style);
        data.U8(coding.Reversible ? 1 : 0);
        if (HasPrecincts(coding))
            foreach (var (width, height) in coding.Precincts)
                data.U8(width | height << 4);
    }

    private static void AddQuantization(SegmentBuilder data, ComponentCoding coding)
    {
        data.U8((int)coding.Quantization | coding.GuardBits << 5);
        int count = coding.Quantization == QuantizationStyle.ScalarDerived ? 1 : coding.Steps.Count;
        for (int i = 0; i < count; i++)
        {
            if (coding.Quantization == QuantizationStyle.None)
                data.U8(coding.Steps[i].Exponent << 3);
            else
                data.U16(coding.Steps[i].Exponent << 11 | coding.Steps[i].Mantissa);
        }
    }

    // Precincts of the largest size throughout are what a segment without any means.
    private static bool HasPrecincts(ComponentCoding coding) =>
        coding.WritesPrecincts || coding.Precincts.Any(size => size != (15, 15));

    private static bool HasSameBlocks(ComponentCoding a, ComponentCoding b) =>
        a.Levels == b.Levels
        && a.BlockWidthLog2 == b.BlockWidthLog2
        && a.BlockHeightLog2 == b.BlockHeightLog2
        && a.Style == b.Style
        && a.Reversible == b.Reversible
        && HasPrecincts(a) == HasPrecincts(b)
        && a.Precincts.SequenceEqual(b.Precincts);

    private static bool HasSameQuantization(ComponentCoding a, ComponentCoding b) =>
        a.Quantization == b.Quantization
        && a.GuardBits == b.GuardBits
        && (a.Quantization == QuantizationStyle.ScalarDerived ? a.Steps[0] == b.Steps[0] : a.Steps.SequenceEqual(b.Steps));

    private static void WriteMarker(Stream output, ushort marker) => output.Write([(byte)(marker >> 8), (byte)marker]);

    // One marker segment, whose length is known when it is complete.
    private sealed class SegmentBuilder
    {
        private readonly List<byte> _bytes;

        internal SegmentBuilder(ushort marker) => _bytes = [(byte)(marker >> 8), (byte)marker, 0, 0];

        // With the marker.
        internal int Length => _bytes.Count;

        internal void U8(int value) => _bytes.Add((byte)value);

        internal void U16(int value)
        {
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
        }

        internal void U32(uint value)
        {
            U16((int)(value >> 16));
            U16((int)(value & 0xFFFF));
        }

        internal void WriteTo(Stream output)
        {
            Span<byte> bytes = CollectionsMarshal.AsSpan(_bytes);
            BinaryPrimitives.WriteUInt16BigEndian(bytes[2..], checked((ushort)(bytes.Length - 2)));
            output.Write(bytes);
        }
    }
}
