using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Serving;

// An encoder's working bytes and its output's bytes, each per pixel of ServingEncoderTable.CodedPixels in one frame.
internal readonly record struct EncoderCost(double WorkingBytesPerPixel, double EncodedBytesPerPixel);

// A measured row of the table: its format and the options it is measured at, the top of its quality band.
internal sealed record EncoderRow(string Name, string FormatId, EncoderOptions Options);

internal static class ServingEncoderTable
{
    // A codec the table does not know: a stated guess (README).
    public static readonly EncoderCost Unknown = new(16, 16);

    private static readonly AsyncLocal<(string FormatId, EncoderCost Cost)?> Override = new();

    // Every row is measured: each entry is the largest of its photograph, noise, widest-format noise and animation
    // measures over two Release runs on linux-x64, sampling at 1/1024 of the warm-up encode's allocated bytes, times
    // 1.05 for the in-process meter's jitter, rounded up to 0.25 (2026-12-12; the 16-bit, float and BMP to PNM rows
    // 2026-12-13; PNG 2026-12-19, once the meter counted CodecBuffers' large store; TIFF 2026-12-22; HEIC 2026-12-23).
    // Serving keeps a 16-bit or float source's sample type, so PNG, AVIF, HEIC and TIFF rows cover 16-bit pixels and PNM
    // covers PFM. WebP and GIF working bytes grow with the target's pixels and with its detail: noise needs several times
    // what a photograph does. BMP, ICO, CUR, TGA, QOI, PNM, TIFF and HEIC build the whole file before writing it, so their
    // working bytes include it.
    public static IReadOnlyList<EncoderRow> MeasuredRows { get; } =
    [
        new("webp-lossless", "webp", new WebPEncoderOptions { Lossless = true }),
        new("webp-q0-49", "webp", new WebPEncoderOptions { Quality = 49 }),
        new("webp-q50-89", "webp", new WebPEncoderOptions { Quality = 89 }),
        new("webp-q90-100", "webp", new WebPEncoderOptions { Quality = 100 }),
        new("jpeg-q0-49-420", "jpeg", new JpegEncoderOptions { Quality = 49 }),
        new("jpeg-q50-89-420", "jpeg", new JpegEncoderOptions { Quality = 89 }),
        new("jpeg-q90-100-420", "jpeg", new JpegEncoderOptions { Quality = 100 }),
        new("jpeg-q0-49-444", "jpeg", new JpegEncoderOptions { Quality = 49, Subsampling = ChromaSubsampling.Y444 }),
        new("jpeg-q50-89-444", "jpeg", new JpegEncoderOptions { Quality = 89, Subsampling = ChromaSubsampling.Y444 }),
        new("jpeg-q90-100-444", "jpeg", new JpegEncoderOptions { Quality = 100, Subsampling = ChromaSubsampling.Y444 }),
        new("png", "png", new PngEncoderOptions()),
        new("gif", "gif", new GifEncoderOptions()),
        new("avif-lossless-s6", "avif", new AvifEncoderOptions { Lossless = true }),
        new("avif-q0-49-s6", "avif", new AvifEncoderOptions { Quality = 49 }),
        new("avif-q50-89-s6", "avif", new AvifEncoderOptions { Quality = 89 }),
        new("avif-q90-100-s6", "avif", new AvifEncoderOptions { Quality = 100 }),
        new("avif-lossless-s9", "avif", new AvifEncoderOptions { Lossless = true, Speed = 9 }),
        new("avif-q0-49-s9", "avif", new AvifEncoderOptions { Quality = 49, Speed = 9 }),
        new("avif-q50-89-s9", "avif", new AvifEncoderOptions { Quality = 89, Speed = 9 }),
        new("avif-q90-100-s9", "avif", new AvifEncoderOptions { Quality = 100, Speed = 9 }),
        new("heic-q0-49", "heic", new HeicEncoderOptions { Quality = 49 }),
        new("heic-q50-89", "heic", new HeicEncoderOptions { Quality = 89 }),
        new("heic-q90-100", "heic", new HeicEncoderOptions { Quality = 100 }),
        new("heic-q0-49-fast", "heic", new HeicEncoderOptions { Quality = 49, Fast = true }),
        new("heic-q50-89-fast", "heic", new HeicEncoderOptions { Quality = 89, Fast = true }),
        new("heic-q90-100-fast", "heic", new HeicEncoderOptions { Quality = 100, Fast = true }),
        new("png-interlaced", "png", new PngEncoderOptions { Interlace = true }),
        new("bmp", "bmp", new EncoderOptions()),
        new("ico", "ico", new EncoderOptions()),
        new("cur", "cur", new EncoderOptions()),
        new("tga", "tga", new EncoderOptions()),
        new("qoi", "qoi", new EncoderOptions()),
        new("pnm", "pnm", new PnmEncoderOptions()),
        new("pnm-plain", "pnm", new PnmEncoderOptions { Plain = true }),
        new("tiff-none", "tiff", new TiffEncoderOptions { Compression = TiffCompression.None }),
        new("tiff-packbits", "tiff", new TiffEncoderOptions { Compression = TiffCompression.PackBits }),
        new("tiff-lzw", "tiff", new TiffEncoderOptions()),
        new("tiff-deflate", "tiff", new TiffEncoderOptions { Compression = TiffCompression.Zip }),
        new("jpeg2000-lossless", "jpeg2000", new Jpeg2000EncoderOptions()),
        new("jpeg2000-lossy", "jpeg2000", new Jpeg2000EncoderOptions { CompressionRatios = [10] }),
        new("jpeg2000-lossy-half", "jpeg2000", new Jpeg2000EncoderOptions { CompressionRatios = [2] }),
        new("jpeg2000-lossy-reversible", "jpeg2000", new Jpeg2000EncoderOptions { CompressionRatios = [10], Reversible = true }),
    ];

