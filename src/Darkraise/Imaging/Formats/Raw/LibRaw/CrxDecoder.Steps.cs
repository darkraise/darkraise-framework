// Origin: https://www.libraw.org LibRaw/src/decoders/crx.cpp (crxReadQP, crxDecodeGolombTop, crxDecodeGolombNormal, crxMakeQStep)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2018-2019 Alexey Danilchenko, 2019 Alex Tutubalin, LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

internal static partial class CrxDecoder
{
    private const int LongestStepRun = 22;
    private const int EscapedStepBits = 8;
    private const int MostStepShift = 7;

    private static ReadOnlySpan<byte> StepBases => [0x28, 0x2D, 0x33, 0x39, 0x40, 0x48];

    // The step doubles every six quantisers.
    private static int StepOf(int quantizer)
    {
        int step = StepBases[quantizer % 6];
        int octave = quantizer / 6;
        return octave >= 6 ? step << (octave - 6) : step >> (6 - octave);
    }

    /// <summary>
    /// The quantiser table of a tile: one entry for eight samples of a line of the finest level, and the same averaged over
    /// two and four lines for the coarser ones.
    /// </summary>
    private sealed class StepTable : IDisposable
    {
        private const int FirstQuantizer = 4;

        private readonly int _finest;
        private readonly int _size;
        private byte[]? _buffer;

        private StepTable(Tile tile, int levels)
        {
            Width = WidthOf(tile);
            _finest = levels - 1;
            _size = Width * RowsBefore(tile.Height, levels);
            _buffer = CodecBuffers.Rent(_size * sizeof(int));
        }

        public int Width { get; }

        /// <summary>The entries of a line of a level; level 0 is the coarsest.</summary>
        public ReadOnlySpan<int> Row(int level, int line, int tileHeight) =>
            Values.Slice(Width * (RowsBefore(tileHeight, _finest - level) + line), Width);

        /// <summary>Reads a tile's table.</summary>
        /// <param name="stream">The stream, opened at the table.</param>
        /// <param name="tile">The tile.</param>
        /// <param name="levels">The wavelet levels, 1-3.</param>
        /// <param name="cancellationToken">Checked for every line.</param>
        public static StepTable Read(BitStream stream, Tile tile, int levels, CancellationToken cancellationToken)
        {
            var table = new StepTable(tile, levels);
            try
            {
                table.ReadQuantizers(stream, (tile.Height + 1) >> 1, cancellationToken);
                for (int level = 0; level < levels - 1; level++)
                    table.Average(level, tile.Height);
                foreach (ref int value in table.Values)
                    value = StepOf(value);
                return table;
            }
            catch
            {
                table.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (_buffer is null)
                return;

            CodecBuffers.Return(_buffer);
            _buffer = null;
        }

        private Span<int> Values => MemoryMarshal.Cast<byte, int>(_buffer.AsSpan())[.._size];

        /// <summary>The bytes that the table of a tile rents.</summary>
        public static long Bytes(Tile tile, int levels) => (long)WidthOf(tile) * RowsBefore(tile.Height, levels) * sizeof(int);

        private static int WidthOf(Tile tile) => (tile.Width + 7) >> 3;

        // The rows of so many levels, the finest first.
        private static int RowsBefore(int tileHeight, int levels)
        {
            int rows = 0;
            for (int level = 1; level <= levels; level++)
                rows += (tileHeight + (1 << level) - 1) >> level;
            return rows;
        }

        private void ReadQuantizers(BitStream stream, int rows, CancellationToken cancellationToken)
        {
            var bits = new BitStream.Bits(stream);
            Span<int> values = Values;
            int shift = 0;
            for (int row = 0; row < rows; row++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                Span<int> line = values.Slice(row * Width, Width);
                ReadOnlySpan<int> above = row == 0 ? default : values.Slice((row - 1) * Width, Width);
                int left = row == 0 ? FirstQuantizer : above[0];
                int aboveLeft = left;
                for (int x = 0; x < line.Length; x++)
                {
                    int here = row == 0 ? left : above[x];
                    // The first one is counted from the sample above it, whatever lies left of that.
                    int prediction = row == 0 || x == 0 ? here : LineDecoder.Predict(left, here, aboveLeft);
                    uint code = bits.ReadCode(shift, LongestStepRun, EscapedStepBits);
                    left = prediction + Signed(code);
                    if (left < 0)
                        throw new MalformedFileException("The quantiser table of a CRX tile holds a negative number.");
                    if (row > 0 && x < line.Length - 1)
                        code = (code + 2 * (uint)Magnitude(above[x + 1] - here)) >> 1;
                    shift = NextShift(shift, (int)code, MostStepShift);
                    aboveLeft = here;
                    line[x] = left;
                }
            }

            bits.Save();
            stream.CheckRange();
        }

        private void Average(int level, int tileHeight)
        {
            Span<int> values = Values;
            int coarseness = _finest - level;
            int lines = 1 << coarseness;
            int finestRows = (tileHeight + 1) >> 1;
            int rows = (tileHeight + (2 << coarseness) - 1) >> (coarseness + 1);
            int start = Width * RowsBefore(tileHeight, coarseness);
            for (int row = 0; row < rows; row++)
            {
                Span<int> target = values.Slice(start + row * Width, Width);
                target.Clear();
                for (int line = 0; line < lines; line++)
                {
                    ReadOnlySpan<int> source = values.Slice(Width * Math.Min(row * lines + line, finestRows - 1), Width);
                    for (int x = 0; x < target.Length; x++)
                        target[x] += source[x];
                }

                for (int x = 0; x < target.Length; x++)
                    target[x] >>= coarseness;
            }
        }
    }
}
