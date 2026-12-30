// Origin: https://www.libraw.org LibRaw/src/decoders/crx.cpp (crxDecodePlane, crxDecodeLineWithIQuantization, crxUpdateQparam, crxIdwt53FilterTransform, crxHorizontal53, crxConvertPlaneLine)
// Version: 0.22.1, ported to C#.
// Licence: Copyright 2018-2019 Alexey Danilchenko, 2019 Alex Tutubalin, LibRaw LLC, CDDL-1.0 of its two licences (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.LibRaw;

internal static partial class CrxDecoder
{
    /// <summary>One worker: decodes one plane of one tile at a time into the frame.</summary>
    private sealed class PlaneDecoder : IDisposable
    {
        // The largest step a table may give.
        private const int MostStep = 0x168000;

        private readonly Header _header;
        private readonly BandState[] _bands;
        private readonly LevelState[] _levels;
        private readonly int _integers;
        private byte[]? _buffer;
        private Tile _tile = null!;

        public PlaneDecoder(IByteSource source, Header header, Tile[] tiles)
        {
            _header = header;
            _integers = Integers(header, tiles);
            _buffer = CodecBuffers.Rent(HeldBytes(header, tiles));
            _bands = new BandState[header.Bands];
            for (int band = 0; band < _bands.Length; band++)
                _bands[band] = new BandState(new BitStream(source, _buffer, _integers * sizeof(int) + band * WindowBytes));
            _levels = new LevelState[header.Levels];
            for (int level = 0; level < _levels.Length; level++)
                _levels[level] = new LevelState();
        }

        /// <summary>False when it left early because the run has stopped.</summary>
        public bool Decode(Tile tile, int index, RawFrame frame, BandRunner runner)
        {
            _tile = tile;
            Plane plane = tile.Planes[index];
            Start(plane);
            for (int y = 0; y < tile.Height; y++)
            {
                if (!runner.Continue())
                    return false;

                ReadOnlySpan<int> line = _levels.Length == 0 ? _bands[0].Lines.Next() : NextLine(_levels.Length - 1);
                Store(frame, _header, tile, index, y, line[..tile.Width]);
            }

            foreach (BandState band in _bands)
            {
                if (band.Band.Length > 0)
                    band.Stream.CheckRange();
            }

            return true;
        }

        public void Dispose()
        {
            if (_buffer is null)
                return;

            CodecBuffers.Return(_buffer);
            _buffer = null;
        }

        /// <summary>The bytes that a worker rents for these tiles.</summary>
        public static int HeldBytes(Header header, Tile[] tiles) =>
            Integers(header, tiles) * sizeof(int) + header.Bands * WindowBytes;

        private static int Integers(Header header, Tile[] tiles) =>
            tiles.Max(tile => tile.Planes[0].Bands.Sum(BandSpace) + LevelSpace(header, tile));

        private static int BandSpace(Band band) => LineDecoder.Space(band.Width) + band.Width;

        private static int LevelSpace(Header header, Tile tile)
        {
            int space = 0;
            for (int level = 0; level < header.Levels; level++)
                space += LevelState.Space(WidthOf(header, tile, level));
            return space;
        }

        // A level gives the low half of the next one, and the finest the tile.
        private static int WidthOf(Header header, Tile tile, int level) =>
            level == header.Levels - 1 ? tile.Width : tile.Planes[0].Bands[3 * level + 5].Width;

        private static int HeightOf(Header header, Tile tile, int level) =>
            level == header.Levels - 1 ? tile.Height : tile.Planes[0].Bands[3 * level + 4].Height;

        private Span<int> Samples => MemoryMarshal.Cast<byte, int>(_buffer.AsSpan())[.._integers];

        private void Start(Plane plane)
        {
            if (_levels.Length == 0 && plane.Bands[0].Length == 0)
                throw new MalformedFileException("A plane of a lossless CRX tile has no data.");

            int start = 0;
            for (int index = 0; index < _bands.Length; index++)
            {
                Band band = plane.Bands[index];
                BandState state = _bands[index];
                state.Band = band;
                state.Quantizer = band.Quantizer;
                state.Shift = 0;
                state.Row = start;
                Samples.Slice(start, band.Width).Clear();
                if (band.Length > 0)
                {
                    state.Stream.Open(band.Offset, band.Length);
                    bool isLowest = index == 0;
                    state.Lines.Start(
                        _buffer!,
                        start + band.Width,
                        band.Width,
                        band.Height,
                        isLowest && plane.UsesLineAbove,
                        isLowest ? plane.Rounding : 0
                    );
                }

                start += BandSpace(band);
            }

            for (int level = 0; level < _levels.Length; level++)
            {
                _levels[level].Start(start, WidthOf(_header, _tile, level), HeightOf(_header, _tile, level));
                start += LevelState.Space(_levels[level].Width);
            }
        }

