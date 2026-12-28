using Darkraise.Audio.Mpeg;

namespace Darkraise.Audio.Aac;

/// <summary>A channel that is not heard itself but added to others.</summary>
internal sealed class AacCoupling
{
    private const int MostLists = 16,
        MostBands = 8 * 64;

    private readonly float[]?[] _gains = new float[]?[MostLists];
    private readonly (bool IsPair, int Tag, int Sides)[] _targets = new (bool, int, int)[8];
    private readonly float[] _past = new float[AacChannel.Length];
    private readonly float[] _sound = new float[AacChannel.Length];
    private int _count;
    private int _pastShape;
    private bool _isApart;
    private bool _isBefore;

    internal AacCoupling(int rate) => Channel = new AacChannel(new AacWindows(rate));

    internal AacChannel Channel { get; }

    internal bool IsRead { get; set; }

    internal bool TryRead(ref MpegBits bits)
    {
        _isApart = bits.Read(1) != 0;
        _count = bits.Read(3) + 1;
        int lists = 0;
        for (int i = 0; i < _count; i++)
        {
            bool isPair = bits.Read(1) != 0;
            _targets[i] = (isPair, bits.Read(4), isPair ? bits.Read(2) : Left);
            lists += _targets[i].Sides == Both ? 2 : 1;
        }

        _isBefore = bits.Read(1) == 0;
        bool hasSigns = bits.Read(1) != 0;
        double step = Math.Pow(2, Math.Pow(2, bits.Read(2) - 3));
        if (!Channel.TryRead(ref bits, null))
            return false;
        AacWindows windows = Channel.Windows;
        for (int i = 0; i < lists; i++)
        {
            float[] gains = _gains[i] ??= new float[MostBands];
            int gain = 0;
            bool isOne = i == 0 || _isApart || bits.Read(1) != 0;
            if (isOne)
            {
                gain = i == 0 ? 0 : ReadStep(ref bits);
                Array.Fill(gains, (float)Math.Pow(step, -gain));
                continue;
            }

            for (int group = 0; group < windows.GroupCount; group++)
            {
                for (int band = 0; band < windows.BandCount; band++)
                {
                    if (Channel.Book(group, band) == AacChannel.Silent)
                        continue;
                    // Far from any sound, and near enough for the gain to be a number.
                    gain = Math.Clamp(gain + ReadStep(ref bits), -120, 120);
                    bool isNegative = hasSigns && (gain & 1) != 0;
                    float value = (float)Math.Pow(step, -(hasSigns ? gain >> 1 : gain));
                    gains[AacChannel.Place(group, band)] = isNegative ? -value : value;
                }
            }
        }

        return !bits.IsOver;
    }

    /// <summary>Makes the sound of the channel, for the way that adds it as such.</summary>
    internal void Finish(AacFilterBank bank)
    {
        Channel.Shape();
        Channel.Bound();
        if (!_isApart)
            return;
        bank.Run(Channel.Spectrum, Channel.Windows, _past, _pastShape, _sound);
        _pastShape = Channel.Windows.Shape;
    }

    internal void Forget() => Array.Clear(_past);

    /// <summary>Adds the frequencies to those of a part, before or after the noise of the part is shaped.</summary>
    internal void AddSpectrum(AacPart part, int tag, bool isBefore, AacChannel first, AacChannel? second)
    {
        if (_isApart || isBefore != _isBefore)
            return;
        foreach ((int list, bool isSecond) in ListsOf(part, tag))
        {
            if ((isSecond ? second : first) is { } target)
                Add(target.Spectrum, _gains[list]!);
        }
    }

    /// <summary>Adds the sound to that of a part.</summary>
    internal void AddSound(AacPart part, int tag, float[] first, float[]? second)
    {
        if (!_isApart)
            return;
        foreach ((int list, bool isSecond) in ListsOf(part, tag))
        {
            if ((isSecond ? second : first) is not { } target)
                continue;
            float gain = _gains[list]![0];
            for (int i = 0; i < _sound.Length; i++)
                target[i] += _sound[i] * gain;
        }
    }

    private const int Right = 1,
        Left = 2,
        Both = 3;

    // Which gains belong to which channel of a part. Sides of 0 are both of them with the same gains.
    private IEnumerable<(int List, bool IsSecond)> ListsOf(AacPart part, int tag)
    {
        int list = 0;
        for (int i = 0; i < _count; i++)
        {
            (bool isPair, int target, int sides) = _targets[i];
            if (isPair == (part == AacPart.Pair) && target == tag && part != AacPart.Low)
            {
                if (sides != Right)
                    yield return (list, false);
                if (sides != Left)
                    yield return (sides == Both ? list + 1 : list, true);
            }

            list += sides == Both ? 2 : 1;
        }
    }

    private void Add(float[] target, float[] gains)
    {
        AacWindows windows = Channel.Windows;
        int start = 0;
        for (int group = 0; group < windows.GroupCount; group++)
        {
            int count = windows.Groups[group];
            for (int band = 0; band < windows.BandCount; band++)
            {
                if (Channel.Book(group, band) == AacChannel.Silent)
                    continue;
                float gain = gains[AacChannel.Place(group, band)];
                for (int window = 0; window < count; window++)
                {
                    int at = start + window * 128;
                    for (int i = at + windows.Bands[band]; i < at + windows.Bands[band + 1]; i++)
                        target[i] += Channel.Spectrum[i] * gain;
                }
            }

            start += count * 128;
        }
    }

    private static int ReadStep(ref MpegBits bits) => AacTables.Factors.Read(ref bits) - 60;
}
