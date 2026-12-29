using Darkraise.Imaging;

namespace Darkraise.Audio.Vorbis;

internal sealed record VorbisMapping(int[] Mux, int[] SubmapFloor, int[] SubmapResidue, int[] Magnitude, int[] Angle);

internal readonly record struct VorbisMode(bool BlockFlag, int Mapping);

// The identification and setup headers, and the decode of audio packets into overlapped PCM (Vorbis I specification,
// sections 4.2 and 4.3).
internal sealed class VorbisCodec
{
    private readonly int _channels;
    private readonly int[] _blockSizes;
    private readonly VorbisCodebook[] _books;
    private readonly VorbisFloor[] _floors;
    private readonly VorbisResidue[] _residues;
    private readonly VorbisMapping[] _mappings;
    private readonly VorbisMode[] _modes;
    private readonly int _modeBits;
    private readonly Imdct[] _imdct;
    private readonly float[][] _slopes;

    private readonly float[][] _previous;
    private readonly float[][] _spectrum;
    private readonly float[][] _floorCurve;
    private readonly float[] _block;
    private readonly int[][] _floorY;
    private readonly bool[] _step2;
    private readonly bool[] _floorUsed;
    private readonly bool[] _decode;
    private readonly int[] _submapChannels;
    private readonly bool[] _submapSkip;
    private readonly ResidueScratch _scratch = new();
    private int _previousSize;

    private VorbisCodec(
        int channels,
        int[] blockSizes,
        VorbisCodebook[] books,
        VorbisFloor[] floors,
        VorbisResidue[] residues,
        VorbisMapping[] mappings,
        VorbisMode[] modes
    )
    {
        _channels = channels;
        _blockSizes = blockSizes;
        _books = books;
        _floors = floors;
        _residues = residues;
        _mappings = mappings;
        _modes = modes;
        _modeBits = VorbisBits.ILog(modes.Length - 1);
        var small = new Imdct(blockSizes[0]);
        _imdct = [small, blockSizes[1] == blockSizes[0] ? small : new Imdct(blockSizes[1])];
        _slopes = [Slope(blockSizes[0] / 2), Slope(blockSizes[1] / 2)];
        int large = blockSizes[1];
        _previous = Jagged(channels, large / 2);
        _spectrum = Jagged(channels, large / 2);
        _floorCurve = Jagged(channels, large / 2);
        _block = new float[large];
        int values = floors.Length == 0 ? 2 : floors.Max(floor => floor.Values);
        _floorY = [.. Enumerable.Range(0, channels).Select(_ => new int[values])];
        _step2 = new bool[values];
        _floorUsed = new bool[channels];
        _decode = new bool[channels];
        _submapChannels = new int[channels];
        _submapSkip = new bool[channels];
    }

    public int Channels => _channels;

    // The most frames one packet returns.
    public int MaxFramesPerPacket => _blockSizes[1] / 2;

    public static VorbisIdentification ReadIdentification(byte[] packet, int length, AudioLimits limits)
    {
        if (length < 30 || packet[0] != 1 || !packet.AsSpan(1, 6).SequenceEqual("vorbis"u8))
            throw new MalformedFileException("the Vorbis identification header is missing.");
        var bits = new VorbisBits();
        bits.Start(packet, length);
        bits.Skip(56);
        if (bits.Read(32) != 0)
            throw new UnsupportedFormatException("the Vorbis stream is not version 0.");
        int channels = (int)bits.Read(8);
        long rate = bits.Read(32);
        int maximum = (int)bits.Read(32);
        int nominal = (int)bits.Read(32);
        bits.Skip(32);
        int small = 1 << (int)bits.Read(4);
        int large = 1 << (int)bits.Read(4);
        bool framing = bits.ReadFlag();
        if (channels == 0 || rate == 0)
            throw new MalformedFileException("the Vorbis identification header declares no channels or no sample rate.");
        if (channels > limits.MaxChannels)
            throw new AudioLimitExceededException(
                $"the file declares {channels} channels, over the MaxChannels cap of {limits.MaxChannels}."
            );
        if (rate > limits.MaxSampleRate)
            throw new AudioLimitExceededException(
                $"the file declares {rate} frames a second, over the MaxSampleRate cap of {limits.MaxSampleRate}."
            );
        if (small < 64 || large > 8192 || small > large || !framing)
            throw new MalformedFileException("the Vorbis identification header declares invalid block sizes.");
        return new VorbisIdentification(
            channels,
            (int)rate,
            nominal > 0 ? nominal
                : maximum > 0 ? maximum
                : null,
            small,
            large
        );
    }