    public static EncoderCost For(string formatId, EncoderOptions options)
    {
        ArgumentNullException.ThrowIfNull(formatId);
        ArgumentNullException.ThrowIfNull(options);
        if (Override.Value is { } replaced && replaced.FormatId == formatId)
            return replaced.Cost;
        return formatId switch
        {
            "webp" => WebP(options as WebPEncoderOptions ?? new WebPEncoderOptions()),
            "jpeg" => Jpeg(options as JpegEncoderOptions ?? new JpegEncoderOptions()),
            "png" => new(21.25, 8.5),
            "gif" => new(112.5, 1),
            "avif" => Avif(options as AvifEncoderOptions ?? new AvifEncoderOptions()),
            "heic" => Heic(options as HeicEncoderOptions ?? new HeicEncoderOptions()),
            "bmp" => new(4.25, 4.2),
            "ico" or "cur" => new(29.5, 4.5),
            "tga" => new(4.25, 4.2),
            "qoi" => new(5.25, 5.1),
            // Plain PNM writes up to six characters per 16-bit sample.
            "pnm" => options is PnmEncoderOptions { Plain: true } ? new(19, 24.5) : new(12.75, 12.75),
            "tiff" => Tiff(options as TiffEncoderOptions ?? new TiffEncoderOptions()),
            "jpeg2000" => Jpeg2000(options as Jpeg2000EncoderOptions ?? new Jpeg2000EncoderOptions()),
            _ => Unknown,
        };
    }

    // The pixels a cost counts for a target of this size: these encoders code whole blocks, and in a thin picture most of
    // a block can lie past its edge and still cost bytes.
    public static long CodedPixels(string formatId, EncoderOptions options, SizeI size)
    {
        int block = formatId switch
        {
            "jpeg" => options is JpegEncoderOptions { Subsampling: ChromaSubsampling.Y444 } ? 8 : 16,
            "avif" or "heic" => 8,
            _ => 1,
        };
        return RoundUp(size.Width, block) * RoundUp(size.Height, block);
    }

