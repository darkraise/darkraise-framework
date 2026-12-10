using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.IO;

namespace Darkraise.Assets;

/// <summary>What a batch export did.</summary>
public sealed record ImageBatchResult
{
    /// <summary>How many files were written.</summary>
    public int Written { get; init; }

    /// <summary>The images that were not written, each with the reason.</summary>
    public IReadOnlyList<(string Path, string Reason)> Skipped { get; init; } = [];

    /// <summary>Whether the batch stopped before its end because it was cancelled.</summary>
    public bool Cancelled { get; init; }
}

/// <summary>
/// Writes images as PNG files. The source is decoded again at its own depth: the file keeps straight alpha, and a
/// source of more than 8 bits a sample is written at 16. A file is written beside its target and moved into place, so
/// a failure leaves no partial file and an existing file is replaced only by a complete one. An SVG file is drawn by
/// the rasteriser passed, at its intrinsic size up to <see cref="SvgMaxSide"/>; without one it fails as unreadable.
/// </summary>
public static class ImageExport
{
    /// <summary>The longest side an SVG file is drawn at for export: 4,096 pixels.</summary>
    public const int SvgMaxSide = 4_096;

    /// <summary>Writes frame <paramref name="frame"/> of the image at <paramref name="sourcePath"/> to <paramref name="targetPath"/>.</summary>
    public static void WritePng(
        CodecRegistry codecs,
        string sourcePath,
        int frame,
        string targetPath,
        ISvgRasterizer? svgRasterizer = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(targetPath);
        using PixelBuffer image = Decode(codecs, sourcePath, frame, svgRasterizer, cancellationToken);
        Write(codecs, image, targetPath, cancellationToken);
    }

    /// <summary>Writes each of <paramref name="cuts"/> of frame <paramref name="frame"/> to the target at the same place.</summary>
    /// <exception cref="ArgumentException">The cuts and the targets differ in number, or a cut is not inside the image.</exception>
    public static void WriteSlices(
        CodecRegistry codecs,
        string sourcePath,
        int frame,
        IReadOnlyList<RectI> cuts,
        IReadOnlyList<string> targetPaths,
        ISvgRasterizer? svgRasterizer = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(cuts);
        ArgumentNullException.ThrowIfNull(targetPaths);
        if (cuts.Count != targetPaths.Count)
            throw new ArgumentException("Each cut needs one target.", nameof(targetPaths));

        using PixelBuffer image = Decode(codecs, sourcePath, frame, svgRasterizer, cancellationToken);
        int pixelBytes = image.Format.SampleType == SampleType.UInt8 ? 4 : 8;
        int stride = image.GetStride(0);
        for (int i = 0; i < cuts.Count; i++)
        {
            RectI cut = cuts[i];
            if (
                cut.X < 0
                || cut.Y < 0
                || cut.Width < 1
                || cut.Height < 1
                || cut.X + cut.Width > image.Width
                || cut.Y + cut.Height > image.Height
            )
                throw new ArgumentException($"The cut {cut} is not inside the {image.Width}x{image.Height} image.", nameof(cuts));

            Memory<byte> start = image.GetPlane(0)[((cut.Y * stride) + (cut.X * pixelBytes))..];
            using PixelBuffer slice = PixelBuffer.Wrap(start, cut.Width, cut.Height, image.Format, stride);
            Write(codecs, slice, targetPaths[i], cancellationToken);
        }
    }

