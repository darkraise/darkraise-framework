using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text.Json;

namespace Darkraise.Imaging.Formats.Export;

/// <summary>What the file of presets holds.</summary>
/// <param name="Presets">The presets.</param>
public sealed record ExportPresetFile(ImmutableArray<ExportPreset> Presets);

// %APPDATA%\<application name>\export-presets.json (doc 10 §Export pipeline), source-gen STJ, atomic write via
// AtomicFile.Replace. The store path is injectable so callers (and tests) never touch the real profile
// directory; the default is resolved lazily so constructing a store never touches the filesystem.
// Save first copies the file on disk to export-presets.json.bak unless they are the bytes this store last read
// whole or wrote, so presets that Load skipped, could not read, or never saw are never lost without a copy.
/// <summary>Keeps the presets of the export dialog in a file.</summary>
/// <param name="path">The path of the file; null takes the one of the application.</param>
public sealed class ExportPresetStore(string? path = null)
{
    private readonly string _path = path ?? DefaultPath();

    // The SHA-256 of the bytes on disk when every preset in them was read, or of the bytes this store last wrote.
    private byte[]? _wholeHash;

    private static ReadOnlySpan<byte> Utf8ByteOrderMark => [0xEF, 0xBB, 0xBF];

    private static string DefaultPath() => ApplicationPaths.ExportPresetPath(ImagingProcess.ApplicationName);

    /// <summary>
    /// Reads the presets. A file that is absent or cannot be read gives none, and a preset that cannot be read is left out.
    /// </summary>
    public ImmutableArray<ExportPreset> Load()
    {
        _wholeHash = null;
        if (!File.Exists(_path))
            return ImmutableArray<ExportPreset>.Empty;
        byte[] bytes;
        JsonDocument document;
        // A corrupt or mid-write export-presets.json must never crash the app; losing presets is recoverable, a
        // crash on launch is not. A locked/unreadable file degrades the same way, matching
        // DevelopSourceFiles.Check's precedent for an optional file that can't be read right now.
        try
        {
            bytes = File.ReadAllBytes(_path);
            document = JsonDocument.Parse(bytes.AsSpan().StartsWith(Utf8ByteOrderMark) ? bytes.AsMemory(3) : bytes);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return ImmutableArray<ExportPreset>.Empty;
        }
        using (document)
        {
            var root = document.RootElement;
            if (
                root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("presets", out var array)
                || array.ValueKind != JsonValueKind.Array
            )
            {
                return ImmutableArray<ExportPreset>.Empty;
            }
            var presets = ImmutableArray.CreateBuilder<ExportPreset>();
            bool whole = true;
            foreach (var element in array.EnumerateArray())
            {
                if (TryRead(element) is { } preset)
                    presets.Add(preset);
                else
                    whole = false;
            }
            if (whole)
                _wholeHash = SHA256.HashData(bytes);
            return presets.ToImmutable();
        }
    }

    private static ExportPreset? TryRead(JsonElement element)
    {
        try
        {
            var preset = element.Deserialize(ExportJsonContext.Default.ExportPreset);
            return preset is { Name: not null, Settings: not null } ? preset : null;
        }
        // A format that is missing or does not match its options fails ExportSettings' constructor with an
        // ArgumentException; options without a kind name the abstract FormatOptions, which the reader refuses
        // with a NotSupportedException.
        catch (Exception ex) when (ex is JsonException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Replaces the presets in the file.</summary>
    /// <param name="presets">The presets.</param>
    public void Save(ImmutableArray<ExportPreset> presets)
    {
        string? dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        if (File.Exists(_path))
        {
            byte[] current;
            try
            {
                current = File.ReadAllBytes(_path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                throw AtomicFile.Translate(ex, Path.GetFullPath(_path), 0);
            }
            if (_wholeHash is null || !SHA256.HashData(current).AsSpan().SequenceEqual(_wholeHash))
                AtomicFile.Replace(_path + ".bak", current, AtomicWriteChannel.PresetBackup);
        }
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(
            new ExportPresetFile(presets),
            ExportJsonContext.Default.ExportPresetFile
        );
        AtomicFile.Replace(_path, bytes, AtomicWriteChannel.Preset);
        _wholeHash = SHA256.HashData(bytes);
    }
}
