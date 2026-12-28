namespace Darkraise.Audio.Vorbis;

/// <summary>How <see cref="VorbisEncoder"/> encodes.</summary>
public sealed record VorbisEncoderOptions
{
    /// <summary>Default options.</summary>
    public static VorbisEncoderOptions Default { get; } = new();

    /// <summary>
    /// From 0 (smallest) to 1 (closest to the source): the noise allowed under each band of the spectrum, from about 10 dB
    /// under the band's level at 0 to 35 dB under it at 1. 0.5 suits sound effects and music in a game.
    /// </summary>
    public float Quality { get; init; } = 0.5f;

    /// <summary>Comments stored in the file, as <c>NAME=value</c>.</summary>
    public IReadOnlyList<string> Comments { get; init; } = [];
}

/// <summary>
/// Encodes a clip as Ogg Vorbis (Vorbis I), readable by libvorbis, stb_vorbis and every engine that plays Ogg. The
/// encoder is deliberately simple: one block size (2048 frames), channels coded apart (no coupling), a floor of type 1
/// on 33 fixed points set from each band's level, and the residue quantised against that floor with four classes of
/// codebooks (silent, ±1, ±7, and ±127 in two passes). Sharp attacks may smear by a few milliseconds before they sound,
/// since there are no short blocks. The length is exact: the last page's granule position trims the padding.
/// </summary>
public static class VorbisEncoder
{
    /// <summary>Writes <paramref name="clip"/> to <paramref name="output"/> as an Ogg Vorbis file.</summary>
    /// <param name="output">Where the file goes; written from its position.</param>
    /// <param name="clip">The clip: 1 to 255 channels at any rate.</param>
    /// <param name="options">The quality and comments; <see cref="VorbisEncoderOptions.Default"/> when null.</param>
    /// <param name="cancellationToken">Stops the encode.</param>
    public static void Write(
        Stream output,
        AudioClip clip,
        VorbisEncoderOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(clip);
        if (clip.Channels > 255)
            throw new ArgumentException("Vorbis takes at most 255 channels.", nameof(clip));
        new VorbisEncoderCore(clip, options ?? VorbisEncoderOptions.Default).Write(output, cancellationToken);
    }

    /// <summary>The file <see cref="Write"/> makes, as bytes.</summary>
    /// <param name="clip">The clip.</param>
    /// <param name="options">The quality and comments.</param>
    /// <param name="cancellationToken">Stops the encode.</param>
    /// <returns>The Ogg Vorbis file.</returns>
    public static byte[] Encode(
        AudioClip clip,
        VorbisEncoderOptions? options = null,
        CancellationToken cancellationToken = default
    )
    {
        using var stream = new MemoryStream();
        Write(stream, clip, options, cancellationToken);
        return stream.ToArray();
    }
}

internal sealed class VorbisEncoderCore
{
    private const int BlockSize = 2048;
    private const int ShortBlockSize = 256;
    private const int Half = BlockSize / 2;
    private const int RangeBits = 10;
    private const int Multiplier = 2;
    private const int Range = 128;
    private const int YBits = 7;
    private const int PartitionSize = 32;
    private const int Partitions = Half / PartitionSize;
    private const int MaxResidue = 127;

    // The floor's points after 0 and 1024: dense where the ear tells pitch apart, sparse at the top.
    private static readonly int[] Posts =
    [
        2,
        3,
        4,
        6,
        8,
        11,
        14,
        18,
        23,
        28,
        34,
        41,
        49,
        58,
        68,
        80,
        94,
        110,
        128,
        150,
        176,
        206,
        240,
        280,
        330,
        390,
        460,
        540,
        640,
        760,
        900,
    ];

    private static readonly float[] InverseDb = BuildInverseDb();

    private readonly AudioClip _clip;
    private readonly VorbisEncoderOptions _options;
    private readonly int[] _x;
    private readonly int[] _sorted;
    private readonly int[] _low;
    private readonly int[] _high;
    private readonly int[] _bandStart;
    private readonly int[] _bandEnd;
    private readonly float[] _window;
    private readonly float _noise;

    private readonly EncoderBook _floorBook = EncoderBook.Flat(Range);
    private readonly EncoderBook _classBook = EncoderBook.Flat(16, dimensions: 2);
    private readonly EncoderBook _small = EncoderBook.WithValues(4, 3, -1, 1, d => d == 1 ? 0.6 : 0.2);
    private readonly EncoderBook _fine = EncoderBook.WithValues(2, 15, -7, 1, d => Math.Exp(-Math.Abs(d - 7) / 1.5));
    private readonly EncoderBook _coarse = EncoderBook.WithValues(2, 17, -120, 15, d => Math.Exp(-Math.Abs(d - 8)));