    private static long RoundUp(int side, int block) => ((long)side + block - 1) / block * block;

    // Replaces one format's row for the calling flow until the result is disposed.
    internal static IDisposable OverrideForTest(string formatId, EncoderCost cost)
    {
        (string, EncoderCost)? previous = Override.Value;
        Override.Value = (formatId, cost);
        return new Restore(previous);
    }

    private sealed class Restore((string FormatId, EncoderCost Cost)? previous) : IDisposable
    {
        public void Dispose() => Override.Value = previous;
    }

    private static EncoderCost WebP(WebPEncoderOptions options) =>
        options.Lossless ? new(337.75, 4.25)
        : options.Quality >= 90 ? new(71.5, 2.25)
        : options.Quality >= 50 ? new(74.25, 2)
        : new(68.25, 1.75);

    // Lossless codes RGB through the identity matrix at 4:4:4, above any quality band; each band is measured at its
    // top, quality 100 coding qindex 0 in the requested layout. Speed 6's RD search holds more than speed 9's non-RD
    // pick in the middle band. The 16-bit RGBA noise measure codes 10-bit colour and its alpha as a second stream at the
    // same quality, which sets every encoded size.
    private static EncoderCost Avif(AvifEncoderOptions options) =>
        (options.Speed, options.Lossless, options.Quality) switch
        {
            (6, true, _) => new(48.5, 8.25),
            (6, _, >= 90) => new(29.75, 5),
            (6, _, >= 50) => new(91.25, 2.25),
            (6, _, _) => new(44.25, 1.25),
            (_, true, _) => new(48.5, 8.25),
            (_, _, >= 90) => new(29.75, 5),
            (_, _, >= 50) => new(24.5, 2.25),
            _ => new(19.25, 1.25),
        };

    // The planes, the coded picture and its records set the working bytes, whatever the search; the file adds the rest.
    // Alpha is a second picture as large, so the better of the two qualities covers both.
    private static EncoderCost Heic(HeicEncoderOptions options) =>
        Math.Max(options.Quality, options.AlphaQuality ?? 0) switch
        {
            >= 90 => new(19.25, 3.5),
            >= 50 => new(19, 3),
            _ => new(17.5, 1.5),
        };

    // The widest format, 16-bit RGBA, sets every row. An encode holds its planes as 32-bit values, and later every
    // bit-plane it coded, up to a lossless file's size, beside the file, which is complete in memory before it is written
    // and grows by doubling. A ratio bounds the file alone; decibels bound nothing.
    private static EncoderCost Jpeg2000(Jpeg2000EncoderOptions options)
    {
        double ratio = options.CompressionRatios is [.., var last] ? last : 1;
        if (!(ratio > 1))
            return new(35.25, 9.25);
        double encoded = 8 / ratio + 0.25;
        return new(Math.Max(18.5, 8.75 + 4 * encoded), encoded);
    }

    // The widest format, 16-bit RGBA, sets every row: an encode holds its file and one strip's output buffer, and LZW
    // codes noise past its raw size.
    private static EncoderCost Tiff(TiffEncoderOptions options) =>
        options.Compression switch
        {
            TiffCompression.None => new(8.75, 8.5),
            TiffCompression.PackBits => new(9.75, 8.5),
            TiffCompression.Zip => new(10, 8.5),
            _ => new(13.5, 11.75),
        };

    // 4:2:2 takes the 4:4:4 rows: its chroma is between the two.
    private static EncoderCost Jpeg(JpegEncoderOptions options)
    {
        bool full = options.Subsampling != ChromaSubsampling.Y420;
        return options.Quality >= 90 ? (full ? new(13, 4.5) : new(3.5, 2.25))
            : options.Quality >= 50 ? (full ? new(3.5, 2) : new(2, 1))
            : full ? new(2, 1)
            : new(1, 0.5);
    }
}
