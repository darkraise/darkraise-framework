using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Imaging;
using Darkraise.Imaging.Formats.Hardening;
using Darkraise.Imaging.Formats.Wic;
using WicNative = Darkraise.Imaging.Formats.Wic.Wic;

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

    // Fixed-prefix container signatures (wincodec containers + the .dfp ZIP local header). WebP is matched
    // separately because its identity is a FourCC at offset 8 inside the RIFF envelope, not a leading prefix.
    private static readonly (FileFormat Format, byte[] Magic, CodecSource Source)[] Signatures =
    [
        (FileFormat.Png, [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A], CodecSource.WicInbox),
        (FileFormat.Jpeg, [0xFF, 0xD8, 0xFF], CodecSource.WicInbox),
        (FileFormat.Gif, [0x47, 0x49, 0x46, 0x38], CodecSource.WicInbox), // "GIF8" (87a/89a)
        (FileFormat.Bmp, [0x42, 0x4D], CodecSource.WicInbox), // "BM"
        (FileFormat.Tiff, [0x49, 0x49, 0x2A, 0x00], CodecSource.WicInbox), // little-endian II*
        (FileFormat.Tiff, [0x4D, 0x4D, 0x00, 0x2A], CodecSource.WicInbox), // big-endian MM*
        (FileFormat.Psd, [0x38, 0x42, 0x50, 0x53], CodecSource.BuiltIn), // "8BPS"
        (FileFormat.Dfp, [0x50, 0x4B, 0x03, 0x04], CodecSource.BuiltIn), // ZIP local header
    ];

    private readonly ImmutableArray<IImageCodecPlugin> _plugins;

    public CodecRegistry()
        : this([]) { }

    public CodecRegistry(IEnumerable<IImageCodecPlugin> plugins)
    {
        ArgumentNullException.ThrowIfNull(plugins);
        var list = plugins.ToImmutableArray();
        var builtIn = BuildDescriptors();
        Validate(list, builtIn);
        _plugins = list;
        All = Compose(builtIn, list);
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
    // WebP lists the same rows in the same order as before.
    private static ImmutableArray<CodecDescriptor> Compose(
        ImmutableArray<CodecDescriptor> builtIn,
        ImmutableArray<IImageCodecPlugin> plugins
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
                p.AdvertisesEncode,
                CodecSource.BuiltIn,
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
                probe = await RefineTiffAsync(stream, path, header, ct).ConfigureAwait(false);
            }
        }
        return probe;
    }

    // Extensions whose bytes are TIFF but whose content is a camera's sensor data. The list is what
    // separates a raw from a genuine TIFF for every vendor except Adobe, whose DNG says so in its own
    // bytes and is recognised without it.
    private static readonly string[] RawExtensions =
    [
        ".arw",
        ".cr2",
        ".cr3",
        ".crw",
        ".dng",
        ".erf",
        ".nef",
        ".nrw",
        ".orf",
        ".pef",
        ".raf",
        ".raw",
        ".rw2",
        ".sr2",
        ".srf",
        ".srw",
        ".x3f",
    ];

    private const ushort TagMake = 0x010F;
    private const ushort TagDngVersion = 0xC612;

    // How far into the file IFD0's entries may sit before the probe stops looking. IFD0 is at the very
    // front of every raw this build targets; the bound exists so a hostile file cannot make the probe
    // read its way through gigabytes (NFR-10).
    private const int RawInspectionBytes = 64 * 1024;

    // ⚠ "Extension plus IFD inspection", and both halves are load-bearing. Magic alone cannot separate a
    // raw from a real TIFF, and extension alone would call a renamed TIFF a raw — so a file is camera raw
    // when it is a TIFF that either DECLARES itself a DNG (content alone) or carries a camera Make tag
    // AND wears a raw extension. A genuine TIFF from an editor has no Make tag and no raw extension, so
    // it fails both.
    private static async Task<ProbeResult> RefineTiffAsync(Stream stream, string path, byte[] header, CancellationToken ct)
    {
        bool bigEndian = header[0] == 0x4D;
        int length = (int)Math.Min(stream.Length, RawInspectionBytes);
        if (length < 8)
        {
            return new ProbeResult(FileFormat.Tiff, CodecSource.WicInbox, NeedsDevelop: false);
        }

        byte[] front = new byte[length];
        stream.Position = 0;
        int got = await stream.ReadAtLeastAsync(front, length, throwOnEndOfStream: false, ct).ConfigureAwait(false);

        var (hasMake, isDng) = ReadIfd0Markers(front.AsSpan(0, got), bigEndian);
        bool raw = isDng || (hasMake && RawExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase));
        return raw
            ? new ProbeResult(FileFormat.CameraRaw, CodecSource.BuiltIn, NeedsDevelop: true)
            : new ProbeResult(FileFormat.Tiff, CodecSource.WicInbox, NeedsDevelop: false);
    }

    // Walks IFD0's entry list for the two tags that decide it. Every read goes through the hardening
    // reader, and a declared entry count that runs past what was read simply stops the walk — a
    // truncated or hostile file must fall back to TIFF, never throw out of a probe.
    private static (bool HasMake, bool IsDng) ReadIfd0Markers(ReadOnlySpan<byte> front, bool bigEndian)
    {
        try
        {
            var reader = new SafeBinaryReader(front);
            reader.Skip(4); // magic
            long ifd0 = bigEndian ? reader.ReadU32BE() : ReadU32Le(ref reader);
            if (ifd0 < 8 || ifd0 + 2 > front.Length)
            {
                return (false, false);
            }

            var entries = new SafeBinaryReader(front[(int)ifd0..]);
            int count = bigEndian ? entries.ReadU16BE() : ReadU16Le(ref entries);
            bool hasMake = false;
            bool isDng = false;
            for (int i = 0; i < count; i++)
            {
                ushort tag = bigEndian ? entries.ReadU16BE() : ReadU16Le(ref entries);
                entries.Skip(10); // type, count, value/offset — only the tag identity matters here
                hasMake |= tag == TagMake;
                isDng |= tag == TagDngVersion;
            }
            return (hasMake, isDng);
        }
        catch (MalformedFileException)
        {
            return (false, false); // ran off the end of what was read: treat as an ordinary TIFF
        }
    }

    private static uint ReadU32Le(ref SafeBinaryReader reader)
    {
        var b = reader.ReadBytes(4);
        return (uint)(b[0] | (b[1] << 8) | (b[2] << 16) | (b[3] << 24));
    }

    private static ushort ReadU16Le(ref SafeBinaryReader reader)
    {
        var b = reader.ReadBytes(2);
        return (ushort)(b[0] | (b[1] << 8));
    }

    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Part of the CodecRegistry instance API (callers write Documents.Codecs.QueryStoreCodecs)."
    )]
    public IReadOnlyList<StoreCodecStatus> QueryStoreCodecs()
    {
        // HEIC (.heic) and AVIF (.avif) both live in the HEIF container; WIC exposes no distinct AVIF
        // container GUID, so a single HEIF-decoder probe tells us whether the container path is present.
        // The AV1-vs-HEVC distinction is which Store extension is installed — reported via Requirement.
        bool heif = HeifDecoderInstalled();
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
            return new ProbeResult(FileFormat.WebP, CodecSource.BuiltIn, NeedsDevelop: false);
        foreach (var plugin in _plugins)
        {
            if (plugin.Format != FileFormat.Plugin)
                continue;
            if (ProbeOrFail(plugin, header, extension))
                return new ProbeResult(FileFormat.Plugin, CodecSource.BuiltIn, NeedsDevelop: false, plugin.FormatId);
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

    private static bool HeifDecoderInstalled()
    {
        WicFactory? factory = null;
        try
        {
            factory = new WicFactory();
            return TryCreateDecoder(factory, WicNative.ContainerFormatHeif);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException)
        {
            return false; // no WIC / COM unavailable => report not installed, never throw from a query
        }
        finally
        {
            factory?.Dispose();
        }
    }

    // CreateDecoder on a container GUID succeeds only when a decoder for that container is registered
    // (WINCODEC_ERR_COMPONENTNOTFOUND otherwise), so it is the dependency-free "is this codec installed?"
    // probe — no registry scraping, no stream.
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

    private static ImmutableArray<CodecDescriptor> BuildDescriptors() =>
        [
            new(FileFormat.Dfp, [".dfp"], true, true, CodecSource.BuiltIn),
            new(FileFormat.Jpeg, [".jpg", ".jpeg"], true, true, CodecSource.WicInbox),
            new(FileFormat.Png, [".png"], true, true, CodecSource.WicInbox),
            new(FileFormat.Tiff, [".tif", ".tiff"], true, true, CodecSource.WicInbox),
            new(FileFormat.Bmp, [".bmp"], true, true, CodecSource.WicInbox),
            new(FileFormat.Gif, [".gif"], true, false, CodecSource.WicInbox), // animated GIF write is Stage 9
            // Decode only — nothing in this build writes a PSD. Advertising the extension claims every
            // .psd, including the colour modes the decoder refuses; a named refusal a user can act on
            // beats a drop the shell silently ignores.
            new(FileFormat.Psd, [".psd"], true, false, CodecSource.BuiltIn),
        ];
}
