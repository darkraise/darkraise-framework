using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Resampling;
using Darkraise.Video;
using Darkraise.Video.Encoders;

namespace Darkraise.Transcoding;

/// <summary>
/// Makes the pictures of a video as large as another one has them, and turns them upright. Their colours have half the rows and columns
/// afterwards. One thread uses it.
/// </summary>
/// <param name="width">How wide the pictures become.</param>
/// <param name="height">How high they become.</param>
/// <param name="rotation">By how many degrees they are turned clockwise: 0, 90, 180 or 270.</param>
/// <param name="color">What their colours mean.</param>
/// <param name="threads">How many threads work on a picture.</param>
internal sealed class PictureScaler(int width, int height, int rotation, CicpColour color, int threads)
{
    // A thread is not worth less.
    private const int LeastRows = 32;

    // How many samples may be kept while a picture is made. Those that keep their shape need far fewer.
    private const long MostKept = 1 << 24;

    private readonly PicturePool<ushort> _pool = new(
        (width, height),
        ((width + 1) / 2, (height + 1) / 2),
        ((width + 1) / 2, (height + 1) / 2)
    );
    private readonly Dictionary<(int From, int To, double Shift, double Pace), ResampleWeights> _weights = [];
    private PicturePool<ushort>? _converted;

    /// <summary>What the colours of the video mean, where its pictures do not say so; null when that is what the new ones do.</summary>
    internal CicpColour? Source { get; init; }

    /// <summary>Makes the picture that is shown at a time. The frame stays the caller's.</summary>
    internal VideoFrame Scale(VideoFrame frame, TimeSpan time)
    {
        CicpColour told = ColorOf(frame);
        if (told.FullRange != color.FullRange || MatrixOf(told.Matrix) != MatrixOf(color.Matrix))
        {
            using VideoFrame own = Convert(frame, told);
            return Scale(own, time);
        }

        if (rotation == 0 && (frame.Width, frame.Height, frame.Chroma) == (width, height, ChromaFormat.Yuv420))
            return frame.Share(time, color);

        // Those of another size are of a stream that changed it.
        if (_weights.Count > 32)
            _weights.Clear();
        Picture<ushort> picture = _pool.Take();
        try
        {
            for (int plane = 0; plane < 3; plane++)
            {
                if (plane < frame.PlaneCount)
                    ScalePlane(frame, plane, picture);
                else
                    picture.Planes[plane].AsSpan().Fill((ushort)(1 << frame.BitDepth - 1));
            }

            return new VideoFrame(picture, width, height, frame.BitDepth, ChromaFormat.Yuv420, color)
            {
                Time = time,
                Duration = frame.Duration,
                IsKey = frame.IsKey,
            };
        }
        finally
        {
            picture.Release();
        }
    }

    // What does not say what its colours mean has those of the video.
    private CicpColour ColorOf(VideoFrame frame)
    {
        const int Untold = 2;
        CicpColour video = Source ?? color;
        return frame.Color is not { } told ? video
            : told.Matrix == Untold ? told with { Matrix = video.Matrix }
            : told;
    }

    // Two numbers stand for BT.601.
    private static int MatrixOf(int matrix) => matrix == 5 ? 6 : matrix;

    // Goes over red, green and blue.
    private VideoFrame Convert(VideoFrame frame, CicpColour told)
    {
        int depth = frame.BitDepth > 8 ? 10 : 8;
        (int, int) half = ((frame.Width + 1) / 2, (frame.Height + 1) / 2);
        if (_converted is null || _converted.Sizes[0] != (frame.Width, frame.Height))
            _converted = new PicturePool<ushort>((frame.Width, frame.Height), half, half);
        Picture<ushort> picture = _converted.Take();
        try
        {
            using VideoFrame own = frame.Share(frame.Time, told);
            using PixelBuffer pixels = own.ToPixels();
            SourcePictures.Convert(pixels, picture, depth, color);
            return new VideoFrame(picture, frame.Width, frame.Height, depth, ChromaFormat.Yuv420, color)
            {
                Duration = frame.Duration,
                IsKey = frame.IsKey,
            };
        }
        finally
        {
            picture.Release();
        }
    }

