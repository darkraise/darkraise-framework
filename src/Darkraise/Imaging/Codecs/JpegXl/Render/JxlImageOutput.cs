// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/render_pipeline/stage_write.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Color;
using Darkraise.Imaging.Codecs.JpegXl.Frames;
using Darkraise.Imaging.Codecs.JpegXl.Simd;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs.JpegXl.Render;

// WriteToOutputStage: a frame's float samples written to a sink in the format it chooses among D4's, in bands of the
// extent. Integers are scaled, clamped and rounded to even as libjxl does, 8-bit ones with its ordered dither (the
// scalar target's pattern).
internal static class JxlImageOutput
{
    private const int BandRows = 256;

    // kDither's 8 x 8 pattern, indexed by (y % 8) * 8 + x % 8.
    private static readonly float[] Dither =
    [
        -0.4921875f,
        0.0078125f,
        -0.3671875f,
        0.1328125f,
        -0.4609375f,
        0.0390625f,
        -0.3359375f,
        0.1640625f,
        0.2578125f,
        -0.2421875f,
        0.3828125f,
        -0.1171875f,
        0.2890625f,
        -0.2109375f,
        0.4140625f,
        -0.0859375f,
        -0.3046875f,
        0.1953125f,
        -0.4296875f,
        0.0703125f,
        -0.2734375f,
        0.2265625f,
        -0.3984375f,
        0.1015625f,
        0.4453125f,
        -0.0546875f,
        0.3203125f,
        -0.1796875f,
        0.4765625f,
        -0.0234375f,
        0.3515625f,
        -0.1484375f,
        -0.4453125f,
        0.0546875f,
        -0.3203125f,
        0.1796875f,
        -0.4765625f,
        0.0234375f,
        -0.3515625f,
        0.1484375f,
        0.3046875f,
        -0.1953125f,
        0.4296875f,
        -0.0703125f,
        0.2734375f,
        -0.2265625f,
        0.3984375f,
        -0.1015625f,
        -0.2578125f,
        0.2421875f,
        -0.3828125f,
        0.1171875f,
        -0.2890625f,
        0.2109375f,
        -0.4140625f,
        0.0859375f,
        0.4921875f,
        -0.0078125f,
        0.3671875f,
        -0.1328125f,
        0.4609375f,
        -0.0390625f,
        0.3359375f,
        -0.1640625f,
    ];

    // D4: CMYK for a Black channel; Float32 for float, deep or HDR samples; alpha as signalled. JPEG XL stores CMYK as
    // 1 - ink (0 is full ink), so CMYK is delivered as inverted values.
    public static PixelFormat NativeFormat(JxlImageMetadata image)
    {
        var depth = image.BitDepth;
        if (IsCmyk(image))
        {
            return Cmyk(depth.FloatingPoint || depth.BitsPerSample > 8 ? SampleType.UInt16 : SampleType.UInt8);
        }

        var color = image.ColorEncoding;
        bool hdr =
            color.Transfer is JxlTransfer.Pq or JxlTransfer.Hlg
            || image.ToneMapping.IntensityTarget > JxlToneMappingInfo.DefaultIntensityTarget;
        var sample =
            depth.FloatingPoint || depth.BitsPerSample > 16 || hdr ? SampleType.Float32
            : depth.BitsPerSample > 8 ? SampleType.UInt16
            : SampleType.UInt8;
        return Interleaved(image, sample);
    }

