using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using SrgbTransfer = Darkraise.Imaging.Color.SrgbTransfer;

namespace Darkraise.Imaging.Resampling;

// The pixel steps on either side of the filter: a row of a format to 32-bit floats per channel and back. Decoding
// divides integers by their maximum, takes colour to linear light when asked and premultiplies straight alpha;
// encoding undoes each step in the opposite order.
internal readonly struct ResamplePixels
{
    private readonly SampleType _sample;
    private readonly int _alpha;
    private readonly bool _straight;
    private readonly bool _linear;

    internal ResamplePixels(PixelFormat format, bool linearLight)
    {
        _sample = format.SampleType;
        Channels = format.ChannelCount;
        _alpha =
            format.AlphaMode == AlphaMode.None ? -1
            : format.AlphaFirst ? 0
            : Channels - 1;
        _straight = format.AlphaMode == AlphaMode.Straight;
        _linear = linearLight;
    }

    internal int Channels { get; }

    internal static bool Supports(PixelFormat format) =>
        format.Layout == PixelLayout.Interleaved
        && format.ColorModel is ColorModel.Gray or ColorModel.Rgb or ColorModel.Cmyk or ColorModel.Lab;

    // The sRGB transfer function describes gray and RGB samples only.
    internal static bool HasLinearLight(PixelFormat format) => format.ColorModel is ColorModel.Gray or ColorModel.Rgb;

    internal void Decode(ReadOnlySpan<byte> pixels, Span<float> values, int pixelCount)
    {
        values = values[..(pixelCount * Channels)];
        switch (_sample)
        {
            case SampleType.UInt8:
                for (int i = 0; i < values.Length; i++)
                    values[i] = pixels[i] / 255f;
                break;
            case SampleType.UInt16:
                ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(pixels);
                for (int i = 0; i < values.Length; i++)
                    values[i] = words[i] / 65535f;
                break;
            case SampleType.Float16:
                ReadOnlySpan<Half> halves = MemoryMarshal.Cast<byte, Half>(pixels);
                for (int i = 0; i < values.Length; i++)
                    values[i] = (float)halves[i];
                break;
            default:
                MemoryMarshal.Cast<byte, float>(pixels)[..values.Length].CopyTo(values);
                break;
        }

        if (!_linear && !_straight)
        {
            return;
        }

        for (int offset = 0; offset < values.Length; offset += Channels)
        {
            Span<float> pixel = values.Slice(offset, Channels);
            float alpha = _straight ? pixel[_alpha] : 1f;
            for (int c = 0; c < pixel.Length; c++)
            {
                if (c == _alpha)
                    continue;
                float value = pixel[c];
                if (_linear)
                    value = ToLinear(value);
                if (_straight)
                    value *= alpha;
                pixel[c] = value;
            }
        }
    }

    // The values are overwritten on the way.
    internal void Encode(Span<float> values, Span<byte> pixels, int pixelCount)
    {
        values = values[..(pixelCount * Channels)];
        if (_linear || _straight)
        {
            for (int offset = 0; offset < values.Length; offset += Channels)
            {
                Span<float> pixel = values.Slice(offset, Channels);
                float alpha = _straight ? pixel[_alpha] : 1f;
                for (int c = 0; c < pixel.Length; c++)
                {
                    if (c == _alpha)
                        continue;
                    float value = pixel[c];
                    if (_straight)
                        value = alpha != 0f ? value / alpha : 0f;
                    if (_linear)
                        value = FromLinear(value);
                    pixel[c] = value;
                }
            }
        }

        switch (_sample)
        {
            case SampleType.UInt8:
                for (int i = 0; i < values.Length; i++)
                    pixels[i] = (byte)MathF.Round(Unit(values[i]) * 255f);
                break;
            case SampleType.UInt16:
                Span<ushort> words = MemoryMarshal.Cast<byte, ushort>(pixels);
                for (int i = 0; i < values.Length; i++)
                    words[i] = (ushort)MathF.Round(Unit(values[i]) * 65535f);
                break;
            case SampleType.Float16:
                Span<Half> halves = MemoryMarshal.Cast<byte, Half>(pixels);
                for (int i = 0; i < values.Length; i++)
                    halves[i] = (Half)values[i];
                break;
            default:
                values.CopyTo(MemoryMarshal.Cast<byte, float>(pixels));
                break;
        }
    }

    private static float Unit(float value) =>
        value >= 1f ? 1f
        : value > 0f ? value
        : 0f;

    // The table stops at zero, where the curve goes on along its linear segment: a float sample below zero, and the
    // undershoot of a filter with negative lobes, keep their sign.
    private static float ToLinear(float encoded) => encoded <= 0f ? encoded / 12.92f : SrgbTransfer.Decode(encoded);

    private static float FromLinear(float linear) => linear <= 0f ? linear * 12.92f : SrgbTransfer.Encode(linear);
}
