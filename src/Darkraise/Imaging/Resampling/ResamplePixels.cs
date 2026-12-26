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
        bool linear = _linear;
        switch (_sample)
        {
            case SampleType.UInt8 when linear:
                DecodeLinear(pixels, values);
                linear = false;
                break;
            case SampleType.UInt8:
                ResampleRows.FromBytes(pixels[..values.Length], values);
                break;
            case SampleType.UInt16:
                ResampleRows.FromWords(MemoryMarshal.Cast<byte, ushort>(pixels)[..values.Length], values);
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

        if (linear)
        {
            for (int offset = 0; offset < values.Length; offset += Channels)
            {
                Span<float> pixel = values.Slice(offset, Channels);
                for (int c = 0; c < pixel.Length; c++)
                {
                    if (c != _alpha)
                        pixel[c] = ToLinear(pixel[c]);
                }
            }
        }

        if (_straight)
            ResampleRows.Premultiply(values, Channels, _alpha);
    }

    // The linear light of every 8-bit sample.
    private static readonly float[] LinearBytes = [.. Enumerable.Range(0, 256).Select(level => ToLinear(level / 255f))];

    private static readonly float[] UnitBytes = [.. Enumerable.Range(0, 256).Select(level => level / 255f)];

    private void DecodeLinear(ReadOnlySpan<byte> pixels, Span<float> values)
    {
        ReadOnlySpan<float> linear = LinearBytes;
        ReadOnlySpan<float> unit = UnitBytes;
        pixels = pixels[..values.Length];
        if (Channels == 4 && _alpha is 0 or 3)
        {
            ReadOnlySpan<float> first = _alpha == 0 ? unit : linear;
            ReadOnlySpan<float> last = _alpha == 0 ? linear : unit;
            for (; values.Length >= 4 && pixels.Length >= 4; values = values[4..], pixels = pixels[4..])
            {
                values[0] = first[pixels[0]];
                values[1] = linear[pixels[1]];
                values[2] = linear[pixels[2]];
                values[3] = last[pixels[3]];
            }

            return;
        }

        for (int i = 0; i < values.Length; i++)
            values[i] = (i % Channels == _alpha ? unit : linear)[pixels[i]];
    }

    // The values are overwritten on the way.
    internal void Encode(Span<float> values, Span<byte> pixels, int pixelCount)
    {
        values = values[..(pixelCount * Channels)];
        if (_straight)
            ResampleRows.Unpremultiply(values, Channels, _alpha);
        if (_linear)
        {
            for (int offset = 0; offset < values.Length; offset += Channels)
            {
                Span<float> pixel = values.Slice(offset, Channels);
                for (int c = 0; c < pixel.Length; c++)
                {
                    if (c != _alpha)
                        pixel[c] = FromLinear(pixel[c]);
                }
            }
        }

        switch (_sample)
        {
            case SampleType.UInt8:
                ResampleRows.ToBytes(values, pixels[..values.Length]);
                break;
            case SampleType.UInt16:
                ResampleRows.ToWords(values, MemoryMarshal.Cast<byte, ushort>(pixels)[..values.Length]);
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

    // The table stops at zero, where the curve goes on along its linear segment: a float sample below zero, and the
    // undershoot of a filter with negative lobes, keep their sign.
    private static float ToLinear(float encoded) => encoded <= 0f ? encoded / 12.92f : SrgbTransfer.Decode(encoded);

    private static float FromLinear(float linear) => linear <= 0f ? linear * 12.92f : SrgbTransfer.Encode(linear);
}
