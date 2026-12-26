// Origin: https://dechifro.org/dcraw/dcraw.c (canon_sraw_load_raw)
// Version: 9.28, ported to C#.
// Licence: Copyright 1997-2018 Dave Coffin, free for all uses (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Canon;

/// <summary>
/// Reads the reduced sizes of a CR2, sRAW and mRAW: a lossless JPEG stream of luma for every pixel and chroma for each pair
/// or square of them, which becomes linear red, green and blue.
/// </summary>
internal static class CanonSmallRawDecoder
{
    private const int Channels = 3;
    private const int ChromaZero = 16_384;

    /// <summary>Writes every row of the frame.</summary>
    /// <param name="source">The file.</param>
    /// <param name="offset">The stream's first byte.</param>
    /// <param name="length">The bytes it may take.</param>
    /// <param name="slices">The slices, whose widths count samples of the stream.</param>
    /// <param name="camera">The camera, whose model and firmware tell the colours' form.</param>
    /// <param name="litWidth">The columns that hold the picture; the others become black.</param>
    /// <param name="frame">A frame of three channels.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="MalformedFileException">The stream is damaged or its slices are not the picture's.</exception>
    public static void Decode(
        IByteSource source,
        long offset,
        long length,
        CanonSlices slices,
        CanonCamera camera,
        int litWidth,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        if (camera.SmallRawGains.Length != Channels)
            throw new UnsupportedFormatException($"The Canon {camera.Model}'s small raw states no gains this decoder knows.");

        int luma = ReadStream(source, offset, length, slices, litWidth, frame, context);
        var colors = new Colors(camera, luma);
        for (int y = 0; y < frame.Height; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            Span<short> row = Row(frame, y);
            if (luma > 2 && (y & 1) != 0)
                FillRow(row, Row(frame, y - 1), y + 1 < frame.Height ? Row(frame, y + 1) : default, litWidth);
            FillColumns(row, litWidth);

            // A row's own chroma is still needed by the one below it.
            if (y > 0)
                colors.Convert(Row(frame, y - 1), litWidth);
        }

        colors.Convert(Row(frame, frame.Height - 1), litWidth);
    }

    private static Span<short> Row(RawFrame frame, int y) => MemoryMarshal.Cast<ushort, short>(frame.Row(y));

    // The luma samples of a unit, 2 or 4.
    private static int ReadStream(
        IByteSource source,
        long offset,
        long length,
        CanonSlices slices,
        int litWidth,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        long samples = (long)frame.Width * frame.Height * 2;
        using LosslessJpegReader reader = CanonLosslessDecoder.Open(source, offset, length, samples, frame, context);
        int luma = reader.LumaSamples;
        if (luma == 1)
            throw new MalformedFileException("The CR2's small raw is not subsampled.");

        int unit = reader.SamplesPerUnit;
        int across = slices.Count == 0 ? frame.Width : slices.Width * 2 / unit;
        if (across == 0 || (across & 1) != 0 || (frame.Width & 1) != 0)
            throw new MalformedFileException($"The CR2's small raw of {frame.Width} columns has slices of {across}.");

        int rowSamples = reader.Width * unit;
        byte[] rented = CodecBuffers.Rent(rowSamples * sizeof(ushort));
        try
        {
            Span<short> units = MemoryMarshal.Cast<byte, short>(rented.AsSpan())[..rowSamples];
            int at = rowSamples;
            int streamRow = 0;
            for (int left = 0, slice = 0; left < frame.Width; left += across, slice++)
            {
                int right = slice == slices.Count ? frame.Width : Math.Min(left + across, frame.Width);
                for (int y = 0; y < frame.Height; y += luma / 2)
                {
                    Span<short> row = Row(frame, y);
                    Span<short> below = luma > 2 && y + 1 < frame.Height ? Row(frame, y + 1) : default;
                    for (int x = left; x < right; x += 2, at += unit)
                    {
                        if (at == rowSamples)
                        {
                            if (streamRow++ == reader.Height)
                                throw new MalformedFileException("The CR2's JPEG stream holds fewer samples than its picture.");
                            reader.ReadRow(MemoryMarshal.Cast<short, ushort>(units));
                            at = 0;
                        }

                        Place(units.Slice(at, unit), row[(x * Channels)..], below.IsEmpty ? below : below[(x * Channels)..]);
                    }
                }

                if (right == frame.Width)
                    break;
            }
        }
        finally
        {
            CodecBuffers.Return(rented);
        }

        for (int y = 0; y < frame.Height; y++)
            frame.Row(y)[(litWidth * Channels)..].Clear();
        return luma;
    }

