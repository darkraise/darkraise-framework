using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats;

// PluginId is the plug-in's FormatId on a FileFormat.Plugin row and null everywhere else, so two
// plug-in formats list apart (modder-adoption spec §3.1).
public sealed record CodecDescriptor(
    FileFormat Format,
    ImmutableArray<string> Extensions,
    bool CanDecode,
    bool CanEncode,
    CodecSource Source,
    string? PluginId = null
);

// PluginId names the plug-in whose Probe matched when Format is FileFormat.Plugin, and is null otherwise.
public sealed record ProbeResult(FileFormat Format, CodecSource Source, bool NeedsDevelop, string? PluginId = null);

public sealed record StoreCodecStatus(FileFormat Format, bool Installed, string StoreProductId, string? Requirement);

// The probe funnel and capability catalogue (doc 10 §Probe funnel / §Codec registry). Open/import decides
// the format by sniffing the leading bytes — the extension is only a hint, content governs (FR-FILE-03).
// QueryStoreCodecs reports the optional Store-delivered WIC decoders (HEIC/AVIF/JXL) so the app can offer
// an install prompt; there is no encode surface for them in v1 (FR-FILE-05).
public sealed class CodecRegistry
{
    private const int HeaderBytes = 16;

    // Fixed-prefix signatures: the built-in PNG, BMP and PSD codecs, WIC's JPEG, GIF and TIFF, and the .dfp ZIP local
    // header. WebP is matched separately because its identity is a FourCC at offset 8 inside the RIFF envelope, not a
    // leading prefix.
    private static readonly (FileFormat Format, byte[] Magic, CodecSource Source)[] Signatures =
    [
        (FileFormat.Png, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], CodecSource.BuiltIn),
        (FileFormat.Jpeg, [0xFF, 0xD8, 0xFF], CodecSource.WicInbox),
        (FileFormat.Gif, [0x47, 0x49, 0x46, 0x38], CodecSource.WicInbox), // "GIF8" (87a/89a)
        (FileFormat.Bmp, [0x42, 0x4D], CodecSource.BuiltIn), // "BM"
        (FileFormat.Tiff, [0x49, 0x49, 0x2A, 0x00], CodecSource.WicInbox), // little-endian II*
        (FileFormat.Tiff, [0x4D, 0x4D, 0x00, 0x2A], CodecSource.WicInbox), // big-endian MM*
        (FileFormat.Psd, [0x38, 0x42, 0x50, 0x53], CodecSource.BuiltIn), // "8BPS"
        (FileFormat.Dfp, [0x50, 0x4B, 0x03, 0x04], CodecSource.BuiltIn), // ZIP local header
    ];

    private readonly ImmutableArray<IImageCodecPlugin> _plugins;
    private readonly IImageCodecBackend? _systemCodecs;

    public CodecRegistry()
        : this([]) { }

    public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins)
        : this(plugins, null) { }

    public CodecRegistry(
        IEnumerable<IImageCodecPlugin> plugins,
        IImageCodecBackend? systemCodecs,
        bool webPEncoderAvailable = false
    )
    {
        ArgumentNullException.ThrowIfNull(plugins);
        var list = plugins.ToImmutableArray();
        var builtIn = BuildDescriptors(systemCodecs);
        Validate(list, builtIn);
        _plugins = list;
        _systemCodecs = systemCodecs;
        All = Compose(builtIn, list, webPEncoderAvailable);
    }

    // Static, so a rejected plug-in list is refused before any runtime resource exists.
    internal static void Validate(IReadOnlyList<IImageCodecPlugin> plugins) => Validate(plugins, BuildDescriptors());

    private static void Validate(IReadOnlyList<IImageCodecPlugin> plugins, ImmutableArray<CodecDescriptor> builtIn)
    {
        foreach (var plugin in plugins)
        {
            if (builtIn.Any(d => d.Format == plugin.Format))
                throw new ArgumentException(
                    $"{plugin.Format} is decoded by a built-in codec; a plug-in cannot replace it.",
                    nameof(plugins)
                );
            if (plugin.Format != FileFormat.Plugin && plugins.Count(p => p.Format == plugin.Format) > 1)
                throw new ArgumentException($"Two plug-ins claim {plugin.Format}.", nameof(plugins));

            string id = plugin.FormatId;
            if (plugin.Format == FileFormat.Plugin)
            {
                if (string.IsNullOrWhiteSpace(id))
                    throw new ArgumentException("A plug-in for FileFormat.Plugin must declare a FormatId.", nameof(plugins));
                if (Enum.GetNames<FileFormat>().Any(name => string.Equals(name, id, StringComparison.OrdinalIgnoreCase)))
                    throw new ArgumentException($"FormatId '{id}' names a format the engine already knows.", nameof(plugins));
            }
            if (plugins.Count(p => string.Equals(p.FormatId, id, StringComparison.Ordinal)) > 1)
                throw new ArgumentException($"Two plug-ins claim the FormatId '{id}'.", nameof(plugins));
        }
    }

    public IReadOnlyList<CodecDescriptor> All { get; }

    // A plug-in format is looked up by the id the probe named; a named format by its FileFormat, as before.
    internal IImageCodecPlugin? PluginFor(FileFormat format, string? pluginId = null)
    {
        foreach (var plugin in _plugins)
        {
            if (plugin.Format != format)
                continue;
            if (format != FileFormat.Plugin || string.Equals(plugin.FormatId, pluginId, StringComparison.Ordinal))
                return plugin;
        }
        return null;
    }

    // Plug-in rows sit before PSD, where WebP sat while it was built in, so a build that registers
    // WebP lists the same rows in the same order as before. A WebP plug-in only decodes: WebP encoding is
    // the export service's, through the host's WebP encoder, so that alone decides the row's encode flag.
    private static ImmutableArray<CodecDescriptor> Compose(
        ImmutableArray<CodecDescriptor> builtIn,
        ImmutableArray<IImageCodecPlugin> plugins,
        bool webPEncoderAvailable
    )
    {
        var rows = builtIn.ToBuilder();
        int psd = 0;
        while (rows[psd].Format != FileFormat.Psd)
            psd++;
        rows.InsertRange(
            psd,
            plugins.Select(p => new CodecDescriptor(
                p.Format,
                p.Extensions,
                true,
                p.Format == FileFormat.WebP ? webPEncoderAvailable : p.AdvertisesEncode,
                CodecSource.Plugin,
                p.Format == FileFormat.Plugin ? p.FormatId : null
            ))
        );
        return rows.ToImmutable();
    }

    public async Task<ProbeResult> ProbeAsync(string path, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(path);
        byte[] header = new byte[HeaderBytes];
        int read;
        ProbeResult probe;
        await using (
            var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, HeaderBytes, useAsync: true)
        )
        {
            read = await stream.ReadAtLeastAsync(header, HeaderBytes, throwOnEndOfStream: false, ct).ConfigureAwait(false);
            probe = Sniff(header.AsSpan(0, read), Path.GetExtension(path).ToLowerInvariant());

            // Camera raw is the one format the leading bytes CANNOT identify: CR2, NEF, ARW and DNG all
            // open with TIFF magic, so the signature table above matches every one of them as TIFF. The
            // tie is broken by looking further into the file, which needs the stream — hence here rather
            // than in Sniff, which stays a pure function of the fixed-size header (doc 10 §Probe funnel).
            if (probe.Format == FileFormat.Tiff)
            {
                stream.Position = 0; // the wrapped source reads from the position it is given
                using IByteSource source = ByteSource.FromStream(stream, maxBufferedBytes: long.MaxValue);
                if (DocumentFormatSniffer.Sniff(source, Path.GetExtension(path)) == DocumentKind.CameraRaw)
                    probe = new ProbeResult(FileFormat.CameraRaw, CodecSource.BuiltIn, NeedsDevelop: true);
            }
        }
        return probe;
    }

    public IReadOnlyList<StoreCodecStatus> QueryStoreCodecs()
    {
        // HEIC (.heic) and AVIF (.avif) both live in the HEIF container; WIC exposes no distinct AVIF
        // container GUID, so a single HEIF-decoder probe tells us whether the container path is present.
        // The AV1-vs-HEVC distinction is which Store extension is installed — reported via Requirement.
        bool heif = _systemCodecs?.IsHeifDecoderInstalled() ?? false;
        return
        [
            new StoreCodecStatus(FileFormat.Heic, heif, "9NMZLZ57R3T7", heif ? null : "HEVC Video Extensions"),
            new StoreCodecStatus(FileFormat.Avif, heif, "9MVZQVXJBQ9V", heif ? null : "AV1 Video Extension"),
            new StoreCodecStatus(FileFormat.JpegXl, false, "", "No in-box JPEG XL decoder"),
        ];
    }

    // The built-in table and the WebP check decide first, exactly as before, so a WebP file with no
    // plug-in still fails later with CodecUnavailableException; only a header nothing knows reaches the
    // plug-in formats, in registration order (modder-adoption spec §3.1).
    private ProbeResult Sniff(ReadOnlySpan<byte> header, string extension)
    {
        foreach (var (format, magic, source) in Signatures)
            if (StartsWith(header, magic))
                return new ProbeResult(format, source, NeedsDevelop: false);
        if (IsRiffWebp(header))
            return new ProbeResult(FileFormat.WebP, CodecSource.Plugin, NeedsDevelop: false);
        foreach (var plugin in _plugins)
        {
            if (plugin.Format != FileFormat.Plugin)
                continue;
            if (ProbeOrFail(plugin, header, extension))
                return new ProbeResult(FileFormat.Plugin, CodecSource.Plugin, NeedsDevelop: false, plugin.FormatId);
        }
        throw new UnsupportedFormatException("The file matches no known image signature (content, not extension, governs).");
    }

    // A plug-in is host code: its bug must reach every host as a failed open (a FileFormatException, which
    // every host already reports), not as an exception type a host's open path never expected.
    private static bool ProbeOrFail(IImageCodecPlugin plugin, ReadOnlySpan<byte> header, string extension)
    {
        try
        {
            return plugin.Probe(header, extension);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or FileFormatException))
        {
            throw new FileFormatException($"The '{plugin.FormatId}' plug-in failed while probing the file.", ex);
        }
    }

    // Bounds-checked leading-byte compare through the hardening reader (NFR-10): a file shorter than the
    // signature simply fails the match rather than overrunning.
    private static bool StartsWith(ReadOnlySpan<byte> header, ReadOnlySpan<byte> magic)
    {
        if (header.Length < magic.Length)
            return false;
        var reader = new SafeBinaryReader(header);
        return reader.ReadBytes(magic.Length).SequenceEqual(magic);
    }

    // RIFF envelope with a WEBP FourCC at offset 8 — the four RIFF-size bytes between are skipped through
    // the hardened reader so the offset-8 read is bounds-checked.
    private static bool IsRiffWebp(ReadOnlySpan<byte> header)
    {
        if (header.Length < 12)
            return false;
        var reader = new SafeBinaryReader(header);
        bool riff = reader.ReadBytes(4).SequenceEqual("RIFF"u8);
        reader.Skip(4); // RIFF chunk size — not part of the identity
        return riff && reader.ReadBytes(4).SequenceEqual("WEBP"u8);
    }

    private static ImmutableArray<CodecDescriptor> BuildDescriptors(IImageCodecBackend? systemCodecs = null) =>
        [
            new(FileFormat.Dfp, [".dfp"], true, true, CodecSource.BuiltIn),
            SystemRow(FileFormat.Jpeg, [".jpg", ".jpeg"], systemCodecs),
            new(FileFormat.Png, [".png"], true, true, CodecSource.BuiltIn),
            SystemRow(FileFormat.Tiff, [".tif", ".tiff"], systemCodecs),
            new(FileFormat.Bmp, [".bmp"], true, false, CodecSource.BuiltIn), // decode only: nothing in the engine writes a BMP
            // Decode through the system codecs; encode always, through the engine's own GIF writer.
            new(
                FileFormat.Gif,
                [".gif"],
                systemCodecs?.DecodeFormats.Contains(FileFormat.Gif) ?? false,
                true,
                CodecSource.WicInbox
            ),
            // Decode only — PsdWriter writes layered PSDs for exports that call it directly, but it is
            // not wired to this registry, so the row advertises no encode. Advertising the extension
            // claims every .psd, including the colour modes the decoder refuses; a named refusal a user
            // can act on beats a drop the shell silently ignores.
            new(FileFormat.Psd, [".psd"], true, false, CodecSource.BuiltIn),
        ];

    // JPEG and TIFF decode and encode only through the host's system codec backend, so a host without one
    // lists them as neither. The probe still recognises their bytes, so opening one is refused by name.
    private static CodecDescriptor SystemRow(
        FileFormat format,
        ImmutableArray<string> extensions,
        IImageCodecBackend? systemCodecs
    ) =>
        new(
            format,
            extensions,
            systemCodecs?.DecodeFormats.Contains(format) ?? false,
            systemCodecs?.EncodeFormats.Contains(format) ?? false,
            CodecSource.WicInbox
        );
}