    /// <summary>
    /// Where a batch writes each entry: its path below the project under <paramref name="outputFolder"/>, as
    /// <c>name.png</c>, or as <c>name.ext.png</c> when another entry of the folder has the same name.
    /// </summary>
    public static IReadOnlyList<string> BatchTargets(IReadOnlyList<AssetEntry> entries, string outputFolder)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(outputFolder);
        var named = entries.Select(entry => (Entry: entry, Short: ShortTarget(entry.RelativePath))).ToList();
        var counts = named
            .GroupBy(item => item.Short, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Count(), StringComparer.OrdinalIgnoreCase);
        return
        [
            .. named.Select(item =>
                Path.Combine([
                    outputFolder,
                    .. (counts[item.Short] > 1 ? item.Entry.RelativePath + ".png" : item.Short).Split('/'),
                ])
            ),
        ];
    }

    /// <summary>
    /// Writes the first frame of each entry to its place among <see cref="BatchTargets"/>, one after another off the
    /// caller's thread. An image that cannot be decoded or written is skipped with its reason. Cancellation is seen
    /// between files; <paramref name="progress"/> hears how many entries are done after each.
    /// </summary>
    public static Task<ImageBatchResult> ExportBatchAsync(
        CodecRegistry codecs,
        IReadOnlyList<AssetEntry> entries,
        string outputFolder,
        IProgress<int>? progress = null,
        ISvgRasterizer? svgRasterizer = null,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(codecs);
        IReadOnlyList<string> targets = BatchTargets(entries, outputFolder);
        return Task.Run(
            () =>
            {
                int written = 0;
                var skipped = new List<(string, string)>();
                for (int i = 0; i < entries.Count; i++)
                {
                    if (cancellationToken.IsCancellationRequested)
                        return new ImageBatchResult
                        {
                            Written = written,
                            Skipped = skipped,
                            Cancelled = true,
                        };

                    try
                    {
                        WritePng(codecs, entries[i].Path, 0, targets[i], svgRasterizer);
                        written++;
                    }
                    catch (Exception exception) when (IsImageFailure(exception))
                    {
                        skipped.Add((entries[i].Path, exception.Message));
                    }

                    progress?.Report(i + 1);
                }

                return new ImageBatchResult
                {
                    Written = written,
                    Skipped = skipped,
                    Cancelled = false,
                };
            },
            CancellationToken.None
        );
    }

    /// <summary>Whether <paramref name="exception"/> is a failure of one image (its file, its format, its size) rather than a fault.</summary>
    public static bool IsImageFailure(Exception exception) =>
        exception
            is ImagingException
                or IOException
                or UnauthorizedAccessException
                or ArgumentOutOfRangeException
                or OutOfMemoryException;

    private static string ShortTarget(string relativePath)
    {
        int slash = relativePath.LastIndexOf('/');
        string folder = slash < 0 ? "" : relativePath[..(slash + 1)];
        return folder + Path.GetFileNameWithoutExtension(relativePath[(slash + 1)..]) + ".png";
    }

    private static PixelBuffer Decode(
        CodecRegistry codecs,
        string sourcePath,
        int frame,
        ISvgRasterizer? svgRasterizer,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(codecs);
        ArgumentNullException.ThrowIfNull(sourcePath);
        if (SvgDocument.IsSvgPath(sourcePath))
            return DrawSvg(sourcePath, frame, svgRasterizer, cancellationToken);

        DecodeLimits limits = ImagePreviewProvider.DefaultLimits;
        string extension = Path.GetExtension(sourcePath);
        using IByteSource source = ByteSource.FromFile(sourcePath);
        ImageInfo info = codecs.Identify(source, limits, extension, cancellationToken);
        PixelFormat target = info.BitsPerSample > 8 ? PixelFormat.Rgba16 : PixelFormat.Rgba8;
        return codecs.DecodeToBuffer(source, frame, limits, target, extension, cancellationToken);
    }

    private static PixelBuffer DrawSvg(
        string sourcePath,
        int frame,
        ISvgRasterizer? svgRasterizer,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNotEqual(frame, 0);
        if (svgRasterizer is null)
            throw new FileFormatException(SvgPreviewProvider.NoRasterizerMessage);

        byte[] document = SvgPreviewProvider.ReadDocument(sourcePath);
        SvgDocumentInfo info = SvgDocument.Read(document, cancellationToken);
        using PixelBuffer drawn = svgRasterizer.Rasterize(
            document,
            info,
            SvgRasterRequest.Whole(info, SvgMaxSide),
            cancellationToken
        );
        PixelBuffer straight = PixelBuffer.Allocate(drawn.Width, drawn.Height, PixelFormat.Rgba8);
        PixelConverter.ConvertRows(
            drawn.Format,
            drawn.GetPlane(0).Span,
            drawn.GetStride(0),
            PixelFormat.Rgba8,
            straight.GetPlane(0).Span,
            straight.GetStride(0),
            drawn.Width,
            drawn.Height
        );
        return straight;
    }

    internal static void Write(CodecRegistry codecs, PixelBuffer image, string targetPath, CancellationToken cancellationToken)
    {
        string? folder = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        if (folder is not null)
            Directory.CreateDirectory(folder);

        string partial = targetPath + ".partial";
        try
        {
            using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
                codecs.Encode("png", [new EncodeFrame(image)], output, new EncoderOptions(), cancellationToken);
            File.Move(partial, targetPath, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }
}
