using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Sony;

/// <summary>
/// Sony's lossless compression: tiles that are each a lossless JPEG of four components, whose unit is one 2x2 cell of the
/// sensor's pattern, row by row.
/// </summary>
/// <param name="Width">The columns of a tile, even.</param>
/// <param name="Height">The rows of a tile, even.</param>
/// <param name="Offsets">The first byte of each tile, row by row of tiles.</param>
/// <param name="Lengths">The bytes of each.</param>
internal sealed record SonyTiles(int Width, int Height, long[] Offsets, long[] Lengths)
{
    private const int CellSide = 2;
    private const int CellSamples = CellSide * CellSide;

    /// <summary>Fills every row of <paramref name="frame"/>, each tile on one of the context's workers.</summary>
    /// <exception cref="UnsupportedFormatException">A tile's samples are arranged in another way.</exception>
    /// <exception cref="MalformedFileException">A tile is damaged or smaller than its place.</exception>
    /// <exception cref="ImageLimitExceededException">MaxDecompressedBytes does not hold the frame and one worker.</exception>
    public void Decode(IByteSource source, RawFrame frame, RawDecodeContext context)
    {
        var workers = new Worker[context.WorkersBeside(frame, 0, Worker.Bytes(Width), Offsets.Length)];
        int ready = 0;
        try
        {
            for (; ready < workers.Length; ready++)
                workers[ready] = new Worker(Width);

            var runner = new BandRunner(Offsets.Length, context.CancellationToken);
            runner.Run(workers, (worker, tile) => Decode(source, frame, runner, worker, tile, context), (_, _) => { });
        }
        finally
        {
            for (int i = 0; i < ready; i++)
                workers[i].Dispose();
        }
    }

    private bool Decode(IByteSource source, RawFrame frame, BandRunner runner, Worker worker, int tile, RawDecodeContext context)
    {
        int across = (frame.Width + Width - 1) / Width;
        int left = tile % across * Width;
        int top = tile / across * Height;
        int columns = Math.Min(Width, frame.Width - left);
        int rows = Math.Min(Height, frame.Height - top);
        using LosslessJpegReader reader =
            LosslessJpegReader.TryOpen(
                source,
                Offsets[tile],
                Lengths[tile],
                (long)Width * Height,
                false,
                context,
                worker.Window,
                worker.Above
            ) ?? throw new UnsupportedFormatException("A tile of the Sony raw picture is a JPEG that is not lossless.");
        if (reader.SamplesPerUnit != CellSamples || reader.LumaSamples != 1)
        {
            throw new UnsupportedFormatException(
                $"A tile of the Sony raw picture has {reader.SamplesPerUnit} samples a unit, not the {CellSamples} of a cell."
            );
        }

        if (reader.Width * CellSide < columns || reader.Height * CellSide < rows)
        {
            throw new MalformedFileException(
                $"A tile of the Sony raw picture has {reader.Width}x{reader.Height} cells for {columns}x{rows} samples."
            );
        }

        Span<ushort> units = MemoryMarshal.Cast<byte, ushort>(worker.Row.AsSpan())[..(reader.Width * CellSamples)];
        for (int y = 0; y < rows; y += CellSide)
        {
            if (!runner.Continue())
                return false;
            reader.ReadRow(units);
            for (int line = 0; line < CellSide && y + line < rows; line++)
            {
                Span<ushort> row = frame.Row(top + y + line).Slice(left, columns);
                ReadOnlySpan<ushort> cells = units[(line * CellSide)..];
                for (int x = 0; x < row.Length; x++)
                    row[x] = cells[x / CellSide * CellSamples + x % CellSide];
            }
        }

        return true;
    }

    // What one thread needs: the reader's two buffers, and a row of units.
    private sealed class Worker(int tileWidth) : IDisposable
    {
        public byte[] Window { get; } = CodecBuffers.Rent(LosslessJpegReader.WindowBytes);

        public byte[] Above { get; } = CodecBuffers.Rent(RowBytes(tileWidth));

        public byte[] Row { get; } = CodecBuffers.Rent(RowBytes(tileWidth));

        public void Dispose()
        {
            CodecBuffers.Return(Window);
            CodecBuffers.Return(Above);
            CodecBuffers.Return(Row);
        }

        public static long Bytes(int tileWidth) => LosslessJpegReader.WindowBytes + 2L * RowBytes(tileWidth);

        private static int RowBytes(int tileWidth) => tileWidth * CellSide * sizeof(ushort);
    }
}