        // The next line of a band, times its quantiser.
        private ReadOnlySpan<int> NextBandLine(int index, int level)
        {
            BandState state = _bands[index];
            Span<int> row = Samples.Slice(state.Row, state.Band.Width);
            if (state.Band.Length == 0)
                return row;

            if (_tile.Steps is { } steps)
            {
                int y = state.Lines.Y;
                ReadOnlySpan<int> samples = state.Lines.Next();
                ref readonly Band band = ref state.Band;
                int line = Math.Clamp(y - band.LinesAbove, 0, band.Height - band.LinesAbove - band.LinesBelow - 1);
                ScaleByTable(samples, steps.Row(level, line, _tile.Height), band, row);
                return row;
            }

            if (state.Band.ChangesQuantizer)
                state.ReadQuantizer();
            int step = StepOf(state.Quantizer);
            ReadOnlySpan<int> stored = state.Lines.Next();
            if (step == 1)
                return stored;

            for (int x = 0; x < row.Length; x++)
                row[x] = stored[x] * step;
            return row;
        }

        private static void ScaleByTable(ReadOnlySpan<int> samples, ReadOnlySpan<int> steps, in Band band, Span<int> row)
        {
            int last = row.Length - band.ColumnsLeft - band.ColumnsRight - 1;
            int x = 0;
            while (x < row.Length)
            {
                int column = Math.Clamp(x - band.ColumnsLeft, 0, last);
                int entry = column >> band.StepShift;
                int end =
                    entry == last >> band.StepShift
                        ? row.Length
                        : Math.Min(row.Length, band.ColumnsLeft + ((entry + 1) << band.StepShift));
                int step = Math.Clamp(band.StepBase + (int)(((uint)steps[entry] * band.StepScale) >> 3), 1, MostStep);
                for (; x < end; x++)
                    row[x] = samples[x] * step;
            }
        }

        // The next line of what the bands up to a level hold, the inverse of the 5/3 filter in both directions. Odd lines lie
        // between two even ones, so that an even line is made with the odd one before it.
        private ReadOnlySpan<int> NextLine(int index)
        {
            LevelState level = _levels[index];
            bool hasTop = (_tile.Neighbours & Sides.Top) != 0;
            bool hasBottom = (_tile.Neighbours & Sides.Bottom) != 0;
            int y = level.Y++;
            if (y == 0)
            {
                ReadHalf(index, false, level.Low);
                if (hasTop)
                    ReadHalf(index, true, level.HighAbove);
                ReadHalf(index, true, level.High);
                LiftEven(level.Low, hasTop ? level.HighAbove : level.High, level.High, level.Even, level.Width);
                return Row(level.Even, level.Width);
            }

            if ((y & 1) == 0)
            {
                (level.Even, level.NextEven) = (level.NextEven, level.Even);
                return Row(level.Even, level.Width);
            }

            Span<int> odd = Row(level.Odd, level.Width);
            ReadOnlySpan<int> even = Row(level.Even, level.Width);
            if (y + 1 == level.Height && !hasBottom)
            {
                Lift(odd, Row(level.High, level.Width), even, even, LiftingStep.AddHalf);
                return odd;
            }

            (level.HighAbove, level.High) = (level.High, level.HighAbove);
            ReadHalf(index, false, level.Low);
            bool hasHigh = y + 2 < level.Height || hasBottom;
            if (hasHigh)
                ReadHalf(index, true, level.High);
            LiftEven(level.Low, level.HighAbove, hasHigh ? level.High : level.HighAbove, level.NextEven, level.Width);
            Lift(odd, Row(level.HighAbove, level.Width), even, Row(level.NextEven, level.Width), LiftingStep.AddHalf);
            return odd;
        }

        private Span<int> Row(int start, int width) => Samples.Slice(start, width);

        private void LiftEven(int low, int above, int below, int target, int width) =>
            Lift(Row(target, width), Row(low, width), Row(above, width), Row(below, width), LiftingStep.SubtractQuarter);

