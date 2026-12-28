using Darkraise.Audio.Encoders;
using Darkraise.Media;
using Darkraise.Media.Codecs;

namespace Darkraise.Audio.Vorbis;

/// <summary>
/// Encodes sound as Vorbis: long windows of 2,048 samples and short ones of 256 where a sound begins suddenly, noise as far below the sound
/// as hearing needs, and pairs of channels told as one and what the other differs by where that is shorter.
/// </summary>
internal sealed class VorbisPacketEncoder : AudioPacketEncoder
{
    private const int Length = SoundFrames.Length,
        ShortLength = SoundFrames.ShortLength,
        MostChannels = 255,
        // The difference in a pair can be twice as much.
        Greatest = VorbisResidueWriter.Most / 2;

    // The measure that hearing takes, and what makes the decoder's of it.
    private const float Scale = 65536,
        LongShare = 1f / (1 << 25),
        ShortShare = 1f / (1 << 22);

    private static readonly float[] s_rise = Slope(Length);
    private static readonly float[] s_shortRise = Slope(ShortLength);

    private readonly SoundFrames _frames;
    private readonly BandHearing[] _hearing;
    private readonly Block _long;
    private readonly Block _short;
    private readonly (int First, int Second)[] _pairs;
    private readonly float[] _block;
    private readonly float[][] _spectrum;
    private readonly float[] _weights = new float[SoundFrames.ShortCount * 64];
    private readonly float[][] _noise;
    private readonly VorbisBitWriter _bits = new();
    private readonly float _share;
    private float _loudest;

    // Where the first frame that is told has its middle; the one before only fills what is held back.
    private long _next = -Length;
    private long _ready;

    internal VorbisPacketEncoder(int sampleRate, int channels, VorbisEncoderOptions options)
        : base(TrackOf(sampleRate, channels), sampleRate, Length)
    {
        int[] order = ChannelOrder.FromVorbis(channels);
        _frames = new SoundFrames([.. order.Select((_, i) => Array.IndexOf(order, i))], s_rise, s_shortRise, false);
        _pairs = PairsOf(channels);
        (_long, _short) = (new Block(sampleRate, Length, 43, channels), new Block(sampleRate, ShortLength, 15, channels));
        _hearing = [.. order.Select(_ => new BandHearing(_long.Floor.Bands, _short.Floor.Bands, sampleRate))];
        _block = new float[Length * channels];
        _spectrum = [.. order.Select(_ => new float[Length])];
        _noise = [.. order.Select(_ => new float[SoundFrames.ShortCount * 64])];
        _share = ShareOf(options.Quality);
        Track = Track with { CodecData = PacketLacing.Join([Identification(), Comments(options.Comments), Setup()]) };
    }

    // How much noise there is, from 0 as the smallest files have it to 1.
    private static float ShareOf(float quality) => MathF.Pow(10, -Math.Clamp(quality, 0, 1) * 3.6f) * 60;

    private static MediaTrack TrackOf(int sampleRate, int channels)
    {
        if (channels > MostChannels)
            throw new ArgumentOutOfRangeException(nameof(channels), channels, "Vorbis has at most 255 channels.");
        return new MediaTrack
        {
            Kind = MediaKind.Audio,
            Codec = MediaCodecs.Vorbis,
            TimeBase = MediaTimeBase.PerSecond(sampleRate),
            SampleRate = sampleRate,
            Channels = channels,
        };
    }

    // Left and right in the format's order: the left channel is before the centre, and the right one behind it.
    private static (int First, int Second)[] PairsOf(int channels) =>
        channels switch
        {
            2 => [(0, 1)],
            3 => [(0, 2)],
            4 => [(0, 1), (2, 3)],
            5 or 6 => [(0, 2), (3, 4)],
            7 => [(0, 2), (3, 4)],
            8 => [(0, 2), (3, 4), (5, 6)],
            _ => [],
        };

    private static float[] Slope(int length) =>
        [
            .. Enumerable
                .Range(0, length)
                .Select(i => (float)Math.Sin(Math.PI / 2 * Math.Pow(Math.Sin((i + .5) / length * Math.PI / 2), 2))),
        ];

    private protected override void Encode(ReadOnlySpan<float> block)
    {
        block.CopyTo(_block);
        EncodeFrame(long.MaxValue);
    }

    private protected override void EncodeLast(ReadOnlySpan<float> block)
    {
        block.CopyTo(_block);
        _block.AsSpan(block.Length).Clear();
        while (Frames > 0 && _ready < Frames)
        {
            EncodeFrame(Frames);
            _block.AsSpan().Clear();
        }
    }