    public VorbisEncoderCore(AudioClip clip, VorbisEncoderOptions options)
    {
        _clip = clip;
        _options = options;
        _x = [0, Half, .. Posts];
        _sorted = [.. Enumerable.Range(0, _x.Length).OrderBy(i => _x[i])];
        _low = new int[_x.Length];
        _high = new int[_x.Length];
        for (int i = 2; i < _x.Length; i++)
        {
            int low = 0;
            int high = 1;
            for (int j = 0; j < i; j++)
            {
                if (_x[j] < _x[i] && _x[j] > _x[low])
                    low = j;
                if (_x[j] > _x[i] && _x[j] < _x[high])
                    high = j;
            }

            _low[i] = low;
            _high[i] = high;
        }

        // The bins each point speaks for: halfway to its neighbours.
        _bandStart = new int[_x.Length];
        _bandEnd = new int[_x.Length];
        for (int s = 0; s < _sorted.Length; s++)
        {
            int i = _sorted[s];
            int left = s == 0 ? 0 : (_x[_sorted[s - 1]] + _x[i] + 1) / 2;
            int right = s == _sorted.Length - 1 ? Half : (_x[i] + _x[_sorted[s + 1]] + 1) / 2;
            _bandStart[i] = Math.Min(left, Half - 1);
            _bandEnd[i] = Math.Max(_bandStart[i] + 1, Math.Min(right, Half));
        }

        _window = new float[BlockSize];
        for (int i = 0; i < BlockSize; i++)
        {
            double s = Math.Sin((i + 0.5) / BlockSize * Math.PI);
            _window[i] = (float)Math.Sin(Math.PI / 2 * s * s);
        }

        float quality = Math.Clamp(options.Quality, 0, 1);
        _noise = (float)Math.Pow(10, -(10 + (25 * quality)) / 20);
    }

    public void Write(Stream output, CancellationToken cancellationToken)
    {
        var ogg = new OggWriter(output, (uint)Random.Shared.Next());
        ogg.Add(Identification(), 0);
        ogg.Flush(false);
        ogg.Add(Comments(), 0);
        ogg.Add(Setup(), 0);
        ogg.Flush(false);

        int channels = _clip.Channels;
        int frames = _clip.FrameCount;
        ReadOnlySpan<float> samples = _clip.Samples;
        // Packet j's window covers frames (j - 1) * Half up to (j + 1) * Half; packet j returns the Half frames before
        // j * Half, so packets 0..blocks cover every frame and the last page's granule trims the end.
        int blocks = Math.Max(1, (frames + Half - 1) / Half);
        var mdct = new Mdct(BlockSize);
        var input = new float[BlockSize];
        int[] order = ChannelOrder.FromVorbis(channels);
        var spectrum = new float[channels][];
        for (int c = 0; c < channels; c++)
            spectrum[c] = new float[Half];
        var writer = new VorbisBitWriter();
        var floor = new int[channels][];
        var residue = new int[channels][];
        var classes = new int[channels][];
        var used = new bool[channels];
        for (int c = 0; c < channels; c++)
        {
            floor[c] = new int[_x.Length];
            residue[c] = new int[Half];
            classes[c] = new int[Partitions + 1];
        }

        var curve = new float[Half];
        float scale = 2f / Half;
        for (int block = 0; block <= blocks; block++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            long start = ((long)block - 1) * Half;
            for (int own = 0; own < channels; own++)
            {
                int c = order[own];
                for (int i = 0; i < BlockSize; i++)
                {
                    long frame = start + i;
                    input[i] = frame >= 0 && frame < frames ? samples[(int)(frame * channels) + own] * _window[i] : 0;
                }

                mdct.Forward(input, spectrum[c], scale);
                used[c] = Analyse(spectrum[c], floor[c], residue[c], classes[c], curve);
            }

            writer.Clear();
            writer.WriteBit(0); // an audio packet; one mode, so no mode bits
            writer.WriteBit(1); // the previous window is long
            writer.WriteBit(1); // and so is the next
            for (int c = 0; c < channels; c++)
                WriteFloor(writer, used[c], floor[c]);
            WriteResidue(writer, used, residue, classes);
            long granule = Math.Min((long)block * Half, frames);
            ogg.Add(writer.ToArray(), granule);
        }

        ogg.Flush(true);
    }

