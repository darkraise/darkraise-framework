using System.Runtime.InteropServices;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Testing;

/// <summary>What one round-trip case encodes to: the AVIF file and the encoder's colour reconstruction as y4m.</summary>
public sealed record AvifRoundTripOutput(byte[] File, byte[] Y4m);

/// <summary>
/// Drives the AVIF encoder's picture seam for tools/conformance/avif-encode-host, which reaches no internals: a
/// picture in the coded layout and depth, whose samples come from a function of plane, x and y.
/// </summary>
public static class AvifRoundTrip
{
    /// <summary>Encodes one still and returns the file and its reconstruction in avif_reference's y4m form.</summary>
    /// <param name="width">The picture's width.</param>
    /// <param name="height">The picture's height.</param>
    /// <param name="layout">"mono", "420", "422" or "444".</param>
    /// <param name="qIndex">The base qindex, 1 to 255, or 0 for a lossless frame.</param>
    /// <param name="bitDepth">The coded bit depth, 8, 10 or 12.</param>
    /// <param name="sample">The sample of a plane (0 Y, 1 Cb, 2 Cr) at x and y in that plane, clamped to the depth.</param>
    /// <param name="transform">
    /// A transform every block is forced to, as "&lt;size&gt;:&lt;type&gt;" in the encoder's names (Tx16x8:AdstDct), or null.
    /// </param>
    /// <param name="mode">
    /// A luma mode every block is forced to, as "&lt;mode&gt;[:&lt;angle delta&gt;]" (D45:-3) or "Filter:&lt;mode&gt;", or null.
    /// </param>
    /// <param name="block">
    /// A block every superblock partitions down to, as "&lt;size&gt;[:&lt;transform depth&gt;]" (Block16x16:2), or null.
    /// </param>
    /// <param name="txType">A transform type every luma transform is forced to (AdstDct), or null.</param>
    /// <param name="skip">The skip_txfm every block codes, or null.</param>
    /// <param name="uvMode">
    /// A uv mode every chroma block is forced to, as "&lt;mode&gt;[:&lt;angle delta&gt;]" (V:2) or
    /// "Cfl:&lt;alpha U&gt;:&lt;alpha V&gt;" (Cfl:-3:5), or null.
    /// </param>
    /// <param name="mixed">A seed from which every block draws its mode info, or null.</param>
    /// <param name="speed">The encoder speed, 6 or 9.</param>
    public static AvifRoundTripOutput Encode(
        int width,
        int height,
        string layout,
        int qIndex,
        int bitDepth,
        Func<int, int, int, int> sample,
        string? transform = null,
        string? mode = null,
        string? block = null,
        string? txType = null,
        bool? skip = null,
        string? uvMode = null,
        int? mixed = null,
        int speed = 6
    )
    {
        ArgumentNullException.ThrowIfNull(sample);
        (Av1ChromaLayout coded, int subX, int subY) = layout switch
        {
            "mono" => (Av1ChromaLayout.Mono, 0, 0),
            "420" => (Av1ChromaLayout.Y420, 1, 1),
            "422" => (Av1ChromaLayout.Y422, 1, 0),
            "444" => (Av1ChromaLayout.Y444, 0, 0),
            _ => throw new ArgumentException($"Unknown layout '{layout}'.", nameof(layout)),
        };
        string tag = (bitDepth, coded) switch
        {
            (8, Av1ChromaLayout.Mono) => "Cmono XYSCSS=400",
            (10 or 12, Av1ChromaLayout.Mono) => $"Cmono{bitDepth} XYSCSS=400",
            (8, Av1ChromaLayout.Y420) => "C420jpeg XYSCSS=420JPEG",
            (8, _) => $"C{layout} XYSCSS={layout}",
            (10 or 12, _) => $"C{layout}p{bitDepth} XYSCSS={layout}P{bitDepth}",
            _ => throw new ArgumentException($"Unknown bit depth {bitDepth}.", nameof(bitDepth)),
        };
        int maximum = (1 << bitDepth) - 1;

        Av1Plane Plane(int index, int w, int h)
        {
            var plane = new Av1Plane(w, h, bitDepth);
            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                    plane.Samples[y * w + x] = (ushort)Math.Clamp(sample(index, x, y), 0, maximum);
            }

            return plane;
        }