    private void ScalePlane(VideoFrame frame, int plane, Picture<ushort> picture)
    {
        (int fromWidth, int fromHeight) = frame.GetPlaneSize(plane);
        (int stride, int rows) = picture.Sizes[plane];
        bool isSideways = rotation is 90 or 270;
        (int toWidth, int toHeight) = isSideways ? (rows, stride) : (stride, rows);
        // The last sample of the colours stands for one pixel alone when their number is odd.
        bool isHalfWide = plane > 0 && frame.Chroma is ChromaFormat.Yuv420 or ChromaFormat.Yuv422,
            isHalfHigh = plane > 0 && frame.Chroma is ChromaFormat.Yuv420 or ChromaFormat.Yuv440;
        double paceAcross = (isHalfWide ? frame.Width / 2.0 : frame.Width) / toWidth,
            paceDown = (isHalfHigh ? frame.Height / 2.0 : frame.Height) / toHeight;
        (double across, double down) = plane == 0 ? (0, 0) : ShiftsOf(isHalfWide, paceAcross, paceDown);
        ResampleWeights horizontal = WeightsOf(fromWidth, toWidth, across, paceAcross),
            vertical = WeightsOf(fromHeight, toHeight, down, paceDown);
        ushort[] target = picture.Planes[plane];
        int most = (1 << frame.BitDepth) - 1;
        int bands = Math.Clamp(toHeight / LeastRows, 1, threads);
        if ((long)vertical.Stride * toWidth * bands > MostKept)
            throw new ImageLimitExceededException(
                $"A picture of {frame.Width} x {frame.Height} pixels has too different a shape from the first ones of the video."
            );
        if (bands == 1)
            ScaleBand(0);
        else
            Parallel.For(0, bands, new ParallelOptions { MaxDegreeOfParallelism = bands }, ScaleBand);

        void ScaleBand(int band)
        {
            int first = (int)((long)toHeight * band / bands),
                end = (int)((long)toHeight * (band + 1) / bands);
            // Rows that were made narrower, each at its number modulo how many a row below is made of.
            int kept = vertical.Stride;
            float[] narrow = new float[kept * toWidth];
            float[] wide = new float[fromWidth];
            float[] sums = new float[toWidth];
            ushort[] samples = new ushort[fromWidth];
            int next = 0;
            for (int row = first; row < end; row++)
            {
                int from = vertical.First(row);
                ReadOnlySpan<float> taps = vertical.Row(row);
                for (next = Math.Max(next, from); next < from + taps.Length; next++)
                {
                    frame.CopyRow(plane, next, samples);
                    for (int i = 0; i < samples.Length; i++)
                        wide[i] = samples[i];
                    ResamplePasses.Horizontal(wide, RowOf(next), 1, horizontal);
                }

                sums.AsSpan().Clear();
                int tap = 0;
                for (; tap + 4 <= taps.Length; tap += 4)
                    ResamplePasses.VerticalFour(
                        RowOf(from + tap),
                        RowOf(from + tap + 1),
                        RowOf(from + tap + 2),
                        RowOf(from + tap + 3),
                        sums,
                        taps.Slice(tap, 4)
                    );
                for (; tap < taps.Length; tap++)
                    ResamplePasses.Vertical(RowOf(from + tap), sums, taps[tap]);
                Put(sums, row);
            }

            Span<float> RowOf(int row) => narrow.AsSpan(row % kept * toWidth, toWidth);
        }

        void Put(float[] sums, int row)
        {
            // Where the first sample goes, and how far each next one is.
            (int at, int step) = rotation switch
            {
                90 => (stride - 1 - row, stride),
                180 => ((rows - row) * stride - 1, -1),
                270 => ((rows - 1) * stride + row, -stride),
                _ => (row * stride, 1),
            };
            for (int i = 0; i < sums.Length; i++, at += step)
                target[at] = (ushort)Math.Clamp((int)(sums[i] + 0.5f), 0, most);
        }
    }

    // A sample of the colours stands at the first of two columns and between two rows, and has to do so when it was turned too.
    private (double Across, double Down) ShiftsOf(bool isHalfWide, double paceAcross, double paceDown)
    {
        const double Quarter = 0.25;
        (double across, double down) = rotation switch
        {
            90 => (0, Quarter),
            180 => (Quarter, 0),
            270 => (0, -Quarter),
            _ => (-Quarter, 0.0),
        };
        return (across * paceAcross + (isHalfWide ? Quarter : 0), down * paceDown);
    }

    private ResampleWeights WeightsOf(int from, int to, double shift, double pace)
    {
        if (!_weights.TryGetValue((from, to, shift, pace), out ResampleWeights? weights))
        {
            const ResampleFilter Filter = ResampleFilter.Lanczos3;
            weights = ResampleWeights.Build(
                Filter,
                0,
                from,
                to,
                new byte[ResampleWeights.StorageLength(Filter, from, to)],
                shift,
                pace
            );
            _weights[(from, to, shift, pace)] = weights;
        }

        return weights;
    }
}
