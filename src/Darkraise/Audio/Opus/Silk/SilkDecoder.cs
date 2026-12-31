namespace Darkraise.Audio.Opus.Silk;

/// <summary>Decodes the part of Opus that was made for voices, as libopus does to the last bit.</summary>
internal sealed class SilkDecoder(int channels)
{
    // Two samples of the frame before stand before each.
    private const int Before = 2;
    private const int MostOutput = 960;

    private readonly SilkChannel[] _channels = [new(), new()];
    private readonly short[][] _frames = [new short[SilkChannel.MostLength + Before], new short[SilkChannel.MostLength + Before]];
    private readonly short[] _resampled = new short[MostOutput];
    private readonly short[][] _last = [new short[Before], new short[Before]];
    private readonly int[] _predictions = new int[2];
    private int _coded;
    private bool _wasMiddleOnly;

    /// <summary>The pitch in samples of 48 kHz; 0 without a voice.</summary>
    internal int Pitch { get; private set; }

    internal void Reset()
    {
        foreach (SilkChannel channel in _channels)
            channel.Reset();
        foreach (short[] last in _last)
            Array.Clear(last);
        Array.Clear(_predictions);
        (_coded, _wasMiddleOnly, Pitch) = (0, false, 0);
    }

    /// <summary>Decodes the next frame of 10 or 20 ms.</summary>
    /// <param name="range">The packet; null when it is lost.</param>
    /// <param name="isFirst">Whether it is the first of a packet.</param>
    /// <param name="coded">How many channels the packet has.</param>
    /// <param name="rate">Thousands of samples a second.</param>
    /// <param name="duration">Milliseconds of the packet.</param>
    /// <param name="target">Gets 48 samples for each millisecond and channel.</param>
    /// <returns>How many for each channel.</returns>
    internal int Decode(OpusRangeDecoder? range, bool isFirst, int coded, int rate, int duration, Span<short> target)
    {
        SilkChannel first = _channels[0],
            second = _channels[1];
        if (isFirst)
        {
            for (int i = 0; i < coded; i++)
                _channels[i].FramesDecoded = 0;
        }

        if (coded > _coded)
            second.Reset();
        bool isLeavingStereo = coded == 1 && _coded == 2 && rate == first.Rate;
        if (first.FramesDecoded == 0)
        {
            for (int i = 0; i < coded; i++)
                _channels[i].SetFormat(rate, duration);
        }

        if (channels == 2 && coded == 2 && _coded == 1)
        {
            Array.Clear(_predictions);
            Array.Clear(_last[1]);
            second.Resampler.CopyFrom(first.Resampler);
        }

        _coded = coded;
        Span<int> predictions = stackalloc int[2];
        predictions.Clear();
        bool isMiddleOnly = false;
        if (range is not null && first.FramesDecoded == 0)
            ReadHeader(range, predictions, ref isMiddleOnly);
        if (coded == 2)
        {
            if (range is not null)
            {
                ReadPredictions(range, predictions);
                isMiddleOnly = !second.IsActive[first.FramesDecoded] && ReadIsMiddleOnly(range);
            }
            else
            {
                _predictions.CopyTo(predictions);
            }

            if (!isMiddleOnly && _wasMiddleOnly)
                second.Restart();
        }

        int length = first.Length;
        bool hasSide = range is null ? !_wasMiddleOnly : !isMiddleOnly;
        for (int i = 0; i < coded; i++)
        {
            Span<short> own = _frames[i].AsSpan(Before, length);
            if (i == 0 || hasSide)
            {
                SilkCoding coding =
                    first.FramesDecoded - i <= 0 ? SilkCoding.Alone
                    : i > 0 && _wasMiddleOnly ? SilkCoding.AloneWithoutScale
                    : SilkCoding.AfterAnother;
                _channels[i].Decode(range, coding, own);
            }
            else
            {
                own.Clear();
            }

            _channels[i].FramesDecoded++;
        }

        if (channels == 2 && coded == 2)
            Separate(predictions, first.Rate, length);
        else
            Shift(0, length);
        int count = length * 48 / first.Rate;
        for (int i = 0; i < channels; i++)
        {
            if (i < coded)
            {
                _channels[i].Resampler.Run(_frames[i].AsSpan(1, length), _resampled);
            }
            else if (isLeavingStereo)
            {
                second.Resampler.Run(_frames[0].AsSpan(1, length), _resampled);
            }

            for (int k = 0; k < count; k++)
                target[k * channels + i] = _resampled[k];
        }

        Pitch = first.KindBefore == SilkChannel.Voiced ? first.LagBefore * (48 / first.Rate) : 0;
        if (range is not null)
        {
            _wasMiddleOnly = isMiddleOnly;
            return count;
        }

        for (int i = 0; i < coded; i++)
            _channels[i].GainStep = 10;
        return count;
    }

