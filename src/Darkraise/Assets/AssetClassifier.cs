using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Assets;

// Names a file's kind from its content where the content has a signature, and from its extension otherwise.
internal sealed class AssetClassifier
{
    private const int HeaderLength = 64;

    private static readonly (string Extension, AssetKind Kind)[] KnownExtensions =
    [
        (".dds", AssetKind.Image),
        (".svg", AssetKind.Image),
        (".gltf", AssetKind.Model),
        (".glb", AssetKind.Model),
        (".obj", AssetKind.Model),
        (".fbx", AssetKind.Model),
        (".wav", AssetKind.Audio),
        (".ogg", AssetKind.Audio),
        (".mp3", AssetKind.Audio),
    ];

    // These have no signature, and their extensions are shared with binary files: a compiled object file is .obj too.
    private static readonly HashSet<string>.AlternateLookup<ReadOnlySpan<char>> TextFormats = new HashSet<string>(
        [".obj", ".gltf", ".svg"],
        StringComparer.OrdinalIgnoreCase
    ).GetAlternateLookup<ReadOnlySpan<char>>();

    private readonly CodecRegistry _codecs;
    private readonly Func<string, IByteSource> _open;
    private readonly Dictionary<string, AssetKind>.AlternateLookup<ReadOnlySpan<char>> _byExtension;

    public AssetClassifier(CodecRegistry codecs, Func<string, IByteSource> open)
    {
        _codecs = codecs;
        _open = open;
        var byExtension = new Dictionary<string, AssetKind>(StringComparer.OrdinalIgnoreCase);
        foreach (IImageCodec codec in codecs.Codecs)
        foreach (string extension in codec.Format.Extensions)
            byExtension[extension] = AssetKind.Image;
        // Three of a camera raw's extensions are other programs' too.
        foreach (string extension in RawSniffer.Extensions.Except([".fff", ".ori", ".raw"]))
            byExtension[extension] = AssetKind.Image;
        foreach ((string extension, AssetKind kind) in KnownExtensions)
            byExtension[extension] = kind;
        _byExtension = byExtension.GetAlternateLookup<ReadOnlySpan<char>>();
    }

    /// <summary>
    /// The kind of the file at <paramref name="path"/> and, for an image a codec or the raw decoder reads, its size in pixels.
    /// </summary>
    /// <remarks>A file that cannot be opened or read is classified by its extension.</remarks>
    public (AssetKind Kind, int Width, int Height) Classify(string path, long length, CancellationToken cancellationToken)
    {
        string extension = Path.GetExtension(path);
        AssetKind byExtension = _byExtension.TryGetValue(extension, out AssetKind known) ? known : AssetKind.Other;
        if (length == 0)
            return (byExtension, 0, 0);

        try
        {
            using IByteSource source = _open(path);
            // Before the codecs: most raw files have the structure of a TIFF, whose first picture is a thumbnail.
            RawFileKind raw = RawSniffer.Identify(source, extension);
            if (RawFormats.Find(raw) is { } reader)
            {
                SizeI shown = ReadSize(reader, source, cancellationToken);
                return (AssetKind.Image, shown.Width, shown.Height);
            }

            if (IdentifyImage(source, extension, cancellationToken) is { } size)
                return (AssetKind.Image, size.Width, size.Height);

            if (raw != RawFileKind.None)
                return (AssetKind.Image, 0, 0);

            Span<byte> header = stackalloc byte[HeaderLength];
            header = header[..source.ReadAt(0, header)];
            if (FromSignature(header) is { } bySignature)
                return (bySignature, 0, 0);
            if (TextFormats.Contains(extension) && IsBinary(header))
                return (AssetKind.Other, 0, 0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }

        return (byExtension, 0, 0);
    }

    private static SizeI ReadSize(IRawFormatReader reader, IByteSource source, CancellationToken cancellationToken)
    {
        try
        {
            return reader.ReadSize(source, RawDecodeContext.Create(DecodeLimits.Default, cancellationToken));
        }
        catch (FileFormatException)
        {
            return default;
        }
    }

    // A codec's signature can be as short as two letters, so content counts as an image only when its header reads too.
    private (int Width, int Height)? IdentifyImage(IByteSource source, string extension, CancellationToken cancellationToken)
    {
        try
        {
            if (_codecs.Detect(source, extension) is null)
                return null;
            ImageInfo info = _codecs.Identify(source, extensionHint: extension, cancellationToken: cancellationToken);
            return (info.Width, info.Height);
        }
        catch (FileFormatException)
        {
            return null;
        }
    }

    private static AssetKind? FromSignature(ReadOnlySpan<byte> header)
    {
        if (header.Length >= 8 && header.StartsWith("DDS "u8) && BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) == 124)
            return AssetKind.Image;
        if (header.Length >= 8 && header.StartsWith("glTF"u8) && BinaryPrimitives.ReadUInt32LittleEndian(header[4..]) is 1 or 2)
            return AssetKind.Model;
        if (header.StartsWith("Kaydara FBX Binary  \0"u8))
            return AssetKind.Model;
        if (header.Length >= 12 && header.StartsWith("RIFF"u8) && header[8..12].SequenceEqual("WAVE"u8))
            return AssetKind.Audio;
        if (header.Length >= 5 && header.StartsWith("OggS"u8) && header[4] == 0)
            return AssetKind.Audio;
        // An ID3v2 tag: a version of 2 to 4, then four size bytes of seven bits each. MP3 without a tag has no signature.
        if (
            header.Length >= 10
            && header.StartsWith("ID3"u8)
            && header[3] is 2 or 3 or 4
            && header[4] != 0xFF
            && (header[6] | header[7] | header[8] | header[9]) < 0x80
        )
            return AssetKind.Audio;
        return null;
    }

    // UTF-16 text holds zero bytes too, and starts with a byte order mark.
    private static bool IsBinary(ReadOnlySpan<byte> header) =>
        header.Contains((byte)0)
        && !header.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE])
        && !header.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]);
}
