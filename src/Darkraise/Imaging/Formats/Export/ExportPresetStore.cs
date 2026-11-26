using System.Collections.Immutable;
using System.Text.Json;

namespace Darkraise.Imaging.Formats.Export;

public sealed record ExportPresetFile(ImmutableArray<ExportPreset> Presets);

// %APPDATA%\<application name>\export-presets.json (doc 10 §Export pipeline), source-gen STJ, atomic write via
// AtomicFile.Replace. The store path is injectable so callers (and tests) never touch the real profile
// directory; the default is resolved lazily so constructing a store never touches the filesystem.
public sealed class ExportPresetStore(string? path = null)
{
    private readonly string _path = path ?? DefaultPath();

    private static string DefaultPath() => ApplicationPaths.ExportPresetPath(ImagingProcess.ApplicationName);

    public ImmutableArray<ExportPreset> Load()
    {
        if (!File.Exists(_path))
            return ImmutableArray<ExportPreset>.Empty;
        try
        {
            byte[] bytes = File.ReadAllBytes(_path);
            var file = JsonSerializer.Deserialize(bytes, ExportJsonContext.Default.ExportPresetFile);
            return file?.Presets ?? ImmutableArray<ExportPreset>.Empty;
        }
        // A corrupt or mid-write export-presets.json (bad JSON, or the right shape's wrong type, e.g. a
        // number where the array should be) must never crash the app; losing presets is recoverable, a
        // crash on launch is not. A locked/unreadable file degrades the same way, matching
        // DfpReader.CheckRawSource's precedent for an optional file that can't be read right now. A preset
        // whose format is missing or does not match its options fails ExportSettings' constructor with an
        // ArgumentException, which is the same corrupt file.
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return ImmutableArray<ExportPreset>.Empty;
        }
    }

    public void Save(ImmutableArray<ExportPreset> presets)
    {
        string? dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(
            new ExportPresetFile(presets),
            ExportJsonContext.Default.ExportPresetFile
        );
        AtomicFile.Replace(_path, bytes, AtomicWriteChannel.Preset);
    }
}
