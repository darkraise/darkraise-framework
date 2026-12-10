namespace Darkraise.Audio;

/// <summary>
/// The envelope of an audio stream in a number of columns: the minimum and maximum sample of the frames under each
/// column, per lane. A stream of one or two channels has a lane per channel; one of more channels has one lane, the
/// envelope of all of them.
/// </summary>
public sealed class WaveformPeaks
{
    private const int ReadFrames = 4096;

    // Blocks are merged in pairs once there are more than this many per column, so a column's edge is placed within a
    // block of at most half a column.
    private const int BlocksPerColumn = 4;

    private readonly float[] _minimum;
    private readonly float[] _maximum;

    private WaveformPeaks(int lanes, int columns, long frameCount, float[] minimum, float[] maximum)
    {
        Lanes = lanes;
        Columns = columns;
        FrameCount = frameCount;
        _minimum = minimum;
        _maximum = maximum;
    }

    /// <summary>The number of lanes: 1 or 2.</summary>
    public int Lanes { get; }

    /// <summary>The number of columns.</summary>
    public int Columns { get; }

    /// <summary>The frames the stream held when it was read to its end.</summary>
    public long FrameCount { get; }

    /// <summary>The lowest sample under each column of <paramref name="lane"/>.</summary>
    /// <param name="lane">The lane, from 0.</param>
    public ReadOnlySpan<float> Minimum(int lane) => _minimum.AsSpan(LaneStart(lane), Columns);

    /// <summary>The highest sample under each column of <paramref name="lane"/>.</summary>
    /// <param name="lane">The lane, from 0.</param>
    public ReadOnlySpan<float> Maximum(int lane) => _maximum.AsSpan(LaneStart(lane), Columns);

    /// <summary>
    /// Reads <paramref name="stream"/> from its position to its end and spreads the frames read over
    /// <paramref name="columns"/>. A stream shorter than the columns repeats each frame under the columns it covers; an
    /// empty one is flat at 0.
    /// </summary>
    /// <param name="stream">The stream, read by this call alone until it returns.</param>
    /// <param name="columns">The number of columns.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The peaks.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="columns"/> is not positive.</exception>
    /// <exception cref="Darkraise.Imaging.FileFormatException">The data is malformed or passes a limit.</exception>
    /// <exception cref="OperationCanceledException">The read was cancelled.</exception>
    public static WaveformPeaks Compute(AudioStream stream, int columns, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(columns);
        cancellationToken.ThrowIfCancellationRequested();

        int channels = stream.Info.Channels;
        int lanes = channels <= 2 ? channels : 1;
        var blocks = new BlockEnvelope(lanes, columns * BlocksPerColumn);
        var buffer = new float[ReadFrames * channels];
        long frames = 0;
        int read;
        while ((read = stream.Read(buffer, cancellationToken)) > 0)
        {
            for (int frame = 0; frame < read; frame++)
            {
                ReadOnlySpan<float> samples = buffer.AsSpan(frame * channels, channels);
                if (lanes == channels)
                {
                    for (int lane = 0; lane < lanes; lane++)
                        blocks.Add(frames, lane, samples[lane], samples[lane]);
                }
                else
                {
                    float low = samples[0];
                    float high = samples[0];
                    for (int channel = 1; channel < channels; channel++)
                    {
                        low = Math.Min(low, samples[channel]);
                        high = Math.Max(high, samples[channel]);
                    }
                    blocks.Add(frames, 0, low, high);
                }
                frames++;
            }
        }

        var minimum = new float[lanes * columns];
        var maximum = new float[lanes * columns];
        if (frames > 0)
            blocks.Spread(frames, columns, minimum, maximum);
        return new WaveformPeaks(lanes, columns, frames, minimum, maximum);
    }

    private int LaneStart(int lane)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(lane);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(lane, Lanes);
        return lane * Columns;
    }

    /// <summary>Per-lane minimum and maximum of blocks of frames whose size doubles to keep their count bounded.</summary>
    private sealed class BlockEnvelope(int lanes, int maxBlocks)
    {
        private readonly float[] _low = new float[lanes * (maxBlocks + 1)];
        private readonly float[] _high = new float[lanes * (maxBlocks + 1)];
        private long _blockFrames = 1;
        private int _count;

        public void Add(long frame, int lane, float low, float high)
        {
            long block = frame / _blockFrames;
            if (block > maxBlocks)
            {
                Merge();
                block = frame / _blockFrames;
            }
            if (block >= _count)
            {
                for (int l = 0; l < lanes; l++)
                {
                    _low[(int)block * lanes + l] = float.PositiveInfinity;
                    _high[(int)block * lanes + l] = float.NegativeInfinity;
                }
                _count = (int)block + 1;
            }

            int at = (int)block * lanes + lane;
            _low[at] = Math.Min(_low[at], low);
            _high[at] = Math.Max(_high[at], high);
        }

        public void Spread(long frames, int columns, float[] minimum, float[] maximum)
        {
            for (int column = 0; column < columns; column++)
            {
                long start = column * frames / columns;
                long end = Math.Max(start + 1, (column + 1) * frames / columns);
                int first = (int)(start / _blockFrames);
                int last = (int)((end - 1) / _blockFrames);
                for (int lane = 0; lane < lanes; lane++)
                {
                    float low = float.PositiveInfinity;
                    float high = float.NegativeInfinity;
                    for (int block = first; block <= last; block++)
                    {
                        low = Math.Min(low, _low[block * lanes + lane]);
                        high = Math.Max(high, _high[block * lanes + lane]);
                    }
                    minimum[lane * columns + column] = low;
                    maximum[lane * columns + column] = high;
                }
            }
        }

        private void Merge()
        {
            int merged = (_count + 1) / 2;
            for (int block = 0; block < merged; block++)
            {
                int left = 2 * block;
                int right = Math.Min(left + 1, _count - 1);
                for (int lane = 0; lane < lanes; lane++)
                {
                    _low[block * lanes + lane] = Math.Min(_low[left * lanes + lane], _low[right * lanes + lane]);
                    _high[block * lanes + lane] = Math.Max(_high[left * lanes + lane], _high[right * lanes + lane]);
                }
            }
            _count = merged;
            _blockFrames *= 2;
        }
    }
}