    private static void Place(ReadOnlySpan<short> unit, Span<short> row, Span<short> below)
    {
        row[0] = unit[0];
        row[Channels] = unit[1];
        if (!below.IsEmpty)
        {
            below[0] = unit[2];
            below[Channels] = unit[3];
        }

        row[1] = (short)(unit[^2] - ChromaZero);
        row[2] = (short)(unit[^1] - ChromaZero);
    }

    // The chroma of every other column of a row that has none, from the rows around it.
    private static void FillRow(Span<short> row, ReadOnlySpan<short> above, ReadOnlySpan<short> below, int litWidth)
    {
        for (int i = 0; i < litWidth * Channels; i += 2 * Channels)
        {
            for (int c = i + 1; c < i + Channels; c++)
                row[c] = below.IsEmpty ? above[c] : (short)((above[c] + below[c] + 1) >> 1);
        }
    }

    private static void FillColumns(Span<short> row, int litWidth)
    {
        for (int x = 1; x < litWidth; x += 2)
        {
            int i = x * Channels;
            for (int c = i + 1; c < i + Channels; c++)
                row[c] = x == litWidth - 1 ? row[c - Channels] : (short)((row[c - Channels] + row[c + Channels] + 1) >> 1);
        }
    }

    // The colours' form changed with the EOS 5D Mark II, and back again after the EOS 60D.
    private readonly struct Colors
    {
        private readonly bool _isMatrixed;
        private readonly int _hue;
        private readonly int _lumaZero;
        private readonly int _red;
        private readonly int _green;
        private readonly int _blue;

        public Colors(CanonCamera camera, int luma)
        {
            const uint Eos7D = 0x8000_0250;
            const uint Eos50D = 0x8000_0261;
            const uint Eos1DMarkIV = 0x8000_0281;
            const uint Eos60D = 0x8000_0287;
            const int LastOldFirmware = 1_000_006;
            uint id = camera.Id;
            _isMatrixed = id is CanonModels.Eos5DMarkII or Eos7D or Eos50D or Eos1DMarkIV or Eos60D;
            bool isNew = id >= Eos1DMarkIV || (id == CanonModels.Eos5DMarkII && camera.Firmware > LastOldFirmware);
            _hue = isNew ? (luma - 1) << 1 : luma << 2;
            _lumaZero = id < CanonModels.Eos5DMarkII ? 512 : 0;

            // The stream is as much too dark as the largest gain is over 1; dcraw leaves that to its automatic brightness.
            int[] gains = camera.SmallRawGains;
            int most = gains.Max();
            (_red, _green, _blue) = (gains[0] * most >> 10, gains[1] * most >> 10, gains[2] * most >> 10);
        }

        public void Convert(Span<short> row, int litWidth)
        {
            for (int i = 0; i + Channels <= litWidth * Channels; i += Channels)
            {
                int luma = row[i];
                int red;
                int green;
                int blue;
                if (_isMatrixed)
                {
                    int blueChroma = (short)((row[i + 1] << 2) + _hue);
                    int redChroma = (short)((row[i + 2] << 2) + _hue);
                    red = luma + ((50 * blueChroma + 22_929 * redChroma) >> 14);
                    green = luma + ((-5640 * blueChroma - 11_751 * redChroma) >> 14);
                    blue = luma + ((29_040 * blueChroma - 101 * redChroma) >> 14);
                }
                else
                {
                    int blueChroma = row[i + 1];
                    int redChroma = row[i + 2];
                    luma = (short)(luma - _lumaZero);
                    red = luma + redChroma;
                    blue = luma + blueChroma;
                    green = luma + ((-778 * blueChroma - (redChroma << 11)) >> 12);
                }

                row[i] = Balance(red, _red);
                row[i + 1] = Balance(green, _green);
                row[i + 2] = Balance(blue, _blue);
            }
        }

        private static short Balance(int value, int gain) => (short)Math.Clamp(value * gain >> 10, 0, short.MaxValue);
    }
}
