using Darkraise.Imaging;

namespace Darkraise.Ocr.Network;

/// <summary>
/// What goes from one layer to the next: some numbers for each place of a picture, row by row. Networks with weights in bytes
/// keep them as bytes, where 127 is one.
/// </summary>
internal sealed class FeatureMap
{
    private const int MaxLength = 1 << 28;

    private readonly sbyte[]? _bytes;
    private readonly float[]? _floats;

    internal FeatureMap(bool isBytes, int height, int width, int features)
    {
        (Height, Width, Features) = (height, width, features);
        if (Math.BigMul(height * width, features) > MaxLength)
            throw new ImageLimitExceededException("The line needs more memory than text of any length does.");
        int length = height * width * features;
        if (isBytes)
            _bytes = new sbyte[length];
        else
            _floats = new float[length];
    }

    internal int Height { get; }

    internal int Width { get; }

    /// <summary>How many places there are.</summary>
    internal int Count => Height * Width;

    internal int Features { get; }

    internal bool IsBytes => _bytes is not null;

    internal Span<sbyte> Bytes(int place) => _bytes.AsSpan(place * Features, Features);

    internal Span<float> Floats(int place) => _floats.AsSpan(place * Features, Features);

    /// <summary>Copies the features of a place of another map behind some of a place of this one.</summary>
    internal void Copy(int place, int offset, FeatureMap source, int from)
    {
        if (_bytes is not null)
            source.Bytes(from).CopyTo(Bytes(place)[offset..]);
        else
            source.Floats(from).CopyTo(Floats(place)[offset..]);
    }

    internal void Write(int place, int offset, ReadOnlySpan<float> values)
    {
        if (_bytes is null)
        {
            values.CopyTo(Floats(place)[offset..]);
            return;
        }

        Span<sbyte> target = Bytes(place).Slice(offset, values.Length);
        for (int i = 0; i < target.Length; i++)
            target[i] = ToByte(values[i] * sbyte.MaxValue);
    }

    /// <summary>Rounds to the nearest byte, halves away from zero, without -128.</summary>
    internal static sbyte ToByte(float value)
    {
        int rounded = value >= 0 ? (int)(value + 0.5f) : -(int)(-value + 0.5f);
        return (sbyte)Math.Clamp(rounded, -sbyte.MaxValue, sbyte.MaxValue);
    }
}