    private void EncodeFrame(long end)
    {
        const float Loudest = 2,
            Forgetting = .995f;
        foreach (ref float sample in _block.AsSpan())
            sample = Math.Clamp(sample, -Loudest, Loudest);
        long middle = _next;
        _next += Length;
        _frames.Advance(_block, Channels, middle <= 0);
        if (middle < 0)
            return;
        Block block = _frames.IsShort ? _short : _long;
        int bands = block.Floor.Bands.Length - 1;
        _loudest *= Forgetting;
        for (int c = 0; c < Channels; c++)
        {
            _frames.Transform(c, _spectrum[c], Scale, Scale);
            _hearing[c].Run(_spectrum[c], _frames.IsShort, bands, _weights);
            for (int i = 0; i < _weights.Length; i++)
            {
                if (i % 64 < bands && (_frames.IsShort || i < 64))
                    _loudest = Math.Max(_loudest, _noise[c][i] = 1 / _weights[i]);
            }
        }

        if (!_frames.IsShort)
        {
            EncodeWindow(_long, 0, LongShare);
            Finish(middle, end);
            return;
        }

        for (int i = 0; i < SoundFrames.ShortCount; i++)
        {
            EncodeWindow(_short, i, ShortShare);
            // The middle of the first short window is half a one behind the edge of the long one before.
            Finish(middle - Length / 2 + ShortLength / 2 + i * ShortLength, end);
        }
    }

    // What a packet completes ends at the middle of its window.
    private void Finish(long middle, long end)
    {
        if (_ready >= end)
            return;
        long to = Math.Min(middle, end);
        Add(_bits.ToArray(), _ready, to - _ready);
        _ready = to;
    }

    private void EncodeWindow(Block block, int window, float share)
    {
        int length = block.Floor.Curve.Length,
            bands = block.Floor.Bands.Length - 1;
        // Loud bands get a little less noise, and quiet sounds as much less as they are quieter.
        float even = _share * MathF.Pow(_loudest, .25f);
        Span<float> levels = stackalloc float[64];
        Array.Clear(block.IsUsed);
        for (int c = 0; c < Channels; c++)
        {
            ReadOnlySpan<float> spectrum = _spectrum[c].AsSpan(window * ShortLength, length);
            for (int band = 0; band < bands; band++)
            {
                float peak = 0;
                foreach (float value in spectrum[block.Floor.Bands[band]..block.Floor.Bands[band + 1]])
                    peak = Math.Max(peak, Math.Abs(value));
                levels[band] = Math.Max(MathF.Sqrt(even * _noise[c][window * 64 + band]), peak / (Greatest / 2f)) * share;
            }

            block.Floor.Set(levels);
            block.Floor.Points.CopyTo(block.Points[c], 0);
            block.IsUsed[c] = Divide(spectrum, block.Floor.Curve, share, block.Residue.Values(c));
        }

        bool isJoint = Join(block);
        _bits.Clear();
        _bits.Write(0, 1);
        if (_pairs.Length == 0)
            _bits.WriteFlag(block == _long);
        else
            _bits.Write((block == _long ? 1u : 0) | (isJoint ? 2u : 0), 2);
        if (block == _long)
        {
            _bits.WriteFlag(_frames.Windows != FrameWindows.Stop);
            _bits.WriteFlag(_frames.Windows != FrameWindows.Start);
        }

        for (int c = 0; c < Channels; c++)
        {
            _bits.WriteFlag(block.IsUsed[c]);
            if (!block.IsUsed[c])
                continue;
            block.Points[c].CopyTo(block.Floor.Points, 0);
            block.Floor.Write(_bits);
        }

        block.Residue.Write(_bits);
    }

    private static bool Divide(ReadOnlySpan<float> spectrum, ReadOnlySpan<float> curve, float share, int[] values)
    {
        const float Rounding = .36f;
        int any = 0;
        for (int i = 0; i < spectrum.Length; i++)
        {
            int value = (int)Math.Min(Math.Abs(spectrum[i]) * share / curve[i] + Rounding, Greatest);
            any |= value;
            values[i] = spectrum[i] < 0 ? -value : value;
        }

        return any != 0;
    }

    // Tells pairs as the greater value and what the other differs by, where that takes fewer bits.
    private bool Join(Block block)
    {
        int apart = 0,
            joint = 0;
        foreach ((int first, int second) in _pairs)
        {
            apart += Choose(block, first) + Choose(block, second);
            Swap(block, first, second);
            (int[] left, int[] right) = (block.Residue.Values(first), block.Residue.Values(second));
            (int[] keptLeft, int[] keptRight) = (block.Kept[first], block.Kept[second]);
            for (int i = 0; i < left.Length; i++)
            {
                (int a, int b) = (keptLeft[i], keptRight[i]);
                int greater = Math.Abs(a) > Math.Abs(b) ? a : b;
                (left[i], right[i]) = (greater, greater > 0 ? a - b : b - a);
            }

            // A pair of which one is silent is told whole.
            if (block.IsUsed[first] || block.IsUsed[second])
                joint += block.Residue.Choose(first) + block.Residue.Choose(second);
        }

        bool isJoint = joint < apart;
        if (!isJoint)
        {
            foreach ((int first, int second) in _pairs)
                Swap(block, first, second);
        }

        for (int c = 0; c < Channels; c++)
        {
            if (!isJoint || !Array.Exists(_pairs, pair => pair.First == c || pair.Second == c))
                Choose(block, c);
        }

        return isJoint;
    }

