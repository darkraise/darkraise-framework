// Origin: https://github.com/AOMediaCodec/libavif/blob/v1.4.2/src/reformat.c, src/alpha.c
// Version: libavif 1.4.2, ported to C#.
// Licence: BSD 2-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Codecs.Avif;

// A frame of the encoder's input turned into the planes the AV1 encoder codes, in the depth, layout and matrix
// AvifCodec.Settings chooses.
internal static class AvifColourInput
{
    internal static (Av1Picture Colour, Av1Plane? Alpha, Av1EncodeSettings Settings) ToPicture(
        PixelBuffer source,
        AvifEncoderOptions options,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        Av1EncodeSettings settings = AvifCodec.Settings(source.Format, options);
        int width = source.Width;
        int height = source.Height;
        (int subX, int subY) = settings.Layout switch
        {
            Av1ChromaLayout.Y420 => (1, 1),
            Av1ChromaLayout.Y422 => (1, 0),
            _ => (0, 0),
        };
        var conversion = new RgbToYuvSettings(settings.BitDepth, subX, subY, settings.MatrixCoefficients, settings.FullRange);
        var y = new Av1Plane(width, height, settings.BitDepth);
        if (settings.Layout == Av1ChromaLayout.Mono)
        {
            RgbToYuv.Convert(source, conversion, y.Samples, width, [], [], 0, cancellationToken);
            return (new Av1Picture(y, null, null, Av1ChromaLayout.Mono), null, settings);
        }

        int chromaWidth = (width + subX) >> subX;
        int chromaHeight = (height + subY) >> subY;
        var u = new Av1Plane(chromaWidth, chromaHeight, settings.BitDepth);
        var v = new Av1Plane(chromaWidth, chromaHeight, settings.BitDepth);
        RgbToYuv.Convert(source, conversion, y.Samples, width, u.Samples, v.Samples, chromaWidth, cancellationToken);
        Av1Plane? alpha = null;
        if (source.Format.AlphaMode != AlphaMode.None)
        {
            alpha = new Av1Plane(width, height, settings.BitDepth);
            RgbToYuv.ConvertAlpha(source, settings.BitDepth, alpha.Samples, width, cancellationToken);
        }

        return (new Av1Picture(y, u, v, settings.Layout), alpha, settings);
    }
}
