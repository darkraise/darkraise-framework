// Origin: https://www.libraw.org LibRaw/src/decoders/crx.cpp (crxLoadRaw, crxSetupImageData, crxConvertPlaneLine)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2018-2019 Alexey Danilchenko, 2019 Alex Tutubalin, LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

/// <summary>
/// Canon CRX, the picture of a CR3 file: the four places of the mosaic as planes in one or more tiles, lossless, or as 5/3
/// wavelets of one to three levels with a quantiser for a band or a table of them.
/// </summary>
internal static partial class CrxDecoder
{
    private const int LinesPerTransform = 64;

    /// <summary>Checks the header, and the table of tiles and bands against the file, as <see cref="Decode"/> does.</summary>
    /// <exception cref="FileFormatException">The stream is damaged, or of a form no camera is known to write.</exception>
    public static void Check(IByteSource source, RawStream stream, ReadOnlySpan<byte> payload, RawDecodeContext context) =>
        ReadLayout(source, stream, Header.Read(payload), context);

    /// <summary>Fills a frame of the size its header states.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">The track's sample.</param>
    /// <param name="payload">The payload of the track's CMP1 box.</param>
    /// <param name="frame">A frame of one channel.</param>
    /// <param name="context">The decode.</param>
    /// <exception cref="FileFormatException">The stream is damaged, or of a form no camera is known to write.</exception>
    /// <exception cref="ImageLimitExceededException">MaxDecompressedBytes does not hold the frame and one worker.</exception>
    public static void Decode(
        IByteSource source,
        RawStream stream,
        ReadOnlySpan<byte> payload,
        RawFrame frame,
        RawDecodeContext context
    )
    {
        var header = Header.Read(payload);
        if (frame.Width != header.Width || frame.Height != header.Height || frame.Channels != 1 || frame.IsFloat)
        {
            throw new MalformedFileException(
                $"The CRX stream holds {header.Width}x{header.Height} samples, and its file states {frame.Width}x{frame.Height}."
            );
        }

        context.WorkersBeside(frame, 0, Math.Clamp(header.TableBytes, 1, MostTableBytes), 1);
        Tile[] tiles = ReadLayout(source, stream, header, context);
        int units = tiles.Length * header.Planes;
        long steps = tiles.Where(tile => tile.StepsLength != 0).Sum(tile => StepTable.Bytes(tile, header.Levels));
        int count = context.WorkersBeside(frame, steps, PlaneDecoder.HeldBytes(header, tiles), units);
        var workers = new List<PlaneDecoder>();
        try
        {
            if (header.Version == Header.QuantizerVersion)
                ReadSteps(source, header, tiles, context);
            while (workers.Count < count)
                workers.Add(new PlaneDecoder(source, header, tiles));

            var runner = new BandRunner(units, context.CancellationToken);
            runner.Run(
                workers,
                (worker, unit) => worker.Decode(tiles[unit / header.Planes], unit % header.Planes, frame, runner),
                static (_, _) => { }
            );
            if (header.Encoding == TransformedEncoding)
                RestoreMosaic(frame, header, context);
        }
        finally
        {
            workers.ForEach(worker => worker.Dispose());
            foreach (Tile tile in tiles)
                tile.Steps?.Dispose();
        }
    }

    private static Tile[] ReadLayout(IByteSource source, RawStream stream, Header header, RawDecodeContext context)
    {
        if (stream.Offset < 0 || stream.Length < 0 || stream.Offset > source.Length - stream.Length)
            throw new MalformedFileException($"The CRX stream, {stream.Length} bytes at {stream.Offset}, passes the file's end.");
        if (stream.Length > context.Limits.MaxInputBytes)
        {
            throw new ImageLimitExceededException(
                $"The CRX stream takes {stream.Length} bytes; a decode may read {context.Limits.MaxInputBytes}."
            );
        }

        if (header.TableBytes > stream.Length)
            throw new MalformedFileException($"The table of a CRX stream takes {header.TableBytes} bytes of {stream.Length}.");

        int length = (int)Math.Min(header.TableBytes, MostTableBytes);
        byte[] table = CodecBuffers.Rent(length);
        try
        {
            if (source.ReadAt(stream.Offset, table.AsSpan(0, length)) < length)
                throw new MalformedFileException("The file ends inside the table of a CRX stream.");

            var bands = new RawStreamRange(stream.Offset + header.TableBytes, stream.Length - header.TableBytes);
            return new LayoutReader(header, table.AsSpan(0, length), bands).Read(context.CancellationToken);
        }
        finally
        {
            CodecBuffers.Return(table);
        }
    }