    // Chooses the floor and quantises the residue of one channel's spectrum; false when the channel is silent.
    private bool Analyse(float[] spectrum, int[] y, int[] residue, int[] classes, float[] curve)
    {
        float loudest = 0;
        foreach (float v in spectrum)
            loudest = Math.Max(loudest, Math.Abs(v));
        if (loudest < 1e-6f)
            return false;

        // The level wanted at each point: the noise allowed under its band, never under what the residue can reach.
        var wanted = new int[_x.Length];
        double strongestBand = 0;
        var level = new double[_x.Length];
        var peak = new double[_x.Length];
        for (int i = 0; i < _x.Length; i++)
        {
            double sum = 0;
            double top = 0;
            for (int k = _bandStart[i]; k < _bandEnd[i]; k++)
            {
                sum += (double)spectrum[k] * spectrum[k];
                top = Math.Max(top, Math.Abs(spectrum[k]));
            }

            level[i] = Math.Sqrt(sum / (_bandEnd[i] - _bandStart[i]));
            peak[i] = top;
            strongestBand = Math.Max(strongestBand, level[i]);
        }

        double quietest = strongestBand * 3e-4; // bands 70 dB under the strongest are left out
        for (int i = 0; i < _x.Length; i++)
        {
            double amplitude = Math.Max(Math.Max(level[i] * _noise, peak[i] / 100), quietest);
            double index = 255 + (256.0 / 7 * Math.Log10(Math.Max(amplitude, 1e-9)));
            wanted[i] = (int)Math.Clamp(Math.Round(index / Multiplier), 0, Range - 1);
        }

        // A residue past what the codebooks reach would be clipped: the points around it are raised until none is.
        for (int attempt = 0; ; attempt++)
        {
            CodeFloor(wanted, y, curve);
            bool raised = false;
            for (int k = 0; k < Half; k++)
            {
                float ratio = Math.Abs(spectrum[k] / curve[k]);
                if (ratio <= MaxResidue - 0.5f || attempt == 6)
                    continue;
                int steps = 1 + (int)Math.Ceiling(20 * Math.Log10(ratio / (MaxResidue - 8)) / (20.0 * 7 / 256 * Multiplier));
                foreach (int i in Around(k))
                {
                    int higher = Math.Min(Range - 1, wanted[i] + steps);
                    raised |= higher != wanted[i];
                    wanted[i] = higher;
                }
            }

            if (!raised)
                break;
        }

        for (int k = 0; k < Half; k++)
            residue[k] = (int)Math.Clamp(MathF.Round(spectrum[k] / curve[k]), -MaxResidue, MaxResidue);

        for (int p = 0; p < Partitions; p++)
        {
            int largest = 0;
            for (int k = p * PartitionSize; k < (p + 1) * PartitionSize; k++)
                largest = Math.Max(largest, Math.Abs(residue[k]));
            classes[p] = largest switch
            {
                0 => 0,
                1 => 1,
                <= 7 => 2,
                _ => 3,
            };
        }

        return true;
    }

    // Codes each point against the line through its neighbours, as the decoder predicts it, and renders the curve the
    // decoder will draw from the codes.
    private void CodeFloor(int[] wanted, int[] y, float[] curve)
    {
        y[0] = wanted[0];
        y[1] = wanted[1];
        var final = new int[_x.Length];
        var step2 = new bool[_x.Length];
        final[0] = y[0];
        final[1] = y[1];
        step2[0] = step2[1] = true;
        for (int i = 2; i < _x.Length; i++)
        {
            int low = _low[i];
            int high = _high[i];
            int predicted = RenderPoint(_x[low], final[low], _x[high], final[high], _x[i]);
            int target = wanted[i];
            int highRoom = Range - predicted;
            int lowRoom = predicted;
            int room = (highRoom < lowRoom ? highRoom : lowRoom) * 2;
            int value;
            if (target == predicted)
                value = 0;
            else if (target > predicted)
                value = 2 * (target - predicted) < room ? 2 * (target - predicted) : target - predicted + lowRoom;
            else
                value =
                    (2 * (predicted - target)) - 1 < room ? (2 * (predicted - target)) - 1 : predicted - target + highRoom - 1;
            value = Math.Clamp(value, 0, Range - 1);
            y[i] = value;
            if (value != 0)
            {
                step2[low] = step2[high] = step2[i] = true;
                final[i] =
                    value >= room ? (highRoom > lowRoom ? value - lowRoom + predicted : predicted - value + highRoom - 1)
                    : (value & 1) != 0 ? predicted - ((value + 1) / 2)
                    : predicted + (value / 2);
            }
            else
            {
                step2[i] = false;
                final[i] = predicted;
            }
        }

        RenderCurve(final, step2, curve);
    }

