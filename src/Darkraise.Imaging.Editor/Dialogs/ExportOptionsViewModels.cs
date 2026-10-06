using System.Collections.Immutable;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Formats.Wic;

namespace Darkraise.Imaging.Editor.Dialogs;

public interface IExportOptionsPane
{
    FormatOptions ToFormatOptions();
}

public sealed class JpegOptionsViewModel : ObservableObject, IExportOptionsPane
{
    private int _quality = 90;
    private ChromaSubsampling _subsampling = ChromaSubsampling.Y420;

    // WicEncoder maps 1-100 linearly onto 0.01-1.0 (Formats/Wic/WicEncoder.cs); 0 is out of range.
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

// The option record exists so presets and this dialog round-trip a WebP choice; ExportService.Encode throws
// CodecUnavailableException for it until Stage 7 (Formats/Export/ExportService.cs:149-151).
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

public sealed record ExportFormatOption(
    FileFormat Format,
    string Label,
    string Extension,
    bool IsSupported,
    string? UnsupportedNote
);

public static class ExportFormats
{
    public static ImmutableArray<ExportFormatOption> All { get; } =
    [
        new(FileFormat.Jpeg, "JPEG", ".jpg", true, null),
        new(FileFormat.Png, "PNG", ".png", true, null),
        new(FileFormat.Tiff, "TIFF", ".tif", true, null),
        new(
            FileFormat.WebP,
            "WebP",
            ".webp",
            false,
            "WebP export is not implemented until Stage 7."
        ),
    ];
}
