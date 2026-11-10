namespace Darkraise.Games.DontStarve.Anim.Scml;

using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

/// <summary>
/// The sidecar our exporter writes beside a Spriter project (spec R4): what Klei's compiler cannot rebuild from the
/// SCML, keyed by (entity id, animation id), with a fingerprint per animation so an edit in Spriter falls back to R1.
/// </summary>
public sealed class ScmlRecord
{
    public int Version { get; set; } = 1;
    public string BuildName { get; set; } = "";
    public string? AnimBinHash { get; set; }
    public string? BuildBinHash { get; set; }

    // Set by the app from the zip's page entries: Plan sees only decoded pages, and a same-size recolour changes nothing but the pages.
    public string? AtlasHash { get; set; }
    public List<ScmlRecordSymbol> Symbols { get; set; } = [];
    public List<ScmlRecordEntity> Entities { get; set; } = [];

    /// <summary>Per project image path, the <see cref="PixelHash"/> of the pixels our export or Update last wrote or kept
    /// there (spec R10's content rule). A record written before the hashes existed reads with none.</summary>
    public Dictionary<string, string> FrameHashes { get; set; } = new(StringComparer.Ordinal);

    /// <summary>The most bytes <see cref="TryRead"/> reads: R9's SCML limit.</summary>
    public const int MaxBytes = 64 << 20;

    public static string FileNameFor(string scmlPath) => Path.GetFileNameWithoutExtension(scmlPath) + ".darkraise.json";

    /// <summary>The record, or null with "could not be read: {reason}. Restore mode is unavailable." in
    /// <paramref name="warning"/>; callers put the record's file name in front.</summary>
    public static ScmlRecord? TryRead(Stream input, out string? warning)
    {
        const string Invalid = "it is not a valid record";
        string? reason;
        ScmlRecord? record = null;
        if (ReadBounded(input) is not { } bounded)
        {
            warning = $"could not be read: it is larger than {MaxBytes >> 20} MiB. Restore mode is unavailable.";
            return null;
        }
        try
        {
            record = JsonSerializer.Deserialize(bounded, ScmlRecordJsonContext.Default.ScmlRecord);
            reason =
                record is null ? Invalid
                : record.Version != 1 ? $"version {record.Version.ToString(CultureInfo.InvariantCulture)} is not supported"
                : HasNullElement(record) ? Invalid
                : null;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Never the exception's message: its first sentence can stop inside a .NET type name.
            reason = Invalid;
        }
        warning = reason is null ? null : $"could not be read: {reason}. Restore mode is unavailable.";
        return reason is null ? record : null;
    }

    // RespectNullableAnnotations checks properties only, never the elements of a list or the values of a dictionary.
    private static bool HasNullElement(ScmlRecord record) =>
        record.Symbols.Any(s => s is null || s.Frames.Any(f => f is null))
        || record.Entities.Any(e =>
            e is null || e.Animations.Any(a => a is null || a.Timelines.Any(t => t is null) || a.Frames.Any(f => f is null))
        )
        || record.FrameHashes.Values.Any(v => v is null);