    public static VorbisCodec ReadSetup(
        VorbisIdentification id,
        byte[] packet,
        int length,
        AudioLimits limits,
        CancellationToken cancellationToken
    )
    {
        if (length < 7 || packet[0] != 5 || !packet.AsSpan(1, 6).SequenceEqual("vorbis"u8))
            throw new MalformedFileException("the Vorbis setup header is missing.");
        var bits = new VorbisBits();
        bits.Start(packet, length);
        bits.Skip(56);

        var books = new VorbisCodebook[bits.Read(8) + 1];
        long budget = 0;
        for (int i = 0; i < books.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            books[i] = VorbisCodebook.Read(bits, ref budget, limits.MaxCodebookValues);
        }

        int transforms = (int)bits.Read(6) + 1;
        for (int i = 0; i < transforms; i++)
        {
            if (bits.Read(16) != 0)
                throw new MalformedFileException("the Vorbis setup header declares a time-domain transform.");
        }

        var floors = new VorbisFloor[bits.Read(6) + 1];
        for (int i = 0; i < floors.Length; i++)
            floors[i] = VorbisFloor.Read(bits, books.Length);

        var residues = new VorbisResidue[bits.Read(6) + 1];
        for (int i = 0; i < residues.Length; i++)
            residues[i] = VorbisResidue.Read(bits, books);

        var mappings = new VorbisMapping[bits.Read(6) + 1];
        for (int i = 0; i < mappings.Length; i++)
            mappings[i] = ReadMapping(bits, id.Channels, floors.Length, residues.Length);

        var modes = new VorbisMode[bits.Read(6) + 1];
        for (int i = 0; i < modes.Length; i++)
        {
            bool blockFlag = bits.ReadFlag();
            uint window = bits.Read(16);
            uint transform = bits.Read(16);
            int mapping = (int)bits.Read(8);
            if (window != 0 || transform != 0 || mapping >= mappings.Length)
                throw new MalformedFileException("a Vorbis mode is invalid.");
            modes[i] = new VorbisMode(blockFlag, mapping);
        }

        if (!bits.ReadFlag() || bits.EndOfPacket)
            throw new MalformedFileException("the Vorbis setup header is cut short.");
        return new VorbisCodec(id.Channels, [id.SmallBlock, id.LargeBlock], books, floors, residues, mappings, modes);
    }

    // The block size of an audio packet, or 0 when the packet is not one.
    public int BlockSizeOf(byte[] packet, int length)
    {
        if (length == 0 || (packet[0] & 1) != 0)
            return 0;
        uint mode = (uint)(packet[0] >> 1) & ((1u << _modeBits) - 1);
        if (_modeBits > 7 || mode >= _modes.Length)
            return 0;
        return _blockSizes[_modes[(int)mode].BlockFlag ? 1 : 0];
    }

    public void Reset() => _previousSize = 0;

    // Decodes one packet; writes the frames it completes into output, interleaved, and returns their count. A packet
    // that is not audio, or that cannot be decoded, returns -1 and changes nothing.
    public int Decode(VorbisBits bits, float[] output)
    {
        if (bits.ReadFlag() || bits.EndOfPacket)
            return -1;
        int modeNumber = (int)bits.Read(_modeBits);
        if (bits.EndOfPacket || modeNumber >= _modes.Length)
            return -1;
        VorbisMode mode = _modes[modeNumber];
        int flag = mode.BlockFlag ? 1 : 0;
        int n = _blockSizes[flag];
        bool previousLong = true;
        bool nextLong = true;
        if (mode.BlockFlag)
        {
            previousLong = bits.ReadFlag();
            nextLong = bits.ReadFlag();
            if (bits.EndOfPacket)
                return -1;
        }

        VorbisMapping mapping = _mappings[mode.Mapping];
        int half = n / 2;
        for (int ch = 0; ch < _channels; ch++)
        {
            VorbisFloor floor = _floors[mapping.SubmapFloor[mapping.Mux[ch]]];
            _floorUsed[ch] = floor.Decode(bits, _books, _floorY[ch], _step2, _floorCurve[ch], half);
            _decode[ch] = _floorUsed[ch];
        }

        for (int i = 0; i < mapping.Magnitude.Length; i++)
        {
            if (_decode[mapping.Magnitude[i]] || _decode[mapping.Angle[i]])
                _decode[mapping.Magnitude[i]] = _decode[mapping.Angle[i]] = true;
        }

        for (int ch = 0; ch < _channels; ch++)
            Array.Clear(_spectrum[ch], 0, half);
        for (int submap = 0; submap < mapping.SubmapResidue.Length; submap++)
        {
            int count = 0;
            for (int ch = 0; ch < _channels; ch++)
            {
                if (mapping.Mux[ch] != submap)
                    continue;
                _submapChannels[count] = ch;
                _submapSkip[count] = !_decode[ch];
                count++;
            }

            _residues[mapping.SubmapResidue[submap]]
                .Decode(bits, _books, _spectrum, _submapChannels.AsSpan(0, count), _submapSkip.AsSpan(0, count), half, _scratch);
        }

        for (int i = mapping.Magnitude.Length - 1; i >= 0; i--)
        {
            float[] magnitude = _spectrum[mapping.Magnitude[i]];
            float[] angle = _spectrum[mapping.Angle[i]];
            for (int j = 0; j < half; j++)
            {
                float m = magnitude[j];
                float a = angle[j];
                if (m > 0)
                {
                    if (a > 0)
                    {
                        angle[j] = m - a;
                    }
                    else
                    {
                        angle[j] = m;
                        magnitude[j] = m + a;
                    }
                }
                else if (a > 0)
                {
                    angle[j] = m + a;
                }
                else
                {
                    angle[j] = m;
                    magnitude[j] = m - a;
                }
            }
        }

        int previousSize = _previousSize;
        int frames = previousSize == 0 ? 0 : (previousSize / 4) + (n / 4);
        int shift = (n / 4) - (previousSize / 4);
        int leftStart = mode.BlockFlag && !previousLong ? (n / 4) - (_blockSizes[0] / 4) : 0;
        int leftLength = mode.BlockFlag && !previousLong ? _blockSizes[0] / 2 : half;
        int rightStart = mode.BlockFlag && !nextLong ? (n * 3 / 4) - (_blockSizes[0] / 4) : half;
        int rightLength = mode.BlockFlag && !nextLong ? _blockSizes[0] / 2 : half;
        float[] leftSlope = _slopes[leftLength == _blockSizes[0] / 2 ? 0 : 1];
        float[] rightSlope = _slopes[rightLength == _blockSizes[0] / 2 ? 0 : 1];
        Span<float> block = _block.AsSpan(0, n);
        for (int ch = 0; ch < _channels; ch++)
        {
            float[] spectrum = _spectrum[ch];
            if (_floorUsed[ch])
            {
                float[] curve = _floorCurve[ch];
                for (int j = 0; j < half; j++)
                    spectrum[j] *= curve[j];
                Frequencies.Bound(spectrum.AsSpan(0, half));
            }
            else
            {
                Array.Clear(spectrum, 0, half);
            }

            _imdct[flag].Inverse(spectrum.AsSpan(0, half), block);
            block[..leftStart].Clear();
            for (int j = 0; j < leftLength; j++)
                block[leftStart + j] *= leftSlope[j];
            for (int j = 0; j < rightLength; j++)
                block[rightStart + j] *= rightSlope[rightLength - 1 - j];
            block[(rightStart + rightLength)..].Clear();

            float[] previous = _previous[ch];
            for (int i = 0; i < frames; i++)
            {
                float sample = i < previousSize / 2 ? previous[i] : 0;
                int at = i + shift;
                if (at >= 0 && at < n)
                    sample += block[at];
                output[(i * _channels) + ch] = sample;
            }

            block[half..].CopyTo(previous);
        }

        _previousSize = n;
        return frames;
    }

