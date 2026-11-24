using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using WicNative = Darkraise.Win32UI.Imaging.Wic;

namespace Darkraise.Win32UI.Imaging;

/// <summary>JPEG, TIFF and GIF through Windows Imaging Component.</summary>
public sealed class WindowsImageCodecs : IImageCodecBackend, IDisposable
{
    private static readonly HashSet<FileFormat> Decodes = [FileFormat.Jpeg, FileFormat.Tiff, FileFormat.Gif];
    private static readonly HashSet<FileFormat> Encodes = [FileFormat.Jpeg, FileFormat.Tiff];

    private readonly Lazy<WicFactory> _factory = new(() => new WicFactory(), LazyThreadSafetyMode.ExecutionAndPublication);
    private bool _disposed;

    private WicFactory Factory
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return _factory.Value;
        }
    }

    /// <inheritdoc />
    public IReadOnlySet<FileFormat> DecodeFormats => Decodes;

    /// <inheritdoc />
    public IReadOnlySet<FileFormat> EncodeFormats => Encodes;

    /// <inheritdoc />
    public SystemDecodeResult Decode(ReadOnlySpan<byte> file, FileFormat format, IRasterSink sink, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sink);
        if (!Decodes.Contains(format))
            throw new CodecUnavailableException($"Windows Imaging Component is not used to decode {format}.");
        var decoder = new WicDecoder(Factory);
        int frames = decoder.DecodeToSink(file, sink, ct, out byte[]? icc);
        return new SystemDecodeResult(frames, icc, ReadBlocks(decoder, file, format), ExtractCarrier(decoder, file, format));
    }

    /// <inheritdoc />
    public byte[] EncodeJpeg(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        int quality,
        ChromaSubsampling subsampling,
        MetadataCarry metadata
    ) =>
        new WicEncoder(Factory).EncodeJpeg(
            pixels,
            size,
            quality,
            subsampling,
            metadata.Carrier.Span,
            metadata.Policy,
            metadata.Stored
        );

    /// <inheritdoc />
    public byte[] EncodeTiff(
        ReadOnlySpan<byte> pixels,
        SizeI size,
        TileFormat format,
        TiffCompression compression,
        MetadataCarry metadata
    ) =>
        new WicEncoder(Factory).EncodeTiff(
            pixels,
            size,
            format,
            compression,
            metadata.Carrier.Span,
            metadata.Policy,
            metadata.Stored
        );

    // HEIC and AVIF share the HEIF container; WIC exposes no distinct AVIF GUID, so one HEIF-decoder probe
    // answers for both.
    /// <inheritdoc />
    public bool IsHeifDecoderInstalled()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        try
        {
            return TryCreateDecoder(Factory, WicNative.ContainerFormatHeif);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>Releases the imaging factory if any call created it; later calls throw <see cref="ObjectDisposedException"/>.</summary>
    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_factory.IsValueCreated)
            _factory.Value.Dispose();
    }

    // The source's EXIF and XMP as raw blocks, for the .dfp metadata entries. Best-effort: metadata must
    // never fail an open.
    private static MetadataBlocks ReadBlocks(WicDecoder decoder, ReadOnlySpan<byte> file, FileFormat format)
    {
        if (format is not (FileFormat.Jpeg or FileFormat.Tiff))
            return default;
        try
        {
            return decoder.ReadFrameMetadata(file, WicMetadataBlocks.Read);
        }
        catch (FileFormatException)
        {
            return default;
        }
    }

    // A 1x1 image in the source's own container whose only content is its metadata (FR-FILE-12). Only JPEG
    // and TIFF have a block grammar to lift from. The source is asked first because the carrier is never
    // byte-empty, so its size cannot say whether there was anything to carry.
    private ReadOnlyMemory<byte> ExtractCarrier(WicDecoder decoder, ReadOnlySpan<byte> file, FileFormat format)
    {
        Guid container = format switch
        {
            FileFormat.Jpeg => WicNative.ContainerFormatJpeg,
            FileFormat.Tiff => WicNative.ContainerFormatTiff,
            _ => Guid.Empty,
        };
        if (container == Guid.Empty)
            return default;
        try
        {
            if (!decoder.ReadFrameMetadata<bool>(file, WicMetadata.HasAnyBlocks))
                return default;
            return new WicEncoder(Factory).ExtractMetadataCarrier(file, container);
        }
        catch (FileFormatException)
        {
            return default;
        }
    }

    // CreateDecoder on a container GUID succeeds only when a decoder for that container is registered
    // (WINCODEC_ERR_COMPONENTNOTFOUND otherwise), so it is the dependency-free "is this codec installed?"
    // probe: no registry scraping, no stream.
    private static bool TryCreateDecoder(WicFactory factory, Guid container)
    {
        IWICBitmapDecoder? decoder = null;
        try
        {
            int hr = factory.Factory.CreateDecoder(container, 0, out decoder);
            return hr >= 0 && decoder is not null;
        }
        catch (COMException)
        {
            return false;
        }
        finally
        {
            if (decoder is not null)
                ((ComObject)(object)decoder).FinalRelease();
        }
    }
}
