using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;
using Darkraise.Pdf.Objects;

namespace Darkraise.Pdf.Writing;

/// <summary>Writes pictures: pixels packed as PNG packs them, and JPEG files as they are.</summary>
internal static class PictureWriter
{
    private const int OpaqueLevel = 255;

    internal static PdfReference Write(PdfFileWriter file, PixelBuffer picture)
    {
        PixelFormat target = picture.Format switch
        {
            { ColorModel: ColorModel.Cmyk } => PixelFormat.Cmyk8,
            { ColorModel: ColorModel.Gray, AlphaMode: AlphaMode.None } => PixelFormat.Gray8,
            { ColorModel: ColorModel.Gray } => PixelFormat.GrayAlpha8,
            { AlphaMode: AlphaMode.None } => PixelFormat.Rgb8,
            _ => PixelFormat.Rgba8,
        };
        if (
            picture.Format is { ColorModel: ColorModel.Cmyk }
                ? !IsInk(picture.Format)
                : !PixelConverter.CanConvert(picture.Format, target)
        )
            throw new ArgumentException($"Pictures of {picture.Format} cannot be written.", nameof(picture));
        int channels = target.ChannelCount;
        bool hasAlpha = target.AlphaMode != AlphaMode.None;
        int colors = hasAlpha ? channels - 1 : channels;
        if (colors == 3 && picture.IccProfile is null && IsGray(picture, target))
            colors = 1;
        var rows = new RowPacker(picture.Width, picture.Height, colors);
        RowPacker? levels = hasAlpha ? new RowPacker(picture.Width, picture.Height, 1) : null;
        byte[] row = new byte[picture.Width * channels];
        bool isOpaque = true;
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> from = picture.GetRow(0, y);
            if (target == PixelFormat.Cmyk8)
                CopyInk(from, picture.Format, row);
            else
                PixelConverter.ConvertRows(picture.Format, from, from.Length, target, row, row.Length, picture.Width, 1);
            Span<byte> to = rows.Row;
            if (colors == channels)
            {
                row.CopyTo(to);
            }
            else
            {
                for (int x = 0; x < picture.Width; x++)
                    row.AsSpan(x * channels, colors).CopyTo(to[(x * colors)..]);
            }

            if (levels is not null)
            {
                Span<byte> level = levels.Row;
                for (int x = 0; x < picture.Width; x++)
                    level[x] = row[(x * channels) + channels - 1];
                isOpaque &= !level.ContainsAnyExcept((byte)OpaqueLevel);
                levels.Add();
            }

            rows.Add();
        }

