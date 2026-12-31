using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Editor.Dialogs;

public interface IExportOptionsPane
{
    FormatOptions ToFormatOptions();
}

public sealed class JpegOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private int _quality = 90;
    private ChromaSubsampling _subsampling = ChromaSubsampling.Y420;

    // The JPEG encoder maps 1-100 linearly onto 0.01-1.0; 0 is out of range.
    public int Quality
    {
        get => _quality;
        set => Set(ref _quality, Math.Clamp(value, 1, 100));
    }

    public ChromaSubsampling Subsampling
    {
        get => _subsampling;
        set => Set(ref _subsampling, value);
    }

    public FormatOptions ToFormatOptions() => new JpegOptions(Quality, Subsampling);
}

public sealed class PngOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;
    private bool _alpha = true;

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public bool Alpha
    {
        get => _alpha;
        set => Set(ref _alpha, value);
    }

    public FormatOptions ToFormatOptions() => new PngOptions(Depth, Alpha);
}

public sealed class TiffOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private TiffCompression _compression = TiffCompression.Lzw;
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;

    public TiffCompression Compression
    {
        get => _compression;
        set => Set(ref _compression, value);
    }

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public FormatOptions ToFormatOptions() => new TiffOptions(Compression, Depth);
}

// ExportService encodes WebP through the codec of the host's EngineOptions.Codecs that encodes webp, the default
// registry's WebPCodec unless the host replaces it; without one the WebP row is listed unsupported and an export throws
// CodecUnavailableException.
public sealed class WebPOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _lossless;
    private int _quality = 80;

    public bool Lossless
    {
        get => _lossless;
        set => Set(ref _lossless, value);
    }

    public int Quality
    {
        get => _quality;
        set => Set(ref _quality, Math.Clamp(value, 1, 100));
    }

    public FormatOptions ToFormatOptions() => new WebPOptions(Lossless, Quality);
}

public sealed class GifOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _dither;

    public bool Dither
    {
        get => _dither;
        set => Set(ref _dither, value);
    }

    public FormatOptions ToFormatOptions() => new GifOptions(Dither);
}

public sealed class BmpOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _alpha = true;

    public bool Alpha
    {
        get => _alpha;
        set => Set(ref _alpha, value);
    }

    public FormatOptions ToFormatOptions() => new BmpOptions(Alpha);
}

public sealed class TgaOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _alpha = true;
    private bool _rle = true;

    public bool Alpha
    {
        get => _alpha;
        set => Set(ref _alpha, value);
    }

    public bool Rle
    {
        get => _rle;
        set => Set(ref _rle, value);
    }

    public FormatOptions ToFormatOptions() => new TgaOptions(Alpha, Rle);
}

public sealed class PnmOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;
    private bool _alpha = true;

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public bool Alpha
    {
        get => _alpha;
        set => Set(ref _alpha, value);
    }

    public FormatOptions ToFormatOptions() => new PnmOptions(Depth, Alpha);
}

public sealed class QoiOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _alpha = true;

    public bool Alpha
    {
        get => _alpha;
        set => Set(ref _alpha, value);
    }

    public FormatOptions ToFormatOptions() => new QoiOptions(Alpha);
}

public sealed class IcoOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private IcoSizes _sizes = IcoSizes.S16 | IcoSizes.S24 | IcoSizes.S32 | IcoSizes.S48 | IcoSizes.S256;

    public IcoSizes Sizes
    {
        get => _sizes;
        set => Set(ref _sizes, value);
    }

    public FormatOptions ToFormatOptions() => new IcoOptions(Sizes);
}

// Bpc16 is written with 10 bits a channel, by AVIF as by HEIC.
public sealed class AvifOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _lossless;
    private int _quality = 60;
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;

    public bool Lossless
    {
        get => _lossless;
        set => Set(ref _lossless, value);
    }

    public int Quality
    {
        get => _quality;
        set => Set(ref _quality, Math.Clamp(value, 0, 100));
    }

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public FormatOptions ToFormatOptions() => new AvifOptions(Lossless, Quality, Depth);
}

public sealed class HeicOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private int _quality = 50;
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;

    public int Quality
    {
        get => _quality;
        set => Set(ref _quality, Math.Clamp(value, 0, 100));
    }

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public FormatOptions ToFormatOptions() => new HeicOptions(Quality, Depth);
}

public sealed class JpegXlOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _lossless;
    private double _distance = 1;
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;

    public bool Lossless
    {
        get => _lossless;
        set => Set(ref _lossless, value);
    }

    public double Distance
    {
        get => _distance;
        set => Set(ref _distance, double.IsNaN(value) ? 1 : Math.Clamp(value, 0.1, 19.9));
    }

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public FormatOptions ToFormatOptions() => new JpegXlOptions(Lossless, Distance, Depth);
}

public sealed class Jpeg2000OptionsViewModel : ObservableObject, IExportOptionsPane
{
    private bool _lossless;
    private double _ratio = 10;
    private PixelDepthOption _depth = PixelDepthOption.Bpc8;

    public bool Lossless
    {
        get => _lossless;
        set => Set(ref _lossless, value);
    }

    public double Ratio
    {
        get => _ratio;
        set => Set(ref _ratio, double.IsNaN(value) ? 10 : Math.Clamp(value, 1, 1000));
    }

    public PixelDepthOption Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public FormatOptions ToFormatOptions() => new Jpeg2000Options(Lossless, Ratio, Depth);
}

public sealed record ExportFormatOption(
    string FormatId,
    string Label,
    string Extension,
    bool IsSupported,
    string? UnsupportedNote
);

public static class ExportFormats
{
    private static readonly (string Id, string Label, string Extension)[] Rows =
    [
        ("jpeg", "JPEG", ".jpg"),
        ("png", "PNG", ".png"),
        ("tiff", "TIFF", ".tif"),
        ("gif", "GIF", ".gif"),
        ("webp", "WebP", ".webp"),
        ("avif", "AVIF", ".avif"),
        ("heic", "HEIC", ".heic"),
        ("jxl", "JPEG XL", ".jxl"),
        ("jpeg2000", "JPEG 2000", ".jp2"),
        ("bmp", "BMP", ".bmp"),
        ("tga", "TGA", ".tga"),
        ("ico", "ICO", ".ico"),
        ("pnm", "PNM", ".pnm"),
        ("qoi", "QOI", ".qoi"),
    ];

    // Every row is always listed; one no codec in the registry encodes is offered disabled with the note naming
    // what it needs.
    public static ImmutableArray<ExportFormatOption> For(
        global::Darkraise.Imaging.Codecs.CodecRegistry registry,
        string? webPUnavailableNote = null
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        return
        [
            .. Rows.Select(row =>
            {
                bool supported = registry.Find(row.Id, global::Darkraise.Imaging.Codecs.CodecCapabilities.Encode) is not null;
                string? note =
                    supported ? null
                    : row.Id == "webp" ? webPUnavailableNote ?? ExportService.NoWebPEncoderNote
                    : $"{row.Label} export needs a codec that encodes {row.Id} (EngineOptions.Codecs).";
                return new ExportFormatOption(row.Id, row.Label, row.Extension, supported, note);
            }),
        ];
    }
}