    private void ReadHeader(OpusRangeDecoder range, Span<int> predictions, ref bool isMiddleOnly)
    {
        ReadOnlySpan<byte> two = [203, 150, 0],
            three = [215, 195, 166, 125, 110, 82, 0];
        Span<bool> hasCopies = stackalloc bool[2];
        for (int n = 0; n < _coded; n++)
        {
            for (int i = 0; i < _channels[n].FramesPerPacket; i++)
                _channels[n].IsActive[i] = range.ReadBit(1);
            hasCopies[n] = range.ReadBit(1);
        }

        for (int n = 0; n < _coded; n++)
        {
            SilkChannel channel = _channels[n];
            Array.Clear(channel.HasCopy);
            if (!hasCopies[n])
                continue;
            int frames = channel.FramesPerPacket,
                copies = frames == 1 ? 1 : range.ReadChoice(frames == 2 ? two : three) + 1;
            for (int i = 0; i < frames; i++)
                channel.HasCopy[i] = (copies >> i & 1) != 0;
        }

        // Copies of the frames before are of no use when those are there.
        for (int i = 0; i < _channels[0].FramesPerPacket; i++)
        {
            for (int n = 0; n < _coded; n++)
            {
                SilkChannel channel = _channels[n];
                if (!channel.HasCopy[i])
                    continue;
                if (_coded == 2 && n == 0)
                {
                    ReadPredictions(range, predictions);
                    if (!_channels[1].HasCopy[i])
                        isMiddleOnly = ReadIsMiddleOnly(range);
                }

                channel.SkipCopy(range, i > 0 && channel.HasCopy[i - 1] ? SilkCoding.AfterAnother : SilkCoding.Alone);
            }
        }
    }

    private static bool ReadIsMiddleOnly(OpusRangeDecoder range) => range.ReadChoice([64, 0]) != 0;

    private static void ReadPredictions(OpusRangeDecoder range, Span<int> predictions)
    {
        const int Tenth = 6554;
        ReadOnlySpan<byte> thirds = [171, 85, 0],
            fifths = [205, 154, 102, 51, 0];
        int joint = range.ReadChoice(SilkTables.StereoJoint);
        for (int i = 0; i < 2; i++)
        {
            int step = range.ReadChoice(thirds) + 3 * (i == 0 ? joint / 5 : joint % 5),
                part = range.ReadChoice(fifths),
                low = SilkTables.StereoSteps[step],
                width = SilkMath.MultiplyLow(SilkTables.StereoSteps[step + 1] - low, Tenth);
            predictions[i] = low + width * (2 * part + 1);
        }

        predictions[0] -= predictions[1];
    }

    // Puts the end of the frame before in front of a frame, and keeps its own.
    private void Shift(int channel, int length)
    {
        Span<short> frame = _frames[channel];
        _last[channel].CopyTo(frame);
        frame.Slice(length, Before).CopyTo(_last[channel]);
    }

    // Makes left and right of the middle and of what the side has more than the middle tells.
    private void Separate(ReadOnlySpan<int> predictions, int rate, int length)
    {
        Shift(0, length);
        Shift(1, length);
        Span<short> middle = _frames[0],
            side = _frames[1];
        int change = 8 * rate,
            share = (1 << 16) / change,
            first = _predictions[0],
            second = _predictions[1],
            firstStep = SilkMath.Round((short)(predictions[0] - first) * (short)share, 16),
            secondStep = SilkMath.Round((short)(predictions[1] - second) * (short)share, 16);
        for (int i = 0; i < length; i++)
        {
            (first, second) = i < change ? (first + firstStep, second + secondStep) : (predictions[0], predictions[1]);
            int sum = middle[i] + middle[i + 2] + (middle[i + 1] << 1) << 9;
            sum = (side[i + 1] << 8) + SilkMath.MultiplyLow(sum, first);
            sum += SilkMath.MultiplyLow(middle[i + 1] << 11, second);
            side[i + 1] = SilkMath.Clamp16(SilkMath.Round(sum, 8));
        }

        predictions.CopyTo(_predictions);
        for (int i = 1; i <= length; i++)
        {
            int left = middle[i] + side[i],
                right = middle[i] - side[i];
            middle[i] = SilkMath.Clamp16(left);
            side[i] = SilkMath.Clamp16(right);
        }
    }
}