    public static void Write(
        JxlDecodedFrame frame,
        JxlImageMetadata image,
        int orientation,
        byte[]? iccProfile,
        RectI extent,
        IPixelSink sink,
        CancellationToken cancellationToken
    )
    {
        var native = NativeFormat(image);
        var format = native;
        if (sink is IFormatChoosingSink chooser)
        {
            PixelFormat[] offered = IsCmyk(image)
                ? [Cmyk(SampleType.UInt8), Cmyk(SampleType.UInt16), Cmyk(SampleType.Float32)]
                :
                [
                    Interleaved(image, SampleType.UInt8),
                    Interleaved(image, SampleType.UInt16),
                    Interleaved(image, SampleType.Float16),
                    Interleaved(image, SampleType.Float32),
                ];
            format = chooser.ChooseFormat(native, offered);
            if (!offered.Contains(format))
            {
                throw new InvalidOperationException($"The sink chose {format}, which the JPEG XL codec did not offer.");
            }
        }

        // D5: an XYB image the frame decoder delivered in linear sRGB (OutputEncoding) goes to an integer format sRGB-encoded,
        // the header's profile describing the rows either way.
        var output = image.OutputEncoding;
        if (output != image.ColorEncoding)
        {
            if (format.SampleType is SampleType.UInt8 or SampleType.UInt16)
            {
                JxlFromLinearStage.ApplySrgb(frame.Color, frame.Width * frame.Height, cancellationToken);
                output = output with { Transfer = JxlTransfer.Srgb };
            }

            iccProfile = JxlIccProfiles.Create(output);
        }

        sink.Begin(new ImageHeader(new SizeI(frame.Width, frame.Height), format, orientation, iccProfile, extent));
        var sources = Sources(frame, image);
        int channels = sources.Length;
        int sampleBytes = format.SampleType switch
        {
            SampleType.UInt8 => 1,
            SampleType.UInt16 or SampleType.Float16 => 2,
            _ => 4,
        };
        int stride = extent.Width * channels * sampleBytes;
        int bandRows = Math.Min(BandRows, extent.Height);
        byte[] band = CodecBuffers.Rent(stride * bandRows);
        try
        {
            for (int bandY = 0; bandY < extent.Height; bandY += BandRows)
            {
                JxlCheckpoints.Check(JxlCheckpoint.OutputBand, bandY, cancellationToken);
                int count = Math.Min(BandRows, extent.Height - bandY);
                for (int r = 0; r < count; r++)
                {
                    int y = extent.Y + bandY + r;
                    var row = band.AsSpan(r * stride, stride);
                    for (int c = 0; c < channels; c++)
                    {
                        var input = sources[c].AsSpan((y * frame.Width) + extent.X, extent.Width);
                        WriteChannel(input, row, c, channels, format.SampleType, extent.X, y);
                    }
                }

                sink.WriteRows(0, bandY, count, band.AsSpan(0, count * stride), stride);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }

    private static void WriteChannel(
        ReadOnlySpan<float> input,
        Span<byte> row,
        int c,
        int channels,
        SampleType type,
        int x0,
        int y
    )
    {
        switch (type)
        {
            case SampleType.Float32:
            {
                var output = MemoryMarshal.Cast<byte, float>(row);
                for (int i = 0; i < input.Length; i++)
                {
                    output[(i * channels) + c] = input[i];
                }

                break;
            }

            case SampleType.Float16:
            {
                var output = MemoryMarshal.Cast<byte, Half>(row);
                for (int i = 0; i < input.Length; i++)
                {
                    output[(i * channels) + c] = (Half)input[i];
                }

                break;
            }

            case SampleType.UInt16:
            {
                var output = MemoryMarshal.Cast<byte, ushort>(row);
                for (int i = 0; i < input.Length; i++)
                {
                    output[(i * channels) + c] = (ushort)Rounded(input[i] * 65535f, 65535f);
                }

                break;
            }

            default:
            {
                WriteBytes(input, row[c..], channels, x0, y);
                break;
            }
        }
    }

    // The delivered channels' planes: colour, then black for CMYK or the first alpha channel.
    private static float[][] Sources(JxlDecodedFrame frame, JxlImageMetadata image)
    {
        var extra = image.ExtraChannels;
        var kind = IsCmyk(image) ? JxlExtraChannelType.Black : JxlExtraChannelType.Alpha;
        for (int ec = 0; ec < extra.Count; ec++)
        {
            if (extra[ec].Type == kind)
            {
                return [.. frame.Color, frame.Extra[ec]];
            }
        }

        return frame.Color;
    }

    // A Black channel makes a colour image CMYK; a gray one keeps it as an extra channel only.
    private static bool IsCmyk(JxlImageMetadata image) =>
        image.Find(JxlExtraChannelType.Black) is not null && image.ColorEncoding.ColorSpace != JxlColorSpace.Gray;

    private static PixelFormat Cmyk(SampleType sample) => new(ColorModel.Cmyk, sample, inverted: true);

    // One channel as dithered bytes, channels apart.
    internal static void WriteBytes(ReadOnlySpan<float> input, Span<byte> output, int channels, int x0, int y)
    {
        Span<float> dither = stackalloc float[8];
        for (int i = 0; i < 8; i++)
            dither[i] = Dither[((y % 8) * 8) + ((x0 + i) % 8)];
        int done = JxlSimd.Width == SimdWidth.Scalar ? 0 : WriteBytesV128(input, output, channels, dither);
        for (int i = done; i < input.Length; i++)
            output[i * channels] = (byte)Rounded((input[i] * 255f) + dither[i % 8], 255f);
    }

    // Eight samples at a time; returns how many were written.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static int WriteBytesV128(ReadOnlySpan<float> input, Span<byte> output, int channels, ReadOnlySpan<float> dither)
    {
        Vector128<float> low = Vector128.Create(dither),
            high = Vector128.Create(dither[4..]);
        int i = 0;
        for (; i + 8 <= input.Length; i += 8)
        {
            Vector128<int> first = RoundedLanes((Vector128.Create(input[i..]) * 255f) + low),
                second = RoundedLanes((Vector128.Create(input[(i + 4)..]) * 255f) + high);
            Vector128<short> words = Vector128.Narrow(first, second);
            ulong bytes = Vector128.Narrow(words.AsUInt16(), words.AsUInt16()).AsUInt64().ToScalar();
            Span<byte> target = output.Slice(i * channels, (7 * channels) + 1);
            for (int k = 0; k < target.Length; k += channels)
            {
                target[k] = (byte)bytes;
                bytes >>= 8;
            }
        }

        return i;
    }

    private static Vector128<int> RoundedLanes(Vector128<float> values) =>
        Vector128.ConvertToInt32(
            Vector128.Round(Vector128.Min(Vector128.Max(values, Vector128<float>.Zero), Vector128.Create(255f)))
        );

    private static int Rounded(float value, float max) => (int)MathF.Round(Math.Min(Math.Max(value, 0f), max));

    private static PixelFormat Interleaved(JxlImageMetadata image, SampleType sample)
    {
        var alpha = image.Find(JxlExtraChannelType.Alpha) switch
        {
            null => AlphaMode.None,
            { AlphaAssociated: true } => AlphaMode.Premultiplied,
            _ => AlphaMode.Straight,
        };
        return image.ColorEncoding.ColorSpace == JxlColorSpace.Gray
            ? new PixelFormat(ColorModel.Gray, sample, alpha)
            : new PixelFormat(ColorModel.Rgb, sample, alpha, ChannelOrder.Rgb);
    }
}
