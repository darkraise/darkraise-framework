using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing;

// A rewrite case of conformance/metadata-rewrite or conformance/metadata-raw. Source is relative to the conformance
// root ("metadata/cases/jpeg-full.jpg"); Command is "rewrite" (MetadataWriter.Rewrite with Edit) or "blocks-to-jpeg"
// (BlocksToJpeg of the source's ToBlocks()); Hash is the output's SHA-256, of its inflated form when HashMode is
// "inflated"; MakerNote is the MetadataWriteResult's outcome the generator recorded, when it had one.
public sealed record MetadataRewriteCase(
    string Id,
    string Source,
    string Container,
    string Command,
    JsonElement Edit,
    bool ReplaceUnreadable,
    string Hash,
    string HashMode,
    string? MakerNote
);

// The rewrite cases of a corpus file (encode.json or metadata-raw's cases.json), and the operations the generator's
// host and the conformance tests share so that both produce the same bytes.
public static class MetadataRewriteCorpus
{
    private static ReadOnlySpan<byte> PngSignature => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static IReadOnlyList<MetadataRewriteCase> Load(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1)
            throw new InvalidDataException($"{path}: schemaVersion is not 1");
        var cases = new List<MetadataRewriteCase>();
        foreach (JsonElement row in root.GetProperty("cases").EnumerateArray())
        {
            if (!row.TryGetProperty("hash", out JsonElement hash))
                continue;
            string id = row.GetProperty("id").GetString()!;
            cases.Add(
                new MetadataRewriteCase(
                    id,
                    row.GetProperty("source").GetString()!,
                    row.GetProperty("container").GetString()!,
                    row.TryGetProperty("command", out JsonElement command) ? command.GetString()! : "rewrite",
                    row.GetProperty("edit").Clone(),
                    row.TryGetProperty("replaceUnreadable", out JsonElement replace) && replace.GetBoolean(),
                    hash.GetString()!,
                    row.TryGetProperty("hashMode", out JsonElement mode) ? mode.GetString()! : "sha256",
                    row.TryGetProperty("makerNote", out JsonElement note) && note.ValueKind == JsonValueKind.String
                        ? note.GetString()
                        : null
                )
            );
        }

        return cases;
    }

    // The case's output and, for a rewrite, the writer's result.
    public static (byte[] Output, MetadataWriteResult? Result) Run(
        MetadataRewriteCase row,
        string sourcePath,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(row);
        using IByteSource source = ByteSource.FromFile(sourcePath);
        if (row.Command == "blocks-to-jpeg")
        {
            ImageMetadata blocks = MetadataReader.Read(source, cancellationToken: cancellationToken).ToBlocks();
            return (BlocksToJpeg(blocks), null);
        }

        using var output = new MemoryStream();
        MetadataWriteResult result = MetadataWriter.Rewrite(
            source,
            output,
            MetadataEditJson.Parse(row.Edit),
            new MetadataWriteOptions { ReplaceUnreadableBlocks = row.ReplaceUnreadable },
            cancellationToken
        );
        return (output.ToArray(), result);
    }

    // A fixed 16x16 mid-grey image encoded to JPEG through the default registry with blocks as its metadata: what a
    // block carried from one container into another looks like after an export.
    public static byte[] BlocksToJpeg(ImageMetadata blocks)
    {
        using Pixels.PixelBuffer grey = Pixels.PixelBuffer.Allocate(16, 16, PixelFormat.Gray8);
        for (int y = 0; y < 16; y++)
            grey.GetRow(0, y).Fill(128);
        using var output = new MemoryStream();
        CodecRegistry
            .CreateDefault()
            .Encode("jpeg", [new EncodeFrame(grey)], output, new JpegEncoderOptions { Metadata = blocks });
        return output.ToArray();
    }

    // The hash a case records. "inflated" hashes a PNG as its signature followed by each chunk's type and data, with
    // the zlib stream of an iCCP, a zTXt and a compressed iTXt chunk inflated and lengths and CRCs left out: the bytes
    // a deflate implementation chooses do not change it. metadata_generate.py's output_hash computes the same.
    public static string Hash(byte[] data, string mode)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (mode == "sha256")
            return Convert.ToHexStringLower(SHA256.HashData(data));
        if (mode != "inflated")
            throw new ArgumentException($"Unknown hash mode '{mode}'.", nameof(mode));
        if (!data.AsSpan().StartsWith(PngSignature))
            throw new InvalidDataException("the inflated hash reads a PNG");

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(PngSignature);
        int offset = PngSignature.Length;
        while (offset + 12 <= data.Length)
        {
            int length = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset)));
            ReadOnlySpan<byte> type = data.AsSpan(offset + 4, 4);
            ReadOnlySpan<byte> payload = data.AsSpan(offset + 8, length);
            hash.AppendData(type);
            int compressedAt = CompressedStart(type, payload);
            if (compressedAt < 0)
            {
                hash.AppendData(payload);
            }
            else
            {
                hash.AppendData(payload[..compressedAt]);
                hash.AppendData(Inflate(payload[compressedAt..]));
            }

            offset += 12 + length;
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // Where a chunk's zlib stream starts, or -1 for a chunk stored as is.
    private static int CompressedStart(ReadOnlySpan<byte> type, ReadOnlySpan<byte> payload)
    {
        int keyword = payload.IndexOf((byte)0);
        if (keyword < 0)
            return -1;
        if (type.SequenceEqual("iCCP"u8) || type.SequenceEqual("zTXt"u8))
            return keyword + 2;
        if (!type.SequenceEqual("iTXt"u8) || keyword + 2 >= payload.Length || payload[keyword + 1] != 1)
            return -1;
        int language = payload[(keyword + 3)..].IndexOf((byte)0);
        if (language < 0)
            return -1;
        int translated = payload[(keyword + 3 + language + 1)..].IndexOf((byte)0);
        return translated < 0 ? -1 : keyword + 3 + language + 1 + translated + 1;
    }

    private static byte[] Inflate(ReadOnlySpan<byte> stream)
    {
        using var input = new MemoryStream(stream.ToArray());
        using var zlib = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        zlib.CopyTo(output);
        return output.ToArray();
    }
}