        // The filter is the reversible one of JPEG 2000.
        private static void Lift(
            Span<int> target,
            ReadOnlySpan<int> source,
            ReadOnlySpan<int> before,
            ReadOnlySpan<int> after,
            LiftingStep step
        ) => WaveletKernels.Lift(target, source, before, after, step, SimdSupport.Detected);

        // One line of the vertically low or high half of a level.
        private void ReadHalf(int index, bool isHigh, int target)
        {
            LevelState level = _levels[index];
            int band = 3 * index + (isHigh ? 2 : 0);
            ReadOnlySpan<int> low = band != 0 && !isHigh ? NextLine(index - 1) : NextBandLine(band, index);
            ReadOnlySpan<int> high = NextBandLine(band + 1, index);
            Merge(low, high, Row(level.Scratch, LevelState.ScratchOf(level.Width)), Row(target, level.Width), _tile.Neighbours);
        }

        // The horizontal inverse of the filter.
        private static void Merge(
            ReadOnlySpan<int> low,
            ReadOnlySpan<int> high,
            Span<int> scratch,
            Span<int> target,
            Sides neighbours
        )
        {
            int count = target.Length >> 1;
            Span<int> odds = scratch[..count];
            Span<int> evens = scratch[count..];
            bool hasLeft = (neighbours & Sides.Left) != 0;
            bool hasRight = (neighbours & Sides.Right) != 0;

            // Those with a high sample on both sides, then the outer ones, which take their only one twice.
            int first = hasLeft ? 0 : 1;
            int whole = (hasRight ? count + 1 : count) - first;
            Lift(
                evens.Slice(first, whole),
                low.Slice(first, whole),
                high[..whole],
                high.Slice(1, whole),
                LiftingStep.SubtractQuarter
            );
            if (!hasLeft)
                evens[0] = low[0] - ((high[0] + 1) >> 1);
            ReadOnlySpan<int> between = high.Slice(1 - first, count);
            if (!hasRight)
                evens[count] = (target.Length & 1) != 0 ? low[count] - ((between[^1] + 1) >> 1) : evens[count - 1];

            Lift(odds, between, evens[..count], evens.Slice(1, count), LiftingStep.AddHalf);
            WaveletKernels.Interleave(
                MemoryMarshal.Cast<int, uint>(evens),
                MemoryMarshal.Cast<int, uint>(odds),
                MemoryMarshal.Cast<int, uint>(target),
                SimdSupport.Detected
            );
        }
    }

    private sealed class BandState(BitStream stream)
    {
        // Read-only once a plane has started.
        public Band Band;

        public BitStream Stream { get; } = stream;

        public LineDecoder Lines { get; } = new(stream);

        public int Quantizer { get; set; }

        public int Shift { get; set; }

        /// <summary>The place of the band's line after its quantiser.</summary>
        public int Row { get; set; }

        /// <summary>Reads the change that stands before a line.</summary>
        public void ReadQuantizer()
        {
            var bits = new BitStream.Bits(Stream);
            uint code = bits.ReadCode(Shift, LongestStepRun, EscapedStepBits);
            bits.Save();
            Quantizer += Signed(code);
            Shift = NextShift(Shift, (int)code);
            if (Quantizer < 0 || Shift > MostStepShift)
                throw new MalformedFileException("The quantiser of a CRX band leaves its range.");
        }
    }

    // The lines of a wavelet level that the next ones need, as places in the worker's integers.
    private sealed class LevelState
    {
        private const int Lines = 6;

        public int Width { get; private set; }

        public int Height { get; private set; }

        /// <summary>The line that comes next.</summary>
        public int Y { get; set; }

        public int Low { get; private set; }

        public int HighAbove { get; set; }

        public int High { get; set; }

        public int Even { get; set; }

        public int NextEven { get; set; }

        public int Odd { get; private set; }

        /// <summary>The odd and the even samples of a line before they are joined.</summary>
        public int Scratch { get; private set; }

        // The even ones take in the first one of a neighbour.
        public static int ScratchOf(int width) => 2 * (width >> 1) + 1;

        public static int Space(int width) => Lines * width + ScratchOf(width);

        public void Start(int start, int width, int height)
        {
            Width = width;
            Height = height;
            Y = 0;
            Low = start;
            HighAbove = start + width;
            High = start + 2 * width;
            Even = start + 3 * width;
            NextEven = start + 4 * width;
            Odd = start + 5 * width;
            Scratch = start + 6 * width;
        }
    }
}
