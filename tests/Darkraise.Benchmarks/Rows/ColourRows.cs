using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Benchmarks;

// benchmark.colour holds an Rgb8, a Cmyk8 and an Rgb16 4000x3000 image as PAM files and three ICC profiles: a matrix
// RGB profile (Adobe RGB), a CMYK table profile and an RGB table profile. Each row converts the image of its source
// format through the profile its options name ("matrix" or "table" of the image's colour space) to the built-in sRGB,
// once per pass, under the default options (relative colorimetric, black point compensation), against LittleCMS. The
// transform is built before the timing, as LittleCMS's is.
internal static class ColourRows
{
    public const string RgbMatrixId = "colour.rgb.matrix";
    public const string CmykTableId = "colour.cmyk.table";
    public const string RgbTable16Id = "colour.rgb.table16";

    public static RowResult Run(IReadOnlyList<byte[]> inputs, string options, int warmup, int passes) =>
        Run(inputs, options, warmup, passes, null);

    internal static RowResult Run(IReadOnlyList<byte[]> inputs, string options, int warmup, int passes, Action<PixelBuffer>? last)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var settings = RowOptions.Parse(options, "profile", "source", "target", "size");
        PixelFormat sourceFormat = PamInputs.Format(settings.String("source"));
        PixelFormat targetFormat = PamInputs.Format(settings.String("target"));
        string kind = settings.String("profile");
        if (kind is not ("matrix" or "table"))
            throw new BenchUsageException("option profile must be matrix or table: " + kind);
        SizeI size = settings.Size("size");

        using PixelBuffer source = PamInputs.Select(inputs, sourceFormat, size);
        ColorProfile profile = Profile(inputs, sourceFormat.ColorModel, matrix: kind == "matrix");
        ColorTransform transform = ColorTransform.Create(profile, sourceFormat, ColorProfile.SRgb, targetFormat);
        int pixels = size.Width * size.Height;
        int rowBytes = size.Width * targetFormat.BytesPerPixel(0);
        byte[] output = new byte[rowBytes * size.Height];
        double[] times = BenchProtocol.Time(warmup, passes, () => transform.Transform(source.GetPlane(0).Span, output, pixels));
        using (var result = PixelBuffer.Wrap(output, size.Width, size.Height, targetFormat, rowBytes))
            last?.Invoke(result);
        return new RowResult(times, Checksum.OfBytes(output), null);
    }

    // The one ICC input of the model's colour space that is (or is not) a matrix profile.
    private static ColorProfile Profile(IReadOnlyList<byte[]> inputs, ColorModel model, bool matrix)
    {
        ColorSpaceClass space = model switch
        {
            ColorModel.Rgb => ColorSpaceClass.Rgb,
            ColorModel.Cmyk => ColorSpaceClass.Cmyk,
            _ => throw new BenchUsageException("unsupported colour model " + model),
        };
        List<ColorProfile> found =
        [
            .. inputs
                .Where(input => input.Length >= 40 && input.AsSpan(36, 4).SequenceEqual("acsp"u8))
                .Select(input => ColorProfile.Parse(input))
                .Where(profile => profile.ColorSpace == space && profile.IsMatrixShaper == matrix),
        ];
        string name = (matrix ? "matrix " : "table ") + space;
        return found.Count switch
        {
            1 => found[0],
            0 => throw new InvalidDataException($"no {name} profile input"),
            _ => throw new InvalidDataException($"more than one {name} profile input"),
        };
    }
}