// The rewrite host's EDIT.json: {"ops": [{"op": "<MetadataEdit member name>", "args": [...]}]}: strings, numbers and
// arrays as JSON, byte[] as a hex string, ExifIfdKind and MetadataKinds by name, XmpProperty as {"simple": "..."},
// {"uri": "..."}, {"langAlt": "..."} or {"bag"|"seq": [...]}, MetadataDateTime as an ISO 8601 string (its offset kept
// when it has one).
public static class MetadataEditJson
{
    public static MetadataEdit Parse(JsonElement root)
    {
        var edit = new MetadataEdit();
        foreach (var op in root.GetProperty("ops").EnumerateArray())
        {
            string name = op.GetProperty("op").GetString()!;
            JsonElement[] a = op.TryGetProperty("args", out var list) ? [.. list.EnumerateArray()] : [];
            _ = name switch
            {
                "SetExifEntry" => edit.SetExifEntry(
                    Enum.Parse<ExifIfdKind>(a[0].GetString()!),
                    a[1].GetUInt16(),
                    a[2].GetUInt16(),
                    a[3].GetUInt32(),
                    Hex(a[4])
                ),
                "RemoveExifEntry" => edit.RemoveExifEntry(Enum.Parse<ExifIfdKind>(a[0].GetString()!), a[1].GetUInt16()),
                "SetXmpProperty" => edit.SetXmpProperty(a[0].GetString()!, a[1].GetString()!, Xmp(a[2])),
                "RemoveXmpProperty" => edit.RemoveXmpProperty(a[0].GetString()!, a[1].GetString()!),
                "SetXmpPacket" => edit.SetXmpPacket(Hex(a[0])),
                "SetIptc" => edit.SetIptc(a[0].GetByte(), a[1].GetByte(), Strings(a[2])),
                "RemoveIptc" => edit.RemoveIptc(a[0].GetByte(), a[1].GetByte()),
                "SetIccProfile" => edit.SetIccProfile(Hex(a[0])),
                "Remove" => edit.Remove(Enum.Parse<MetadataKinds>(a[0].GetString()!)),
                "RemoveThumbnail" => edit.RemoveThumbnail(),
                "SetThumbnail" => edit.SetThumbnail(Hex(a[0])),
                "SetDescription" => edit.SetDescription(a[0].GetString()!),
                "SetTitle" => edit.SetTitle(a[0].GetString()!),
                "SetCreators" => edit.SetCreators(Strings(a[0])),
                "SetCopyright" => edit.SetCopyright(a[0].GetString()!),
                "SetKeywords" => edit.SetKeywords(Strings(a[0])),
                "SetCaptureDate" => edit.SetCaptureDate(Date(a[0].GetString()!)),
                "SetLocation" => edit.SetLocation(
                    new MetadataLocation(a[0].GetString(), a[1].GetString(), a[2].GetString(), a[3].GetString())
                ),
                "SetGps" => edit.SetGps(
                    a[0].GetDouble(),
                    a[1].GetDouble(),
                    a.Length > 2 && a[2].ValueKind != JsonValueKind.Null ? a[2].GetDouble() : null
                ),
                "RemoveGps" => edit.RemoveGps(),
                "SetRating" => edit.SetRating(a[0].GetInt32()),
                "SetOrientation" => edit.SetOrientation(a[0].GetInt32()),
                _ => throw new ArgumentException($"Unknown edit operation '{name}'."),
            };
        }

        return edit;
    }

    private static byte[] Hex(JsonElement value) => Convert.FromHexString(value.GetString()!);

    private static string[] Strings(JsonElement value) => [.. value.EnumerateArray().Select(v => v.GetString()!)];

    public static XmpProperty Xmp(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.String)
            return XmpProperty.Simple(value.GetString()!);

        var property = value.EnumerateObject().Single();
        return property.Name switch
        {
            "simple" => XmpProperty.Simple(property.Value.GetString()!),
            "uri" => XmpProperty.Uri(property.Value.GetString()!),
            "langAlt" => XmpProperty.LangAlt(property.Value.GetString()!),
            "bag" => XmpProperty.Array(XmpPropertyKind.Bag, [.. property.Value.EnumerateArray().Select(Xmp)]),
            "seq" => XmpProperty.Array(XmpPropertyKind.Seq, [.. property.Value.EnumerateArray().Select(Xmp)]),
            _ => throw new ArgumentException($"Unknown XMP property form '{property.Name}'."),
        };
    }

    // An ISO 8601 date and time; a trailing Z or offset becomes the MetadataDateTime's offset.
    private static MetadataDateTime Date(string text)
    {
        int time = text.IndexOf('T', StringComparison.Ordinal);
        bool hasOffset = text.EndsWith('Z') || (time >= 0 && text.LastIndexOfAny(['+', '-']) > time);
        if (hasOffset)
        {
            var value = DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
            return new MetadataDateTime(value.DateTime, value.Offset);
        }

        return new MetadataDateTime(DateTime.Parse(text, CultureInfo.InvariantCulture), null);
    }
}
