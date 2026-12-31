using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.Jpeg2000;

// The encoder's side: a pixel buffer's rows as components of 8 or 16 bits, in the order gray or RGB, then alpha.
internal static class SampleSource
{
    // Whether the format is one the encoder takes: gray, gray with alpha, RGB, RGBA and BGRA, straight alpha, 8 or 16
    // bits.
    internal static bool Supports(PixelFormat format) =>
        format.ColorModel is ColorModel.Gray or ColorModel.Rgb
        && format.SampleType is SampleType.UInt8 or SampleType.UInt16
        && format.AlphaMode is AlphaMode.None or AlphaMode.Straight
        && !format.AlphaFirst
        && (format.ChannelOrder != ChannelOrder.Bgr || format.AlphaMode == AlphaMode.Straight);

    internal static CodestreamComponent[] Components(PixelFormat format)
    {
        CheckSupported(format);
        var components = new CodestreamComponent[format.ChannelCount];
        Array.Fill(components, new CodestreamComponent(1, 1, format.SampleType == SampleType.UInt8 ? 8 : 16, false));
        return components;
    }

    // Copies area's samples of one component into samples, area.Width values a row.
    internal static void CopyComponent(PixelBuffer buffer, int component, RectI area, Span<int> samples)
    {
        PixelFormat format = buffer.Format;
        CheckSupported(format);
        int step = format.ChannelCount;
        ArgumentOutOfRangeException.ThrowIfNegative(component);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(component, step);
        int channel = format.ChannelOrder == ChannelOrder.Bgr && component < 3 ? 2 - component : component;
        int first = area.X * step + channel;
        for (int y = 0; y < area.Height; y++)
        {
            ReadOnlySpan<byte> row = buffer.GetRow(0, area.Y + y);
            Span<int> target = samples.Slice(y * area.Width, area.Width);
            if (format.SampleType == SampleType.UInt8)
                for (int x = 0, at = first; x < target.Length; x++, at += step)
                    target[x] = row[at];
            else
            {
                ReadOnlySpan<ushort> wide = MemoryMarshal.Cast<byte, ushort>(row);
                for (int x = 0, at = first; x < target.Length; x++, at += step)
                    target[x] = wide[at];
            }
        }
    }

    private static void CheckSupported(PixelFormat format)
    {
        if (!Supports(format))
            throw new ArgumentException($"JPEG 2000 does not hold {format} pixels.", nameof(format));
    }
}
