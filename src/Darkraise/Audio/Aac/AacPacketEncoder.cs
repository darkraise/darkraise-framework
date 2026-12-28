using Darkraise.Audio.Encoders;
using Darkraise.Audio.Flac;
using Darkraise.Media;
using MediaAacConfig = Darkraise.Media.Codecs.AacConfig;

namespace Darkraise.Audio.Aac;

/// <summary>Encodes sound as AAC of low complexity.</summary>
internal sealed class AacPacketEncoder : AudioPacketEncoder
{
    private const int Length = AacChannel.Length;

    // The buffer that every decoder has for a channel.
    private const int MostBits = 6144;

    // Below it the noise is far from being heard, and more bits would be wasted.
    private const float Lowest = -12;

    private readonly AacElementEncoder[] _elements;
    private readonly float[] _block;
    private readonly FlacBitWriter _bits = new();
    private readonly float _meanBits;
    private readonly int _reservoir;
    private float _saved;
    private float _level;
    private readonly int _most;
    private int _loudFrames;

    // The frame that the block after the next one completes; the first one only fills what is held back.
    private long _next = -2 * Length;

    internal AacPacketEncoder(int sampleRate, int channels, int bitRate)
        : base(TrackOf(sampleRate, channels), sampleRate, Length)
    {
        int rate = Track.SampleRate,
            rateIndex = AacTables.Rates.IndexOf(rate);
        _block = new float[Length * channels];
        AacSlot[] slots = AacLayout.Of(LayoutOf(channels)).Slots;
        int wide = channels - slots.Count(slot => slot.Part == AacPart.Low),
            end = (int)(Math.Min(rate / 2f, Highest(bitRate / wide)) / rate * 2 * Length),
            lowEnd = Math.Max(8, 400 * 2 * Length / rate);
        // Players tell the parts of a kind apart by their numbers.
        _elements =
        [
            .. slots.Select(
                (slot, i) =>
                    new AacElementEncoder(
                        slot with
                        {
                            Tag = slots.Take(i).Count(other => other.Part == slot.Part),
                        },
                        rateIndex,
                        slot.Part == AacPart.Low ? lowEnd : end
                    )
            ),
        ];
        // No frame may have more bits than the buffer of a player.
        _most = MostBits * wide;
        _meanBits = Math.Min((float)bitRate * Length / rate, _most);
        _reservoir = (int)(_most - _meanBits);
        _saved = _reservoir / 2f;
    }

    private static int LayoutOf(int channels) =>
        channels switch
        {
            1 or 2 or 3 or 5 or 6 => channels,
            8 => 12,
            _ => throw new ArgumentOutOfRangeException(
                nameof(channels),
                channels,
                "AAC is encoded with 1, 2, 3, 5, 6 or 8 channels."
            ),
        };

    private static MediaTrack TrackOf(int sampleRate, int channels)
    {
        // The last rate, 7350, has no bands of its own.
        const int LowComplexity = 2,
            LowestRate = 11;
        int index = 0;
        // The lowest rate that loses nothing.
        while (index < LowestRate && AacTables.Rates[index + 1] >= sampleRate)
            index++;
        int rate = AacTables.Rates[index];
        return new MediaTrack
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Aac,
            TimeBase = MediaTimeBase.PerSecond(rate),
            SampleRate = rate,
            Channels = channels,
            CodecData = MediaAacConfig.Write(LowComplexity, index, LayoutOf(channels)),
        };
    }

    // How high the sounds go that the bits of a channel suffice for.
    private static float Highest(int bitRate)
    {
        ReadOnlySpan<(int Rate, float Hertz)> steps =
        [
            (16_000, 7000),
            (32_000, 12_500),
            (48_000, 15_500),
            (64_000, 17_000),
            (96_000, 20_000),
            (128_000, 22_000),
        ];
        if (bitRate <= steps[0].Rate)
            return steps[0].Hertz;
        for (int i = 1; i < steps.Length; i++)
        {
            (int low, float from) = steps[i - 1];
            (int high, float to) = steps[i];
            if (bitRate <= high)
                return from + (to - from) * (bitRate - low) / (high - low);
        }

        return steps[^1].Hertz;
    }

    private protected override void Encode(ReadOnlySpan<float> block)
    {
        block.CopyTo(_block);
        EncodeFrame(long.MaxValue);
    }

    private protected override void EncodeLast(ReadOnlySpan<float> block)
    {
        block.CopyTo(_block);
        _block.AsSpan(block.Length).Clear();
        while (Frames > 0 && _next < Frames)
        {
            EncodeFrame(Frames);
            _block.AsSpan().Clear();
        }
    }

    private void EncodeFrame(long end)
    {
        const float Loudest = 2;
        foreach (ref float sample in _block.AsSpan())
            sample = Math.Clamp(sample, -Loudest, Loudest);
        foreach (AacElementEncoder element in _elements)
            element.Begin(_block, Channels);
        long time = _next;
        _next += Length;
        if (time < -Length)
            return;
        float level = Balance();
        byte[] packet = Write();
        // The plan does not count all bits.
        for (int i = 1; 8 * packet.Length > _most && i <= 20; i++)
        {
            level += .1f * i;
            Plan(level);
            packet = Write();
        }

        _saved = Math.Min(_reservoir, _saved + _meanBits - 8 * packet.Length);
        Add(packet, time, Math.Min(time + Length, end) - time);
    }

    private byte[] Write()
    {
        _bits.Clear();
        foreach (AacElementEncoder element in _elements)
            element.Write(_bits);
        _bits.Write((uint)AacPart.End, 3);
        return _bits.Finish().ToArray();
    }

    // Finds the price of a bit. It changes slowly, so that hard frames get more bits, as long as the average and the buffer allow it.
    private float Balance()
    {
        const int Spare = 200,
            Settling = 12;
        float most = _meanBits + Math.Max(0, _saved) - Spare,
            level = _level - (_reservoir == 0 ? 0 : 1.5f * (_saved / _reservoir - .5f));
        int bits = Plan(level);
        // Silence tells nothing about the sound.
        if (bits > _meanBits / 8)
        {
            float wanted = Math.Min(most, 1.1f * _meanBits);
            if (_loudFrames < Settling)
            {
                level = Search(level, bits, wanted, .03f);
                bits = Plan(level);
                _level += (level - _level) / (_loudFrames + 1);
            }
            else
            {
                _level = Math.Max(_level + .05f * Math.Min(bits / _meanBits - 1, 2), Lowest);
            }

            _loudFrames++;
        }

        for (int i = 0; bits > most && i < 20; i++)
        {
            level += Math.Max(.25f, 2 * MathF.Log2(bits / Math.Max(most, 100)));
            bits = Plan(level);
        }

        return level;
    }

    private float Search(float level, int bits, float wanted, float near)
    {
        // Two steps of the level are about as many bits as the values have.
        float low = Lowest,
            high = 60;
        for (int i = 0; i < 12 && Math.Abs(bits / wanted - 1) > near; i++)
        {
            if (bits > wanted)
                low = level;
            else
                high = level;
            float next = level + Math.Clamp(3 * MathF.Log2(Math.Max(bits, 1) / wanted), -8, 8);
            level = next > low && next < high ? next : (low + high) / 2;
            bits = Plan(level);
        }

        return level;
    }

    private int Plan(float level)
    {
        float price = MathF.Pow(2, level);
        int sum = 0;
        foreach (AacElementEncoder element in _elements)
            sum += element.Plan(price);
        return sum;
    }
}