    // The two points on either side of bin k.
    private IEnumerable<int> Around(int k)
    {
        for (int s = 1; s < _sorted.Length; s++)
        {
            if (_x[_sorted[s]] > k)
            {
                yield return _sorted[s - 1];
                yield return _sorted[s];
                yield break;
            }
        }

        yield return _sorted[^1];
    }

    private void WriteFloor(VorbisBitWriter w, bool used, int[] y)
    {
        w.WriteFlag(used);
        if (!used)
            return;
        w.Write((uint)y[0], YBits);
        w.Write((uint)y[1], YBits);
        for (int i = 2; i < _x.Length; i++)
            _floorBook.WriteEntry(w, y[i]);
    }

    private void WriteResidue(VorbisBitWriter w, bool[] used, int[][] residue, int[][] classes)
    {
        Span<int> digits = stackalloc int[4];
        for (int pass = 0; pass < 2; pass++)
        {
            int partition = 0;
            while (partition < Partitions)
            {
                if (pass == 0)
                {
                    for (int c = 0; c < used.Length; c++)
                    {
                        if (used[c])
                            _classBook.WriteEntry(w, (classes[c][partition] * 4) + classes[c][partition + 1]);
                    }
                }

                for (int i = 0; i < 2 && partition < Partitions; i++, partition++)
                {
                    for (int c = 0; c < used.Length; c++)
                    {
                        if (!used[c])
                            continue;
                        int cls = classes[c][partition];
                        int offset = partition * PartitionSize;
                        int[] r = residue[c];
                        switch ((cls, pass))
                        {
                            case (1, 0):
                                for (int k = 0; k < PartitionSize; k += 4)
                                {
                                    for (int d = 0; d < 4; d++)
                                        digits[d] = r[offset + k + d] + 1;
                                    _small.WriteEntry(w, _small.EntryOf(digits));
                                }

                                break;
                            case (2, 0):
                            case (3, 1):
                                for (int k = 0; k < PartitionSize; k += 2)
                                {
                                    for (int d = 0; d < 2; d++)
                                    {
                                        int v = r[offset + k + d];
                                        digits[d] = (cls == 3 ? v - (15 * Coarse(v)) : v) + 7;
                                    }

                                    _fine.WriteEntry(w, _fine.EntryOf(digits[..2]));
                                }

                                break;
                            case (3, 0):
                                for (int k = 0; k < PartitionSize; k += 2)
                                {
                                    for (int d = 0; d < 2; d++)
                                        digits[d] = Coarse(r[offset + k + d]) + 8;
                                    _coarse.WriteEntry(w, _coarse.EntryOf(digits[..2]));
                                }

                                break;
                        }
                    }
                }
            }
        }
    }

    private static int Coarse(int value) => (int)Math.Clamp(Math.Round(value / 15.0, MidpointRounding.AwayFromZero), -8, 8);

    private byte[] Identification()
    {
        var w = new VorbisBitWriter();
        w.Write(1, 8);
        w.WriteBytes("vorbis"u8);
        w.Write(0, 32);
        w.Write((uint)_clip.Channels, 8);
        w.Write((uint)_clip.SampleRate, 32);
        w.Write(0, 32); // no maximum bit rate
        w.Write(0, 32); // no nominal bit rate
        w.Write(0, 32); // no minimum bit rate
        w.Write((uint)VorbisBits.ILog(ShortBlockSize - 1), 4);
        w.Write((uint)VorbisBits.ILog(BlockSize - 1), 4);
        w.WriteBit(1);
        return w.ToArray();
    }

    private byte[] Comments()
    {
        var w = new VorbisBitWriter();
        w.Write(3, 8);
        w.WriteBytes("vorbis"u8);
        byte[] vendor = "Darkraise Vorbis encoder"u8.ToArray();
        w.Write((uint)vendor.Length, 32);
        w.WriteBytes(vendor);
        w.Write((uint)_options.Comments.Count, 32);
        foreach (string comment in _options.Comments)
        {
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(comment);
            w.Write((uint)bytes.Length, 32);
            w.WriteBytes(bytes);
        }

        w.WriteBit(1);
        return w.ToArray();
    }