        int cw = (width + subX) >> subX;
        int ch = (height + subY) >> subY;
        Av1Picture picture =
            coded == Av1ChromaLayout.Mono
                ? new Av1Picture(Plane(0, width, height), null, null, coded)
                : new Av1Picture(Plane(0, width, height), Plane(1, cw, ch), Plane(2, cw, ch), coded);
        var settings = new Av1EncodeSettings
        {
            BaseQIndex = qIndex,
            Lossless = qIndex == 0,
            Layout = coded,
            BitDepth = bitDepth,
            ForcedTransform = transform is null ? null : ParseTransform(transform),
            ForcedMode = mode is null ? null : ParseMode(mode),
            ForcedBlock = block is null ? null : ParseBlock(block),
            ForcedTxType = txType is null ? null : ParseEnum<TxType>(txType, nameof(txType)),
            ForcedSkip = skip,
            ForcedUvMode = uvMode is null ? null : ParseUvMode(uvMode),
            MixedModeInfo = mixed,
            Speed = speed,
        };
        AvifEncodeResult result = AvifCodec.EncodeForTest(picture, settings, CancellationToken.None);
        return new AvifRoundTripOutput(result.File, Y4m(result.Colour, width, height, bitDepth, tag, fullRange: true));
    }

    /// <summary>
    /// Encodes one still from RGB or gray input through the codec's options, as an application encodes, and returns the
    /// file and its reconstruction in avif_reference's y4m form.
    /// </summary>
    /// <param name="width">The image's width.</param>
    /// <param name="height">The image's height.</param>
    /// <param name="input">"rgb8", "rgb16" or "gray16".</param>
    /// <param name="sample">The sample of a channel (0 R or gray, 1 G, 2 B) at x and y, at the input's depth.</param>
    /// <param name="quality">The quality, 0 to 100.</param>
    /// <param name="lossless">Whether the encode is lossless.</param>
    /// <param name="bitDepth">The coded depth of 16-bit input, 10 or 12.</param>
    /// <param name="subsampling">"420", "422" or "444".</param>
    /// <param name="speed">The encoder speed, 6 or 9.</param>
    public static AvifRoundTripOutput EncodeRgb(
        int width,
        int height,
        string input,
        Func<int, int, int, int> sample,
        int quality,
        bool lossless = false,
        int? bitDepth = null,
        string subsampling = "420",
        int speed = 6
    )
    {
        ArgumentNullException.ThrowIfNull(sample);
        PixelFormat format = input switch
        {
            "rgb8" => PixelFormat.Rgb8,
            "rgb16" => PixelFormat.Rgb16,
            "gray16" => PixelFormat.Gray16,
            _ => throw new ArgumentException($"Unknown input '{input}'.", nameof(input)),
        };
        using Pixels.PixelBuffer buffer = Pixels.PixelBuffer.Allocate(width, height, format);
        int channels = format.ChannelCount;
        int maximum = format.SampleType == SampleType.UInt16 ? ushort.MaxValue : byte.MaxValue;
        for (int y = 0; y < height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            Span<ushort> wide = MemoryMarshal.Cast<byte, ushort>(row);
            for (int x = 0; x < width; x++)
            {
                for (int c = 0; c < channels; c++)
                {
                    int value = Math.Clamp(sample(c, x, y), 0, maximum);
                    if (maximum == ushort.MaxValue)
                        wide[x * channels + c] = (ushort)value;
                    else
                        row[x * channels + c] = (byte)value;
                }
            }
        }

        var options = new AvifEncoderOptions
        {
            Quality = quality,
            Lossless = lossless,
            BitDepth = bitDepth,
            Subsampling = subsampling switch
            {
                "420" => ChromaSubsampling.Y420,
                "422" => ChromaSubsampling.Y422,
                "444" => ChromaSubsampling.Y444,
                _ => throw new ArgumentException($"Unknown subsampling '{subsampling}'.", nameof(subsampling)),
            },
            Speed = speed,
        };
        AvifEncodeResult result = AvifCodec.EncodeForTest([new EncodeFrame(buffer)], options, CancellationToken.None);
        Av1Picture colour = result.Colour[0];
        int depth = colour.Y.BitDepth;
        string layout = colour.Layout switch
        {
            Av1ChromaLayout.Mono => "mono",
            Av1ChromaLayout.Y420 => "420",
            Av1ChromaLayout.Y422 => "422",
            _ => "444",
        };
        string tag = (depth, layout) switch
        {
            (8, "mono") => "Cmono XYSCSS=400",
            (_, "mono") => $"Cmono{depth} XYSCSS=400",
            (8, "420") => "C420jpeg XYSCSS=420JPEG",
            (8, _) => $"C{layout} XYSCSS={layout}",
            _ => $"C{layout}p{depth} XYSCSS={layout}P{depth}",
        };
        return new AvifRoundTripOutput(result.File, Y4m(result.Colour, width, height, depth, tag, options.FullRange));
    }

    private static byte[] Y4m(IReadOnlyList<Av1Picture> frames, int width, int height, int bitDepth, string tag, bool fullRange)
    {
        using var y4m = new MemoryStream();
        string range = fullRange ? "FULL" : "LIMITED";
        y4m.Write(Encoding.ASCII.GetBytes($"YUV4MPEG2 W{width} H{height} F25:1 Ip A0:0 {tag} XCOLORRANGE={range}\n"));
        foreach (Av1Picture frame in frames)
        {
            y4m.Write("FRAME\n"u8);
            foreach (Av1Plane? plane in new[] { frame.Y, frame.U, frame.V })
            {
                if (plane is null)
                    continue;
                foreach (ushort value in plane.Samples)
                {
                    y4m.WriteByte((byte)value);
                    if (bitDepth > 8)
                        y4m.WriteByte((byte)(value >> 8));
                }
            }
        }

        return y4m.ToArray();
    }

    // "<PredictionMode>[:<angle delta>]" or "Filter:<FilterIntraMode>".
    private static (PredictionMode, int, FilterIntraMode?) ParseMode(string mode)
    {
        string[] parts = mode.Split(':');
        if (parts is ["Filter", string name] && Enum.TryParse(name, out FilterIntraMode filter))
            return (PredictionMode.Dc, 0, filter);
        if (parts.Length is 1 or 2 && Enum.TryParse(parts[0], out PredictionMode prediction))
        {
            int delta = 0;
            if (parts.Length == 1 || int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out delta))
                return (prediction, delta, null);
        }

        throw new ArgumentException($"Unknown mode '{mode}'.", nameof(mode));
    }

    // "<BlockSize>[:<transform depth>]".
    private static (BlockSize, int) ParseBlock(string block)
    {
        string[] parts = block.Split(':');
        if (parts.Length is 1 or 2 && Enum.TryParse(parts[0], out BlockSize size))
        {
            int depth = 0;
            if (parts.Length == 1 || int.TryParse(parts[1], System.Globalization.CultureInfo.InvariantCulture, out depth))
                return (size, depth);
        }

        throw new ArgumentException($"Unknown block '{block}'.", nameof(block));
    }

    // "<UvPredictionMode>[:<angle delta>]" or "Cfl:<alpha U>:<alpha V>".
    private static (UvPredictionMode, int, int, int) ParseUvMode(string uvMode)
    {
        string[] parts = uvMode.Split(':');
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        if (
            parts is ["Cfl", string u, string v]
            && int.TryParse(u, culture, out int alphaU)
            && int.TryParse(v, culture, out int alphaV)
        )
            return (UvPredictionMode.Cfl, 0, alphaU, alphaV);
        if (parts.Length is 1 or 2 && Enum.TryParse(parts[0], out UvPredictionMode mode))
        {
            int delta = 0;
            if (parts.Length == 1 || int.TryParse(parts[1], culture, out delta))
                return (mode, delta, 0, 0);
        }

        throw new ArgumentException($"Unknown uv mode '{uvMode}'.", nameof(uvMode));
    }

    private static T ParseEnum<T>(string value, string name)
        where T : struct, Enum =>
        Enum.TryParse(value, out T parsed) ? parsed : throw new ArgumentException($"Unknown value '{value}'.", name);

    private static (TxSize, TxType) ParseTransform(string transform)
    {
        string[] parts = transform.Split(':');
        if (parts.Length != 2 || !Enum.TryParse(parts[0], out TxSize size) || !Enum.TryParse(parts[1], out TxType type))
            throw new ArgumentException($"Unknown transform '{transform}'.", nameof(transform));
        return (size, type);
    }
}