    private static void ReadSteps(IByteSource source, Header header, Tile[] tiles, RawDecodeContext context)
    {
        if (tiles.All(tile => tile.StepsLength == 0))
            return;
        if (header.Levels == 0)
            throw new UnsupportedFormatException("A CRX quantiser table without wavelets is not supported.");

        byte[] window = CodecBuffers.Rent(WindowBytes);
        try
        {
            var stream = new BitStream(source, window, 0);
            foreach (Tile tile in tiles)
            {
                if (tile.StepsLength == 0)
                    continue;

                stream.Open(tile.StepsOffset, tile.StepsLength);
                tile.Steps = StepTable.Read(stream, tile, header.Levels, context.CancellationToken);
            }
        }
        finally
        {
            CodecBuffers.Return(window);
        }
    }

    // Workers write to one row at once, but never to the same sample.
    private static void Store(RawFrame frame, Header header, Tile tile, int plane, int y, ReadOnlySpan<int> line)
    {
        if (header.Planes == 1)
        {
            int middle = 1 << (header.Bits - 1);
            Span<ushort> row = frame.Row(tile.Y + y).Slice(tile.X, line.Length);
            for (int x = 0; x < line.Length; x++)
                row[x] = (ushort)Math.Clamp(middle + line[x], 0, 2 * middle - 1);
            return;
        }

        int place = plane ^ header.MosaicLayout;
        Span<ushort> target = frame.Row(2 * (tile.Y + y) + (place >> 1))[(2 * tile.X + (place & 1))..];
        if (header.Encoding == TransformedEncoding)
        {
            for (int x = 0; x < line.Length; x++)
                target[2 * x] = (ushort)line[x];
            return;
        }

        int half = 1 << (header.Bits - 1);
        int offset = header.Encoding == SignedEncoding ? 0 : half;
        for (int x = 0; x < line.Length; x++)
            target[2 * x] = (ushort)(Math.Clamp(line[x], -half, half - 1) + offset);
    }

    // The planes of encoding 3 stand in the places of the mosaic they are to become.
    private static void RestoreMosaic(RawFrame frame, Header header, RawDecodeContext context)
    {
        int rows = frame.Height / 2;
        int parts = (rows + LinesPerTransform - 1) / LinesPerTransform;
        var runner = new BandRunner(parts, context.CancellationToken);
        runner.Run(
            new int[Math.Min(context.Workers, parts)],
            (_, part) =>
            {
                for (int y = part * LinesPerTransform; y < Math.Min(rows, (part + 1) * LinesPerTransform); y++)
                {
                    if (!runner.Continue())
                        return false;
                    RestoreRow(frame.Row(2 * y), frame.Row(2 * y + 1), header);
                }

                return true;
            },
            static (_, _) => { }
        );
    }

    private static void RestoreRow(Span<ushort> top, Span<ushort> bottom, Header header)
    {
        const int Fraction = 10;
        const int Half = 1 << (Fraction - 1);
        int layout = header.MosaicLayout;
        int middle = 1 << (header.TransformedBits - 1) << Fraction;
        int most = (1 << header.TransformedBits) - 1;
        Span<ushort> cell = stackalloc ushort[4];
        for (int x = 0; x + 1 < top.Length; x += 2)
        {
            (cell[0], cell[1], cell[2], cell[3]) = (top[x], top[x + 1], bottom[x], bottom[x + 1]);
            int light = middle + ((short)cell[layout] << Fraction);
            int blue = (short)cell[1 ^ layout];
            int greens = (short)cell[2 ^ layout];
            int red = (short)cell[3 ^ layout];
            int green = light - 168 * blue - 585 * red;
            // Twice the mean of the greens.
            int mean = (Magnitude(green) + Half) >> (Fraction - 1) & ~1;
            mean = green < 0 ? -mean : mean;
            cell[layout] = Clamp((light + 1510 * red + Half) >> Fraction);
            cell[1 ^ layout] = Clamp((greens + mean + 1) >> 1);
            cell[2 ^ layout] = Clamp((mean - greens + 1) >> 1);
            cell[3 ^ layout] = Clamp((light + 1927 * blue + Half) >> Fraction);
            (top[x], top[x + 1], bottom[x], bottom[x + 1]) = (cell[0], cell[1], cell[2], cell[3]);
        }

        ushort Clamp(int value) => (ushort)Math.Clamp(value, 0, most);
    }
}