    private byte[] Setup()
    {
        var w = new VorbisBitWriter();
        w.Write(5, 8);
        w.WriteBytes("vorbis"u8);

        // Codebooks: 0 floor values, 1 residue classes, 2 ±1 in fours, 3 ±7 in pairs, 4 ±120 by 15 in pairs.
        EncoderBook[] books = [_floorBook, _classBook, _small, _fine, _coarse];
        w.Write((uint)(books.Length - 1), 8);
        foreach (EncoderBook book in books)
            book.WriteHeader(w);

        // One time-domain transform, a placeholder of the specification.
        w.Write(0, 6);
        w.Write(0, 16);

        // One floor of type 1: a partition per point, all of class 0 (one dimension, book 0).
        w.Write(0, 6);
        w.Write(1, 16);
        w.Write((uint)Posts.Length, 5);
        foreach (int _ in Posts)
            w.Write(0, 4);
        w.Write(0, 3); // dimensions - 1
        w.Write(0, 2); // no subclasses
        w.Write(1, 8); // subclass book 0, stored plus one
        w.Write(Multiplier - 1, 2);
        w.Write(RangeBits, 4);
        foreach (int x in Posts)
            w.Write((uint)x, RangeBits);

        // One residue of type 1 over the whole spectrum, partitions of 32, four classes.
        w.Write(0, 6);
        w.Write(1, 16);
        w.Write(0, 24);
        w.Write(Half, 24);
        w.Write(PartitionSize - 1, 24);
        w.Write(3, 6);
        w.Write(1, 8);
        int[] cascade = [0b00, 0b01, 0b01, 0b11];
        foreach (int bits in cascade)
        {
            w.Write((uint)bits, 3);
            w.WriteFlag(false);
        }

        w.Write(2, 8); // class 1, pass 0: ±1
        w.Write(3, 8); // class 2, pass 0: ±7
        w.Write(4, 8); // class 3, pass 0: coarse
        w.Write(3, 8); // class 3, pass 1: fine

        // One mapping: one submap, no coupling.
        w.Write(0, 6);
        w.Write(0, 16);
        w.WriteFlag(false);
        w.WriteFlag(false);
        w.Write(0, 2);
        w.Write(0, 8);
        w.Write(0, 8);
        w.Write(0, 8);

        // One mode: long blocks, mapping 0.
        w.Write(0, 6);
        w.WriteBit(1);
        w.Write(0, 16);
        w.Write(0, 16);
        w.Write(0, 8);
        w.WriteBit(1);
        return w.ToArray();
    }

    private void RenderCurve(int[] y, bool[] step2, float[] curve)
    {
        int lx = 0;
        int ly = y[_sorted[0]] * Multiplier;
        int hx = 0;
        int hy = 0;
        for (int s = 1; s < _sorted.Length; s++)
        {
            int i = _sorted[s];
            if (!step2[i])
                continue;
            hy = y[i] * Multiplier;
            hx = _x[i];
            RenderLine(lx, ly, hx, hy, curve);
            lx = hx;
            ly = hy;
        }

        if (hx < Half)
            RenderLine(hx, hy, Half, hy, curve);
    }

    private static int RenderPoint(int x0, int y0, int x1, int y1, int x)
    {
        int dy = y1 - y0;
        int adx = x1 - x0;
        int err = Math.Abs(dy) * (x - x0);
        int off = err / adx;
        return dy < 0 ? y0 - off : y0 + off;
    }

    private static void RenderLine(int x0, int y0, int x1, int y1, float[] curve)
    {
        int dy = y1 - y0;
        int adx = x1 - x0;
        if (adx <= 0)
            return;
        int ady = Math.Abs(dy);
        int b = dy / adx;
        int sy = dy < 0 ? b - 1 : b + 1;
        int y = y0;
        int err = 0;
        ady -= Math.Abs(b) * adx;
        int end = Math.Min(x1, Half);
        if (x0 < end)
            curve[x0] = InverseDb[Math.Clamp(y, 0, 255)];
        for (int x = x0 + 1; x < end; x++)
        {
            err += ady;
            if (err >= adx)
            {
                err -= adx;
                y += sy;
            }
            else
            {
                y += b;
            }

            curve[x] = InverseDb[Math.Clamp(y, 0, 255)];
        }
    }

    private static float[] BuildInverseDb()
    {
        var table = new float[256];
        for (int i = 0; i < 256; i++)
            table[i] = (float)Math.Pow(10, 7.0 * (i - 255) / 256);
        return table;
    }
}
