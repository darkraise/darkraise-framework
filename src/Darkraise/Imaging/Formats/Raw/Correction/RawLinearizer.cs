using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>Runs a frame's stored corrections, linearisation and linear corrections.</summary>
internal static class RawLinearizer
{
    /// <summary>
    /// How many samples the corrections of one list may touch for each pixel of the largest picture the limits allow. Without
    /// a bound, a list of a few bytes an opcode could keep a processor busy for hours. The lists of 37 files of cameras and
    /// phones touch one to six samples for each pixel of their own picture.
    /// </summary>
    public const int MostPasses = 16;

    /// <summary>
    /// The active area with black at 0 and white at 65535, rounded to nearest and clipped at both ends, after both of the
    /// frame's lists of corrections; a float frame is scaled the same way and its picture is 16-bit too. The frame's buffer is
    /// reused in place, so the frame holds no samples afterwards.
    /// The caller disposes the picture, and the frame in any case.
    /// </summary>
    /// <exception cref="MalformedFileException">
    /// The stored corrections leave nothing of the active area, a correction does not fit the picture it gets, or a white
    /// level is not above the black levels as they are rounded here.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">
    /// The corrections of one list hold more than the limits allow, or touch more samples than <see cref="MostPasses"/> allows.
    /// </exception>
    public static RawPicture Linearize(RawFrame frame, RawDecodeContext context)
    {
        RawFrameFacts facts = frame.Facts;
        RawPicture picture = frame.IsFloat ? ScaleFloats(frame, context) : ScaleIntegers(frame, context);
        return Apply(picture, facts.LinearCorrections, context, BufferBytes(frame));
    }

    /// <summary>
    /// The bytes of a frame's buffer, which its picture keeps: more than the picture's own samples take when those are floats
    /// or the active area is smaller than the frame.
    /// </summary>
    public static long BufferBytes(RawFrame frame) =>
        (long)frame.Width * frame.Height * frame.Channels * (frame.IsFloat ? sizeof(float) : sizeof(ushort));