    private static VorbisMapping ReadMapping(VorbisBits bits, int channels, int floors, int residues)
    {
        if (bits.Read(16) != 0)
            throw new MalformedFileException("the Vorbis setup header declares a mapping type other than 0.");
        int submaps = bits.ReadFlag() ? (int)bits.Read(4) + 1 : 1;
        int[] magnitude = [];
        int[] angle = [];
        if (bits.ReadFlag())
        {
            int steps = (int)bits.Read(8) + 1;
            magnitude = new int[steps];
            angle = new int[steps];
            int width = VorbisBits.ILog(channels - 1);
            for (int i = 0; i < steps; i++)
            {
                magnitude[i] = (int)bits.Read(width);
                angle[i] = (int)bits.Read(width);
                if (magnitude[i] == angle[i] || magnitude[i] >= channels || angle[i] >= channels)
                    throw new MalformedFileException("a Vorbis mapping couples a channel that does not exist or with itself.");
            }
        }

        if (bits.Read(2) != 0)
            throw new MalformedFileException("a Vorbis mapping sets its reserved bits.");
        var mux = new int[channels];
        if (submaps > 1)
        {
            for (int ch = 0; ch < channels; ch++)
            {
                mux[ch] = (int)bits.Read(4);
                if (mux[ch] >= submaps)
                    throw new MalformedFileException("a Vorbis mapping names a submap that does not exist.");
            }
        }

        var floor = new int[submaps];
        var residue = new int[submaps];
        for (int i = 0; i < submaps; i++)
        {
            bits.Skip(8);
            floor[i] = (int)bits.Read(8);
            residue[i] = (int)bits.Read(8);
            if (floor[i] >= floors || residue[i] >= residues)
                throw new MalformedFileException("a Vorbis mapping names a floor or residue that does not exist.");
        }

        return new VorbisMapping(mux, floor, residue, magnitude, angle);
    }

    private static float[] Slope(int length)
    {
        var slope = new float[length];
        for (int i = 0; i < length; i++)
        {
            double s = Math.Sin((i + 0.5) / length * Math.PI / 2);
            slope[i] = (float)Math.Sin(Math.PI / 2 * s * s);
        }

        return slope;
    }

    private static float[][] Jagged(int count, int length) => [.. Enumerable.Range(0, count).Select(_ => new float[length])];
}

internal sealed record VorbisIdentification(int Channels, int SampleRate, int? BitRate, int SmallBlock, int LargeBlock);
