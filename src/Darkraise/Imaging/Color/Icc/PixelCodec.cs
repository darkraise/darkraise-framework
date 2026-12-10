using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// One pixel format as a colour transform reads and writes it: where a pixel keeps each of its profile's channels and
/// its alpha, how a stored sample relates to the value a pipeline works on, and how alpha is carried. A stored sample
/// is a float as it is and an integer divided by its maximum; the device value is that sample for gray, RGB and plain
/// CMYK, one minus it for inverted CMYK, and Lab and XYZ in natural units (the ICC encodings at 8 and 16 bits). A
/// premultiplied format's stored colour is divided by its alpha first, and a pixel of alpha 0 has stored colour 0.
/// </summary>
internal sealed class PixelCodec
{
    // device = stored * _scale + _offset, per channel; null where every channel is the stored sample itself.
    private readonly float[]? _scale;
    private readonly float[]? _offset;

    private PixelCodec(PixelFormat format, ColorSpaceClass space)
    {
        Sample = format.SampleType;
        Premultiplied = format.AlphaMode == AlphaMode.Premultiplied;
        Channels = space switch
        {
            ColorSpaceClass.Gray => 1,
            ColorSpaceClass.Cmyk => 4,
            _ => 3,
        };
        int first = format.AlphaFirst ? 1 : 0;
        Order = new int[Channels];
        for (int i = 0; i < Channels; i++)
            Order[i] = first + (format.ChannelOrder == ChannelOrder.Bgr ? Channels - 1 - i : i);
        Alpha =
            format.AlphaMode == AlphaMode.None ? -1
            : format.AlphaFirst ? 0
            : Channels;
        SampleBytes = Sample switch
        {
            SampleType.UInt8 => 1,
            SampleType.Float32 => 4,
            _ => 2,
        };
        Stride = format.BytesPerPixel(0);

        if (format.Inverted)
        {
            _scale = [-1f, -1f, -1f, -1f];
            _offset = [1f, 1f, 1f, 1f];
        }
        else if (space == ColorSpaceClass.Lab && !IsFloat)
        {
            // 8 bits: L = v·100/255, a = b = v − 128. 16 bits: L = v·100/65535, a = b = v/257 − 128.
            _scale = [100f, 255f, 255f];
            _offset = [0f, -128f, -128f];
        }
        else if (space == ColorSpaceClass.Xyz && !IsFloat)
        {
            // ICC u1Fixed15: 32768 is 1.0.
            _scale = [65535f / 32768f, 65535f / 32768f, 65535f / 32768f];
            _offset = [0f, 0f, 0f];
        }
    }

    public SampleType Sample { get; }

    public bool IsFloat => Sample is SampleType.Float16 or SampleType.Float32;

    /// <summary>The profile's channels, alpha apart.</summary>
    public int Channels { get; }

    /// <summary>The sample within a pixel of each of the profile's channels.</summary>
    public int[] Order { get; }

    /// <summary>The sample that holds alpha, or -1.</summary>
    public int Alpha { get; }

    public bool Premultiplied { get; }

    public int SampleBytes { get; }

    /// <summary>A pixel's bytes.</summary>
    public int Stride { get; }

    /// <summary>
    /// The codec of <paramref name="format"/> for pixels of <paramref name="profile"/>. The format's colour model must
    /// be the profile's colour space, an XYZ profile pairing with an RGB-model format that holds X, Y and Z.
    /// </summary>
    /// <exception cref="ArgumentException">The model is not the profile's; the message names both.</exception>
    /// <exception cref="NotSupportedException">An XYZ profile with an 8-bit format, which has no encoding.</exception>
    public static PixelCodec Of(PixelFormat format, ColorProfile profile, string parameterName)
    {
        ColorModel model = profile.ColorSpace switch
        {
            ColorSpaceClass.Gray => ColorModel.Gray,
            ColorSpaceClass.Cmyk => ColorModel.Cmyk,
            ColorSpaceClass.Lab => ColorModel.Lab,
            _ => ColorModel.Rgb,
        };
        if (format.ColorModel != model)
        {
            throw new ArgumentException(
                $"The format {format} holds {format.ColorModel} pixels and the profile is a {profile.ColorSpace} profile.",
                parameterName
            );
        }
        if (profile.ColorSpace == ColorSpaceClass.Xyz && format.SampleType == SampleType.UInt8)
            throw new NotSupportedException($"XYZ values have no 8-bit encoding, so the pixel format {format} cannot hold them.");
        return new PixelCodec(format, profile.ColorSpace);
    }

    /// <summary>The device value of a stored sample of one channel.</summary>
    public float ToDevice(int channel, float stored) => _scale is null ? stored : (stored * _scale[channel]) + _offset![channel];

    /// <summary>The stored sample of a device value of one channel, neither clamped nor rounded.</summary>
    public float FromDevice(int channel, float device) =>
        _scale is null ? device : (device - _offset![channel]) / _scale[channel];