    private static int Choose(Block block, int channel)
    {
        if (block.IsUsed[channel])
            return block.Residue.Choose(channel);
        block.Residue.Skip(channel);
        return 0;
    }

    private static void Swap(Block block, int first, int second)
    {
        (block.Kept[first], block.Kept[second]) = (
            block.Residue.Trade(first, block.Kept[first]),
            block.Residue.Trade(second, block.Kept[second])
        );
    }

    private byte[] Identification()
    {
        var bits = new VorbisBitWriter();
        bits.Write(1, 8);
        bits.WriteBytes("vorbis"u8);
        bits.Write(0, 32);
        bits.Write((uint)Channels, 8);
        bits.Write((uint)SampleRate, 32);
        // The greatest, usual and least bit rate, which are not told.
        for (int i = 0; i < 3; i++)
            bits.Write(0, 32);
        bits.Write((uint)VorbisBits.ILog(2 * ShortLength - 1), 4);
        bits.Write((uint)VorbisBits.ILog(2 * Length - 1), 4);
        bits.WriteFlag(true);
        return bits.ToArray();
    }

    private static byte[] Comments(IReadOnlyList<string> comments)
    {
        var bits = new VorbisBitWriter();
        bits.Write(3, 8);
        bits.WriteBytes("vorbis"u8);
        WriteText("Darkraise Vorbis encoder");
        bits.Write((uint)comments.Count, 32);
        foreach (string comment in comments)
            WriteText(comment);
        bits.WriteFlag(true);
        return bits.ToArray();

        void WriteText(string text)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(text);
            bits.Write((uint)bytes.Length, 32);
            bits.WriteBytes(bytes);
        }
    }

    // What the packets are read with. Of two kinds there are first those of the short windows and then those of the long ones.
    private byte[] Setup()
    {
        var bits = new VorbisBitWriter();
        bits.Write(5, 8);
        bits.WriteBytes("vorbis"u8);
        EncoderBook[] books = [.. VorbisFloorWriter.Books, .. VorbisResidueWriter.Books];
        bits.Write((uint)books.Length - 1, 8);
        foreach (EncoderBook book in books)
            book.WriteHeader(bits);
        // Transforms of time, which nothing uses.
        bits.Write(0, 6);
        bits.Write(0, 16);
        bits.Write(1, 6);
        _short.Floor.WriteHeader(bits, 0);
        _long.Floor.WriteHeader(bits, 0);
        bits.Write(1, 6);
        _short.Residue.WriteHeader(bits, VorbisFloorWriter.Books.Length);
        _long.Residue.WriteHeader(bits, VorbisFloorWriter.Books.Length);
        // Pairs apart, and pairs told together.
        int kinds = _pairs.Length == 0 ? 2 : 4;
        bits.Write((uint)kinds - 1, 6);
        for (int i = 0; i < kinds; i++)
        {
            bits.Write(0, 16);
            bits.WriteFlag(false);
            bits.WriteFlag(i >= 2);
            if (i >= 2)
            {
                int size = VorbisBits.ILog(Channels - 1);
                bits.Write((uint)_pairs.Length - 1, 8);
                foreach ((int first, int second) in _pairs)
                {
                    bits.Write((uint)first, size);
                    bits.Write((uint)second, size);
                }
            }

            bits.Write(0, 2);
            bits.Write(0, 8);
            bits.Write((uint)i & 1, 8);
            bits.Write((uint)i & 1, 8);
        }

        bits.Write((uint)kinds - 1, 6);
        for (int i = 0; i < kinds; i++)
        {
            bits.Write((uint)i & 1, 1);
            bits.Write(0, 32);
            bits.Write((uint)i, 8);
        }

        bits.WriteFlag(true);
        return bits.ToArray();
    }

    /// <summary>What a kind of window needs.</summary>
    private sealed class Block(int rate, int length, int bands, int channels)
    {
        internal VorbisFloorWriter Floor { get; } = new(rate, length, bands);

        internal VorbisResidueWriter Residue { get; } = new(length, channels);

        internal int[][] Points { get; } = [.. Enumerable.Range(0, channels).Select(_ => new int[bands + 2])];

        internal int[][] Kept { get; } = [.. Enumerable.Range(0, channels).Select(_ => new int[length])];

        internal bool[] IsUsed { get; } = new bool[channels];
    }
}