        PdfReference? mask = isOpaque ? null : WriteRows(file, picture, levels!, Values.Name("DeviceGray"), null);
        return WriteRows(file, picture, rows, GetSpace(file, colors, picture.IccProfile), mask);
    }

    internal static (PdfReference Reference, int Width, int Height) WriteJpeg(PdfFileWriter file, ReadOnlyMemory<byte> jpeg)
    {
        using IByteSource source = ByteSource.FromMemory(jpeg);
        ImageInfo info = new JpegCodec().Identify(source, DecodeLimits.Default, CancellationToken.None);
        if (info.BitsPerSample != 8)
            throw new ArgumentException($"PDF has no JPEG pictures of {info.BitsPerSample} bits.", nameof(jpeg));
        int colors = info.PixelFormat.ColorModel switch
        {
            ColorModel.Gray => 1,
            ColorModel.Cmyk => 4,
            _ => 3,
        };
        PdfDictionary dictionary = Describe(info.Width, info.Height, GetSpace(file, colors, info.IccProfile))
            .With(
                ("Filter", Values.Name("DCTDecode")),
                ("Decode", info.PixelFormat.Inverted ? Values.Numbers(1, 0, 1, 0, 1, 0, 1, 0) : null)
            );
        return (file.AddStream(dictionary, jpeg, isPacked: false), info.Width, info.Height);
    }

    // A scanned page is seldom said to be gray, and is a third of the size then.
    private static bool IsGray(PixelBuffer picture, PixelFormat target)
    {
        int channels = target.ChannelCount;
        byte[] row = new byte[picture.Width * channels];
        for (int y = 0; y < picture.Height; y++)
        {
            ReadOnlySpan<byte> from = picture.GetRow(0, y);
            PixelConverter.ConvertRows(picture.Format, from, from.Length, target, row, row.Length, picture.Width, 1);
            for (int x = 0; x < row.Length; x += channels)
                if (row[x] != row[x + 1] || row[x] != row[x + 2])
                    return false;
        }

        return true;
    }

    private static bool IsInk(PixelFormat format) =>
        format.Layout == PixelLayout.Interleaved
        && format.AlphaMode == AlphaMode.None
        && format.SampleType is SampleType.UInt8 or SampleType.UInt16;

    private static void CopyInk(ReadOnlySpan<byte> from, PixelFormat format, Span<byte> to)
    {
        if (format.SampleType == SampleType.UInt8)
        {
            from[..to.Length].CopyTo(to);
        }
        else
        {
            ReadOnlySpan<ushort> samples = MemoryMarshal.Cast<byte, ushort>(from);
            for (int i = 0; i < to.Length; i++)
                to[i] = (byte)((samples[i] + 128) / 257);
        }

        if (format.Inverted)
        {
            foreach (ref byte sample in to)
                sample = (byte)~sample;
        }
    }

    private static PdfDictionary Describe(int width, int height, PdfObject space) =>
        Values.Dictionary(
            ("Type", Values.Name("XObject")),
            ("Subtype", Values.Name("Image")),
            ("Width", Values.Integer(width)),
            ("Height", Values.Integer(height)),
            ("ColorSpace", space),
            ("BitsPerComponent", Values.Integer(8))
        );

    private static PdfReference WriteRows(
        PdfFileWriter file,
        PixelBuffer picture,
        RowPacker rows,
        PdfObject space,
        PdfReference? mask
    )
    {
        const int PngPredictor = 15;
        PdfDictionary dictionary = Describe(picture.Width, picture.Height, space)
            .With(
                ("SMask", mask),
                (
                    "DecodeParms",
                    Values.Dictionary(
                        ("Predictor", Values.Integer(PngPredictor)),
                        ("Colors", Values.Integer(rows.Colors)),
                        ("Columns", Values.Integer(picture.Width))
                    )
                )
            );
        return file.AddFiltered(dictionary, rows.Packed);
    }

    // The colours of the picture's own profile, when it is one for as many components.
    private static PdfObject GetSpace(PdfFileWriter file, int colors, byte[]? profile)
    {
        const int SpaceAt = 16;
        (string device, string signature) = colors switch
        {
            1 => ("DeviceGray", "GRAY"),
            4 => ("DeviceCMYK", "CMYK"),
            _ => ("DeviceRGB", "RGB "),
        };
        if (profile is null || profile.Length < 128 || !System.Text.Ascii.Equals(profile.AsSpan(SpaceAt, 4), signature))
            return Values.Name(device);
        PdfDictionary dictionary = Values.Dictionary(("N", Values.Integer(colors)), ("Alternate", Values.Name(device)));
        return Values.Array(Values.Name("ICCBased"), file.AddStream(dictionary, profile));
    }

    // Each row as the difference from its neighbours that is smallest, after a byte that says which.
    private sealed class RowPacker(int width, int height, int colors)
    {
        private readonly byte[] _all = new byte[checked(((width * colors) + 1) * height)];
        private readonly byte[] _scratch = new byte[width * colors];
        private byte[] _row = new byte[width * colors];
        private byte[] _before = new byte[width * colors];
        private int _count;

        internal int Colors => colors;

        internal Span<byte> Row => _row;

        internal ReadOnlyMemory<byte> Packed => _all;

        internal void Add()
        {
            PngFilters.FilterBest(_row, _before, colors, _all.AsSpan(_count, _row.Length + 1), _scratch);
            _count += _row.Length + 1;
            (_row, _before) = (_before, _row);
        }
    }
}