    /// <summary>
    /// A band's colour as device values in the profile's channel order, and its alpha as stored (1 where the format
    /// has none).
    /// </summary>
    public void Decode(ReadOnlySpan<byte> pixels, Span<float> device, Span<float> alpha, int count)
    {
        int samples = Stride / SampleBytes;
        for (int pixel = 0; pixel < count; pixel++)
        {
            int at = pixel * samples;
            float a = Alpha >= 0 ? Read(pixels, at + Alpha) : 1f;
            alpha[pixel] = a;
            Span<float> values = device.Slice(pixel * Channels, Channels);
            for (int i = 0; i < Channels; i++)
                values[i] = Read(pixels, at + Order[i]);
            if (Premultiplied)
            {
                // A NaN alpha fails the comparison and reads as 0.
                for (int i = 0; i < Channels; i++)
                    values[i] = a > 0f ? values[i] / a : 0f;
            }
            if (_scale is not null)
            {
                for (int i = 0; i < Channels; i++)
                    values[i] = (values[i] * _scale[i]) + _offset![i];
            }
        }
    }

    /// <summary>
    /// The reverse of <see cref="Decode"/>, with the alpha <see cref="Decode"/> of the source gave: integers are
    /// clamped and rounded half to even, floats kept as they are.
    /// </summary>
    public void Encode(ReadOnlySpan<float> device, ReadOnlySpan<float> alpha, Span<byte> pixels, int count)
    {
        int samples = Stride / SampleBytes;
        bool integer = !IsFloat;
        for (int pixel = 0; pixel < count; pixel++)
        {
            int at = pixel * samples;
            float a = integer ? Clamp01(alpha[pixel]) : alpha[pixel];
            for (int i = 0; i < Channels; i++)
            {
                float value = device[(pixel * Channels) + i];
                if (_scale is not null)
                    value = (value - _offset![i]) / _scale[i];
                if (Premultiplied)
                    value = (integer ? Clamp01(value) : value) * a;
                Write(pixels, at + Order[i], value);
            }
            if (Alpha >= 0)
                Write(pixels, at + Alpha, a);
        }
    }

    /// <summary>One sample of an 8-bit or 16-bit pixel, divided by its maximum.</summary>
    public float ReadUnit(ReadOnlySpan<byte> pixel, int sample) =>
        SampleBytes == 1 ? pixel[sample] / 255f : MemoryMarshal.Read<ushort>(pixel[(sample * 2)..]) / 65535f;

    public void WriteUnit(Span<byte> pixel, int sample, float unit)
    {
        if (SampleBytes == 1)
            pixel[sample] = Depth8.FromUnit(unit);
        else
            MemoryMarshal.Write(pixel[(sample * 2)..], Depth16.FromUnit(unit));
    }

    /// <summary>An 8-bit or 16-bit pixel's alpha at 16 bits.</summary>
    public ushort ReadAlpha(ReadOnlySpan<byte> pixel) =>
        SampleBytes == 1 ? Depth16.From8(pixel[Alpha]) : MemoryMarshal.Read<ushort>(pixel[(Alpha * 2)..]);

    public void WriteAlpha(Span<byte> pixel, ushort alpha)
    {
        if (SampleBytes == 1)
            pixel[Alpha] = Depth16.To8(alpha);
        else
            MemoryMarshal.Write(pixel[(Alpha * 2)..], alpha);
    }

    /// <summary>Copies 8-bit premultiplied pixels with their colour divided by their alpha.</summary>
    public void Straighten(ReadOnlySpan<byte> pixels, Span<byte> straight, int count)
    {
        for (int pixel = 0; pixel < count; pixel++)
        {
            ReadOnlySpan<byte> from = pixels.Slice(pixel * Stride, Stride);
            Span<byte> to = straight.Slice(pixel * Stride, Stride);
            int a = from[Alpha];
            to[Alpha] = (byte)a;
            for (int i = 0; i < Channels; i++)
                to[Order[i]] = a == 0 ? (byte)0 : (byte)Math.Min(255, ((from[Order[i]] * 255) + (a / 2)) / a);
        }
    }

    /// <summary>Multiplies the colour of 8-bit pixels by their alpha, in place.</summary>
    public void Premultiply(Span<byte> pixels, int count)
    {
        for (int pixel = 0; pixel < count; pixel++)
        {
            Span<byte> samples = pixels.Slice(pixel * Stride, Stride);
            int a = samples[Alpha];
            for (int i = 0; i < Channels; i++)
                samples[Order[i]] = (byte)(((samples[Order[i]] * a) + 127) / 255);
        }
    }

    private float Read(ReadOnlySpan<byte> pixels, int sample) =>
        Sample switch
        {
            SampleType.UInt8 => pixels[sample] / 255f,
            SampleType.UInt16 => MemoryMarshal.Read<ushort>(pixels[(sample * 2)..]) / 65535f,
            SampleType.Float16 => (float)MemoryMarshal.Read<Half>(pixels[(sample * 2)..]),
            _ => MemoryMarshal.Read<float>(pixels[(sample * 4)..]),
        };

    private void Write(Span<byte> pixels, int sample, float value)
    {
        switch (Sample)
        {
            case SampleType.UInt8:
                pixels[sample] = (byte)Level(value, 255f);
                break;
            case SampleType.UInt16:
                MemoryMarshal.Write(pixels[(sample * 2)..], (ushort)Level(value, 65535f));
                break;
            case SampleType.Float16:
                MemoryMarshal.Write(pixels[(sample * 2)..], (Half)value);
                break;
            default:
                MemoryMarshal.Write(pixels[(sample * 4)..], value);
                break;
        }
    }

    // A NaN fails both comparisons and reads as zero.
    private static float Level(float value, float max)
    {
        float level = MathF.Round(value * max);
        return level >= max ? max
            : level > 0f ? level
            : 0f;
    }

    private static float Clamp01(float value) =>
        value >= 1f ? 1f
        : value > 0f ? value
        : 0f;
}