    /// <summary>
    /// Runs corrections in order, each on the last one's result, and gives back the final picture; refuses a list that passes
    /// the limits before the first one runs. Disposes <paramref name="picture"/> or its successor when one fails.
    /// </summary>
    /// <param name="picture">The picture; its buffer is reused or given back.</param>
    /// <param name="corrections">The corrections.</param>
    /// <param name="context">The limits, the workers and the token.</param>
    /// <param name="heldBytes">
    /// What the decode holds before the first correction runs: the whole buffer behind <paramref name="picture"/>, which is
    /// <see cref="BufferBytes"/> after <see cref="Linearize"/>, and what the caller keeps beside it.
    /// </param>
    /// <exception cref="ImageLimitExceededException">
    /// The corrections and <paramref name="heldBytes"/> together pass MaxDecompressedBytes, or the corrections touch more
    /// samples than <see cref="MostPasses"/> allows.
    /// </exception>
    public static RawPicture Apply(
        RawPicture picture,
        IReadOnlyList<RawCorrection> corrections,
        RawDecodeContext context,
        long heldBytes
    )
    {
        try
        {
            CheckList(picture, corrections, context.Limits, heldBytes);
            foreach (RawCorrection correction in corrections)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                picture = correction.Apply(picture, context);
            }

            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    private static void CheckList(
        RawPicture picture,
        IReadOnlyList<RawCorrection> corrections,
        DecodeLimits limits,
        long heldBytes
    )
    {
        long whole = (long)picture.Width * picture.Height * picture.Channels;
        ArgumentOutOfRangeException.ThrowIfLessThan(heldBytes, whole * sizeof(ushort));
        long bytes = heldBytes;
        long touched = 0;
        long mostTouched = Math.Min(limits.MaxPixels, long.MaxValue / MostPasses) * MostPasses;
        foreach (RawCorrection correction in corrections)
        {
            long extra = correction.ExtraBytes(picture.Width, picture.Height, picture.Channels);
            bytes += extra;
            if (bytes > limits.MaxDecompressedBytes || extra > Array.MaxLength)
            {
                throw new ImageLimitExceededException(
                    $"The corrections of a {picture.Width}x{picture.Height} picture need {bytes} bytes with what the decode holds already; the MaxDecompressedBytes limit is {limits.MaxDecompressedBytes}."
                );
            }

            touched += correction switch
            {
                AreaCorrection part => part.Area.Inside(picture).Samples,
                ListedBadPixelCorrection list => whole + list.SamplesOfRectangles(picture),
                _ => whole,
            };
            if (touched > mostTouched)
            {
                throw new ImageLimitExceededException(
                    $"The {corrections.Count} corrections of a {picture.Width}x{picture.Height} picture touch more than {mostTouched} samples, {MostPasses} times the MaxPixels limit."
                );
            }
        }
    }

    private static RawPicture ScaleIntegers(RawFrame frame, RawDecodeContext context)
    {
        RawFrameFacts facts = frame.Facts;
        int stride = frame.Width * frame.Channels * sizeof(ushort);
        var whole = new RawPicture(frame.TakeSamples(), 0, stride, frame.Width, frame.Height, frame.Channels, facts.Mosaic);
        // The pattern starts at the active area, and these corrections get the whole frame.
        RawPicture picture = Apply(
            whole,
            [
                .. facts.StoredCorrections.Select(correction =>
                    correction is BadPixelCorrection bad ? bad.WithPatternAt(facts.ActiveArea.X, facts.ActiveArea.Y) : correction
                ),
            ],
            context,
            BufferBytes(frame)
        );
        try
        {
            picture = picture.Trim(CutToPicture(facts.ActiveArea, picture));
            using var levels = new LevelRows(facts.Levels, picture, isFloat: false, context.Limits, BufferBytes(frame));
            RawPicture linear = picture;
            CorrectionRows.Run(
                linear.Height,
                context,
                y =>
                {
                    Span<ushort> row = linear.Row(y);
                    if (facts.Levels.Table is { } table)
                    {
                        foreach (ref ushort sample in row)
                            sample = table[Math.Min(sample, table.Length - 1)];
                    }

                    levels.Scale(y, row);
                }
            );
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    // A row of 16-bit samples takes the first half of its own row of floats.
    private static RawPicture ScaleFloats(RawFrame frame, RawDecodeContext context)
    {
        RawFrameFacts facts = frame.Facts;
        RectI active = facts.ActiveArea;
        int stride = frame.Width * frame.Channels * sizeof(float);
        int left = active.X * frame.Channels * sizeof(float);
        int length = active.Width * frame.Channels;
        byte[] samples = frame.TakeSamples();
        var picture = new RawPicture(
            samples,
            active.Y * stride,
            stride,
            active.Width,
            active.Height,
            frame.Channels,
            facts.Mosaic
        );
        try
        {
            using var levels = new LevelRows(facts.Levels, picture, isFloat: true, context.Limits, BufferBytes(frame));
            CorrectionRows.Run(
                picture.Height,
                context,
                y =>
                {
                    ReadOnlySpan<float> stored = MemoryMarshal.Cast<byte, float>(
                        samples.AsSpan((active.Y + y) * stride + left, length * sizeof(float))
                    );
                    levels.Scale(y, stored, picture.Row(y));
                }
            );
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    private static RectI CutToPicture(RectI area, RawPicture picture)
    {
        int right = Math.Min(area.X + area.Width, picture.Width);
        int bottom = Math.Min(area.Y + area.Height, picture.Height);
        if (area.X >= right || area.Y >= bottom)
            throw new MalformedFileException("The corrections of the stored samples leave nothing of the active area.");
        return new RectI(area.X, area.Y, right - area.X, bottom - area.Y);
    }

    /// <summary>
    /// The levels laid out sample by sample: one row of black for each row of the black pattern, the columns' deltas in it,
    /// and one row of scales. White is counted from the largest black that any one sample of the picture has.
    /// </summary>
    private sealed class LevelRows : IDisposable
    {
        // Adobe's reader keeps the levels of integer samples in steps of 1/256. Where black changes across the picture, it also
        // rounds the scaled black, and then the scaled sample, to such steps before it rounds to a sample. The gain maps of
        // phones multiply the sample this leaves, so another order of rounding shows as several levels there.
        private const double Steps = 256;
        private const double HalfStep = 0.5 / Steps;

        private readonly int _patternRows;
        private readonly int _length;
        private readonly double[]? _rowDeltas;
        private readonly bool _isFloat;
        private readonly bool _inSteps;
        private readonly bool _isBlackScaled;
        private readonly byte[] _buffer;

        public LevelRows(RawLevels levels, RawPicture picture, bool isFloat, DecodeLimits limits, long heldBytes)
        {
            int channels = picture.Channels;
            _isFloat = isFloat;
            _patternRows = Math.Min(levels.BlackRows, picture.Height);
            _length = picture.Width * channels;
            _rowDeltas = levels.BlackDeltaRows;
            bool changesAcross = levels.BlackColumns > 1 || levels.BlackDeltaColumns is not null;
            _inSteps = !isFloat && (changesAcross || levels.BlackRows > 1 || _rowDeltas is not null);
            _isBlackScaled = _inSteps && (changesAcross || _rowDeltas is null);
            long bytes = (_patternRows + 1L) * _length * sizeof(double);
            if (bytes > Math.Min(limits.MaxDecompressedBytes - heldBytes, Array.MaxLength))
            {
                throw new ImageLimitExceededException(
                    $"The levels of a picture {picture.Width} pixels wide need {bytes} bytes beside the {heldBytes} the decode holds; the MaxDecompressedBytes limit is {limits.MaxDecompressedBytes}."
                );
            }

            _buffer = CodecBuffers.Rent((int)bytes);
            Span<double> scale = Part(_patternRows);
            scale[..channels].Fill(double.NegativeInfinity);
            for (int y = 0; y < _patternRows; y++)
            {
                double rowDelta = _rowDeltas is null ? 0 : LargestDelta(y, picture.Height);
                Span<double> black = Part(y);
                for (int i = 0; i < _length; i++)
                {
                    (int x, int channel) = Math.DivRem(i, channels);
                    double level = levels.Black[(y * levels.BlackColumns + x % levels.BlackColumns) * channels + channel];
                    black[i] = Kept(level) + Kept(levels.BlackDeltaColumns?[x] ?? 0);
                    scale[channel] = Math.Max(scale[channel], black[i] + rowDelta);
                }
            }

            for (int i = 0; i < channels; i++)
            {
                double range = levels.White[i] - scale[i];
                if (!(range > 0))
                {
                    CodecBuffers.Return(_buffer);
                    throw new MalformedFileException(
                        $"The white level {levels.White[i]} is not above the black level {scale[i]}."
                    );
                }

                scale[i] = _inSteps ? ushort.MaxValue / range : 1 / range;
            }

            for (int i = channels; i < _length; i++)
                scale[i] = scale[i - channels];
            if (!_isBlackScaled)
                return;
            for (int y = 0; y < _patternRows; y++)
            {
                Span<double> black = Part(y);
                for (int i = 0; i < _length; i++)
                    black[i] = Round(black[i] * scale[i]);
            }
        }

        public void Scale(int y, Span<ushort> row)
        {
            ReadOnlySpan<double> black = Part(y % _patternRows)[..row.Length];
            ReadOnlySpan<double> scale = Part(_patternRows)[..row.Length];
            double rowDelta = RowDelta(y);
            if (!_inSteps)
            {
                for (int i = 0; i < row.Length; i++)
                    row[i] = CorrectionRows.Clip((row[i] - black[i]) * scale[i] * ushort.MaxValue);
            }
            else if (_rowDeltas is null)
            {
                for (int i = 0; i < row.Length; i++)
                    row[i] = CorrectionRows.Clip(row[i] * scale[i] - black[i] + HalfStep);
            }
            else if (_isBlackScaled)
            {
                for (int i = 0; i < row.Length; i++)
                    row[i] = CorrectionRows.Clip(row[i] * scale[i] - black[i] - Round(rowDelta * scale[i]) + HalfStep);
            }
            else
            {
                for (int i = 0; i < row.Length; i++)
                    row[i] = CorrectionRows.Clip(row[i] * scale[i] - Round((black[i] + rowDelta) * scale[i]) + HalfStep);
            }
        }

        public void Scale(int y, ReadOnlySpan<float> stored, Span<ushort> row)
        {
            ReadOnlySpan<double> black = Part(y % _patternRows);
            ReadOnlySpan<double> scale = Part(_patternRows);
            double rowDelta = RowDelta(y);
            for (int i = 0; i < row.Length; i++)
                row[i] = CorrectionRows.Clip((stored[i] - black[i] - rowDelta) * scale[i] * ushort.MaxValue);
        }

        public void Dispose() => CodecBuffers.Return(_buffer);

        // An integer frame's levels are rounded to steps, a float frame's are taken as they are.
        private double Kept(double level) => _isFloat ? level : Round(level);

        private double RowDelta(int y) => _rowDeltas is null ? 0 : Kept(_rowDeltas[y]);

        private static double Round(double value) => Math.Floor(value * Steps + 0.5) / Steps;

        private double LargestDelta(int patternRow, int height)
        {
            double largest = double.NegativeInfinity;
            for (int y = patternRow; y < height; y += _patternRows)
                largest = Math.Max(largest, RowDelta(y));
            return largest;
        }

        private Span<double> Part(int index) =>
            MemoryMarshal.Cast<byte, double>(_buffer.AsSpan(index * _length * sizeof(double), _length * sizeof(double)));
    }
}
