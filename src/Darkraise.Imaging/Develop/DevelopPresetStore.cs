using System.Collections.Immutable;
using System.Text.Json;
using Darkraise.Imaging.Formats;

namespace Darkraise.Imaging.Develop;

/// <summary>What one scan found, and what it could not read. The skipped list is not a log line: the
/// browser shows it, because a preset silently missing from the list is indistinguishable from one the
/// person never saved.</summary>
public sealed record DevelopPresetScan(
    ImmutableArray<DevelopPreset> Presets,
    ImmutableArray<string> SkippedFiles
);

/// <summary>
/// One <c>.dfpreset</c> JSON file per preset in <paramref name="root"/> (decision D47), written through
/// <see cref="AtomicFile.Replace"/> on the channel that already exists for presets.
///
/// <para><b>Deliberately unlike <c>ExportPresetStore</c>, which keeps every export preset in ONE file.</b>
/// A develop preset is meant to be shared and imported one at a time, which an export preset is not; one
/// corrupt file must cost one preset rather than the set; the starter pack ships as assets rather than a
/// seeded blob; and FR-DEV-05's later Lightroom .xmp import needs somewhere to write individual files.
/// The construction shape, the source-generated JSON and the atomic write are still that store's.</para>
///
/// <para><b>No cache and no watcher.</b> A scan happens when the browser opens. A watcher brings
/// duplicate events and partial-write reads, and no acceptance criterion needs it.</para>
/// </summary>
public sealed class DevelopPresetStore(string root)
{
    public const string Extension = ".dfpreset";

    /// <summary>The highest schema this build can read. A file above it is skipped, never truncated:
    /// applying only the subset a v1 build understands would produce a look that is not the one the
    /// preset names.</summary>
    private const int MaxSchemaVersion = 1;

    public string Root { get; } = root;

    /// <summary>Null when the name is usable, otherwise a message naming what is wrong. Illegal
    /// characters are refused rather than substituted: a preset the person cannot find under the name
    /// they typed is worse than a refusal.</summary>
    public static string? NameError(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return "A preset needs a name.";
        char[] illegal =
        [
            .. name.Where(c => Path.GetInvalidFileNameChars().Contains(c)).Distinct(),
        ];
        if (illegal.Length > 0)
            return $"A preset name cannot contain {string.Join(' ', illegal)}";
        // Windows strips a trailing dot or space from a file name, so the file would not carry the name typed.
        if (name.EndsWith('.') || name.EndsWith(' '))
            return "A preset name cannot end with a dot or a space.";
        if (ReservedNames.Contains(Path.GetFileNameWithoutExtension(name)))
            return $"\"{name}\" is a name Windows reserves.";
        return null;
    }

    /// <summary>Device names Windows refuses as file names, with or without an extension.</summary>
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON",
        "PRN",
        "AUX",
        "NUL",
        "COM1",
        "COM2",
        "COM3",
        "COM4",
        "COM5",
        "COM6",
        "COM7",
        "COM8",
        "COM9",
        "LPT1",
        "LPT2",
        "LPT3",
        "LPT4",
        "LPT5",
        "LPT6",
        "LPT7",
        "LPT8",
        "LPT9",
    };

    public bool Exists(string name) => File.Exists(PathFor(name));

    public DevelopPresetScan Scan()
    {
        if (!Directory.Exists(Root))
            return new([], []);

        var presets = ImmutableArray.CreateBuilder<DevelopPreset>();
        var skipped = ImmutableArray.CreateBuilder<string>();

        foreach (string file in Directory.EnumerateFiles(Root, $"*{Extension}"))
        {
            try
            {
                var preset = JsonSerializer.Deserialize(
                    File.ReadAllBytes(file),
                    DevelopJsonContext.Default.DevelopPreset
                );
                if (preset is null || preset.SchemaVersion > MaxSchemaVersion)
                {
                    skipped.Add(file);
                    continue;
                }
                preset.Validate();
                // The file's name is the preset's name, so a hand-renamed file reads under the name
                // the person can see rather than the one baked into its body.
                presets.Add(preset with { Name = Path.GetFileNameWithoutExtension(file) });
            }
            // Narrow on purpose, and each for its own reason: JsonException is a malformed or
            // wrong-typed file, DevelopParameterException is a value the engine would reject, and the
            // two I/O exceptions are a file locked or unreadable right now. Anything else is a bug in
            // this method and must not be swallowed into a silently shorter list.
            catch (Exception ex)
                when (ex
                        is JsonException
                            or DevelopParameterException
                            or IOException
                            or UnauthorizedAccessException
                )
            {
                skipped.Add(file);
            }
        }

        return new(
            [.. presets.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)],
            skipped.ToImmutable()
        );
    }

    public void Save(DevelopPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        if (NameError(preset.Name) is { } error)
            throw new InvalidOperationException(error);
        if (Exists(preset.Name))
            throw new InvalidOperationException(
                $"A preset named \"{preset.Name}\" already exists."
            );
        preset.Validate();
        Directory.CreateDirectory(Root);
        AtomicFile.Replace(
            PathFor(preset.Name),
            JsonSerializer.SerializeToUtf8Bytes(preset, DevelopJsonContext.Default.DevelopPreset),
            AtomicWriteChannel.Preset
        );
    }

    public void Rename(string oldName, string newName)
    {
        if (NameError(newName) is { } error)
            throw new InvalidOperationException(error);
        bool caseOnly = string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && Exists(newName))
            throw new InvalidOperationException($"A preset named \"{newName}\" already exists.");
        if (caseOnly)
        {
            // The file system is case-insensitive here, so a case-only rename goes through a temporary name.
            string temp = PathFor(oldName) + ".renaming";
            File.Move(PathFor(oldName), temp);
            try
            {
                File.Move(temp, PathFor(newName));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Put the preset back under its old name rather than strand it as a file Scan never lists.
                File.Move(temp, PathFor(oldName));
                throw;
            }
            return;
        }
        File.Move(PathFor(oldName), PathFor(newName));
    }

    public void Delete(string name) => File.Delete(PathFor(name));

    /// <summary>
    /// Copies the shipped starter pack into <see cref="Root"/> the first time, and reports whether it
    /// did. The root NOT existing is the whole test for "first run" — which is also the moment the root
    /// is created, so this method and nothing else brings the folder into being on a fresh profile.
    ///
    /// <para>Copied rather than read from the install directory so a starter preset can be edited,
    /// renamed or deleted like any other; an undeletable row would be the only one in the list. The
    /// consequence is deliberate: deleting individual starters is permanent, and only deleting the whole
    /// folder brings them back.</para>
    /// </summary>
    public bool SeedFrom(string assetDirectory)
    {
        ArgumentNullException.ThrowIfNull(assetDirectory);
        if (Directory.Exists(Root) || !Directory.Exists(assetDirectory))
            return false;
        Directory.CreateDirectory(Root);
        foreach (string file in Directory.EnumerateFiles(assetDirectory, $"*{Extension}"))
            File.Copy(file, Path.Combine(Root, Path.GetFileName(file)), overwrite: false);
        return true;
    }

    private string PathFor(string name) => Path.Combine(Root, name + Extension);
}