    // The whole record, or null once it passes MaxBytes; the declared length of a stream is not trusted.
    private static MemoryStream? ReadBounded(Stream input)
    {
        var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = input.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > MaxBytes)
                return null;
            buffer.Write(chunk, 0, read);
        }
        buffer.Position = 0;
        return buffer;
    }

    public void Write(Stream output) => JsonSerializer.Serialize(output, this, ScmlRecordJsonContext.Default.ScmlRecord);

    public ScmlRecordMatch Match(ScmlProject project)
    {
        int matched = 0,
            total = 0;
        foreach (var entity in project.Entities)
        {
            foreach (var animation in entity.Animations)
            {
                total++;
                if (MatchedEntry(project, entity, animation) is not null)
                    matched++;
            }
        }
        return new ScmlRecordMatch(matched, total);
    }

    /// <summary>A copy whose every animation entry is re-fingerprinted against <paramref name="project"/>; entries
    /// the project no longer has are dropped.</summary>
    public ScmlRecord WithProject(ScmlProject project)
    {
        using var buffer = new MemoryStream();
        Write(buffer);
        buffer.Position = 0;
        var copy = JsonSerializer.Deserialize(buffer, ScmlRecordJsonContext.Default.ScmlRecord)!;
        foreach (var entry in copy.Entities)
        {
            var entity = project.Entities.FirstOrDefault(e => e.Id == entry.Id);
            entry.Animations.RemoveAll(a => entity?.Animations.Any(x => x.Id == a.Id) != true);
            foreach (var animation in entry.Animations)
                animation.Fingerprint = Fingerprint(project, entity!, entity!.Animations.First(a => a.Id == animation.Id));
        }
        return copy;
    }

    internal ScmlRecordAnimation? MatchedEntry(ScmlProject project, ScmlEntity entity, ScmlAnimation animation)
    {
        var entry = Entities.FirstOrDefault(e => e.Id == entity.Id)?.Animations.FirstOrDefault(a => a.Id == animation.Id);
        return entry is not null && entry.Fingerprint == Fingerprint(project, entity, animation) ? entry : null;
    }

    /// <summary>Lowercase hex SHA-256 of everything that decides the animation's frames (spec R4's list).</summary>
    public static string Fingerprint(ScmlProject project, ScmlEntity entity, ScmlAnimation animation)
    {
        var lines = new List<string> { animation.Name, I(animation.Length), animation.Looping ? "true" : "false" };
        foreach (var key in animation.Mainline)
        {
            lines.Add($"mainline {I(key.Id)} {I(key.Time)}");
            foreach (var b in key.Bones)
                lines.Add($"bone_ref {I(b.Id)} {I(b.Parent)} {I(b.Timeline)} {I(b.Key)}");
            foreach (var o in key.Objects)
                lines.Add($"object_ref {I(o.Id)} {I(o.Parent)} {I(o.Timeline)} {I(o.Key)} {I(o.ZIndex)}");
        }
        var referenced = new SortedSet<(int Folder, int File)>();
        foreach (var timeline in animation.Timelines)
        {
            lines.Add($"timeline {I(timeline.Id)} {timeline.ObjectType}");
            lines.Add(timeline.Name ?? "-");
            foreach (var key in timeline.Keys)
            {
                lines.Add($"key {I(key.Id)} {I(key.Time)}");
                if (key.Object is { } o)
                {
                    lines.Add(
                        $"object {I(o.Folder)} {I(o.File)} {F(o.X)} {F(o.Y)} {F(o.PivotX)} {F(o.PivotY)} {F(o.Angle)} {F(o.ScaleX)} {F(o.ScaleY)} {F(o.Alpha)}"
                    );
                    referenced.Add((o.Folder, o.File));
                }
                if (key.Bone is { } b)
                    lines.Add($"bone {F(b.X)} {F(b.Y)} {F(b.Angle)} {F(b.ScaleX)} {F(b.ScaleY)}");
            }
        }
        foreach (var (folder, file) in referenced)
        {
            var f = project.Folders.FirstOrDefault(x => x.Id == folder)?.Files.FirstOrDefault(x => x.Id == file);
            lines.Add($"file {I(folder)} {I(file)}");
            lines.Add(f is null ? "missing" : f.Name);
            if (f is not null)
                lines.Add($"{I(f.Width)} {I(f.Height)} {F(f.PivotX)} {F(f.PivotY)}");
        }
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines)));
        return Convert.ToHexStringLower(hash);
    }

    /// <summary>Lowercase hex SHA-256 of the width and height (little-endian 32-bit) and the straight RGBA pixels a frame is
    /// written as; a frame with no width or height is written, and hashed, as the transparent 1 × 1 image.</summary>
    public static string PixelHash(FramePixels frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (frame.Width == 0 || frame.Height == 0)
            frame = new FramePixels(1, 1, new byte[4]);
        byte[] straight = BuildAlpha.ToStraight(frame.Premultiplied);
        var bytes = new byte[8 + straight.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, frame.Width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), frame.Height);
        straight.CopyTo(bytes, 8);
        return Convert.ToHexStringLower(SHA256.HashData(bytes));
    }

    private static string I(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string F(float? value) => value is { } v ? v.ToString("R", CultureInfo.InvariantCulture) : "-";
}

public sealed record ScmlRecordMatch(int Matched, int Total);

public sealed record ScmlRestoreSummary(int Restored, int Total)
{
    public string Text =>
        Restored == Total
            ? $"{Restored.ToString(CultureInfo.InvariantCulture)} of {Total.ToString(CultureInfo.InvariantCulture)} animations restored."
            : $"{Restored.ToString(CultureInfo.InvariantCulture)} of {Total.ToString(CultureInfo.InvariantCulture)} animations restored; "
                + $"{(Total - Restored).ToString(CultureInfo.InvariantCulture)} changed in Spriter since the export and compile like Klei's compiler.";
}

public sealed class ScmlRecordSymbol
{
    public uint Hash { get; set; }
    public string? Name { get; set; }
    public List<ScmlRecordSymbolFrame> Frames { get; set; } = [];
}

public sealed class ScmlRecordSymbolFrame
{
    public uint Number { get; set; }
    public uint Duration { get; set; }
}

public sealed class ScmlRecordEntity
{
    public int Id { get; set; }
    public string? Name { get; set; }
    public List<ScmlRecordAnimation> Animations { get; set; } = [];
}

public sealed class ScmlRecordAnimation
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public byte Facing { get; set; }
    public uint BankHash { get; set; }
    public string? BankName { get; set; }
    public float FrameRate { get; set; }
    public string Fingerprint { get; set; } = "";
    public List<ScmlRecordTimeline> Timelines { get; set; } = [];
    public List<ScmlRecordFrame> Frames { get; set; } = [];
}

public sealed class ScmlRecordTimeline
{
    public int Id { get; set; }
    public uint LayerHash { get; set; }
    public string? LayerName { get; set; }
    public uint SymbolHash { get; set; }
    public string? SymbolName { get; set; }
}

public sealed class ScmlRecordFrame
{
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public List<uint> Events { get; set; } = [];
}

// A record edited by hand to hold null where a list or name belongs reads as a wrong shape, not as a later crash.
[JsonSourceGenerationOptions(WriteIndented = false, RespectNullableAnnotations = true)]
[JsonSerializable(typeof(ScmlRecord))]
internal sealed partial class ScmlRecordJsonContext : JsonSerializerContext;
