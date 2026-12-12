using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Serving;

// An encoder's working bytes and its output's bytes, each per target pixel of one frame.
internal readonly record struct EncoderCost(double WorkingBytesPerPixel, double EncodedBytesPerPixel);

// A measured row of the table: its format and the options it is measured at, the top of its quality band.
internal sealed record EncoderRow(string Name, string FormatId, EncoderOptions Options);

internal static class ServingEncoderTable
{
    // A codec the table does not know: a stated guess (README).
    public static readonly EncoderCost Unknown = new(16, 16);

    private static readonly AsyncLocal<(string FormatId, EncoderCost Cost)?> Override = new();

    // The WebP, JPEG, PNG, GIF and AVIF rows are measured, and EncoderTableTests pins them: each entry is the largest of its
    // photograph, noise and animation measures over two runs of
    // tools/test.sh --project core "FullyQualifiedName~EncoderTableTests" sampling at 1/1024 of the warm-up encode's
    // allocated bytes, times 1.05 for the in-process meter's jitter, rounded up to 0.25 (2026-12-12). WebP and GIF
    // working bytes grow with the target's pixels and with its detail: noise needs several times what a photograph does.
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
            "png" => new(38.25, 4.25),
            "gif" => new(112.5, 1),
            "avif" => Avif(options as AvifEncoderOptions ?? new AvifEncoderOptions()),
            "bmp" => new(4, 4.2),
            "ico" or "cur" => new(8, 4.5),
            "tga" => new(4, 4.2),
            "qoi" => new(4, 5.1),
            // Plain PNM writes up to six characters per 16-bit sample, four samples a pixel.
            "pnm" => options is PnmEncoderOptions { Plain: true } ? new(4, 24.5) : new(4, 8.1),
            _ => Unknown,
        };
    }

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
    // pick in the middle band. The RGBA noise measure codes its alpha as a second stream at the same quality, which
    // sets every encoded size.
    private static EncoderCost Avif(AvifEncoderOptions options) =>
        (options.Speed, options.Lossless, options.Quality) switch
        {
            (6, true, _) => new(48.5, 6.25),
            (6, _, >= 90) => new(26.25, 3.5),
            (6, _, >= 50) => new(72, 2),
            (6, _, _) => new(44.25, 1.25),
            (_, true, _) => new(48.5, 6.25),
            (_, _, >= 90) => new(26.25, 3.5),
            (_, _, >= 50) => new(24.5, 2),
            _ => new(19.25, 1.25),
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
