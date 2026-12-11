using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.Pnm;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Serving;

// An encoder's working bytes and its output's bytes, each per target pixel of one frame.
internal readonly record struct EncoderCost(double WorkingBytesPerPixel, double EncodedBytesPerPixel);

internal static class ServingEncoderTable
{
    // A codec the table does not know: a stated guess (README).
    public static readonly EncoderCost Unknown = new(16, 16);

    private static readonly AsyncLocal<(string FormatId, EncoderCost Cost)?> Override = new();

    // Conservative starting rows; the encoder-table measurement sets each from the serving corpus, a noise image and an
    // animated case.
    public static EncoderCost For(string formatId, EncoderOptions options)
    {
        ArgumentNullException.ThrowIfNull(formatId);
        ArgumentNullException.ThrowIfNull(options);
        if (Override.Value is { } replaced && replaced.FormatId == formatId)
            return replaced.Cost;
        return formatId switch
        {
            "webp" => options is WebPEncoderOptions { Lossless: true }
                ? new(24, 4.5)
                : new(12, QualityBand((options as WebPEncoderOptions)?.Quality ?? 75)),
            "jpeg" => Jpeg(options as JpegEncoderOptions ?? new JpegEncoderOptions()),
            "png" => new(8, 4.5),
            "gif" => new(6, 1.5),
            "avif" => new(40, 4.0),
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

    private static EncoderCost Jpeg(JpegEncoderOptions options)
    {
        double encoded = QualityBand(options.Quality);
        return new(8, options.Subsampling == ChromaSubsampling.Y444 ? encoded * 1.5 : encoded);
    }

    private static double QualityBand(int quality) =>
        quality >= 90 ? 3.0
        : quality >= 75 ? 1.5
        : 1.0;
}
