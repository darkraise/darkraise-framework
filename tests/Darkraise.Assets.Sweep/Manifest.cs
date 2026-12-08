using System.Globalization;
using System.IO.Enumeration;

namespace Darkraise.Assets.Sweep;

internal sealed record ManifestFile(string Format, long Bytes, string RelativePath);

internal sealed record FormatTotal(string Format, int Count, long Bytes)
{
    /// <summary>The count and bytes of each format present, in the order of <see cref="SweepFormats.Ids"/>.</summary>
    public static IReadOnlyList<FormatTotal> Of(IEnumerable<ManifestFile> files) =>
        [
            .. files
                .GroupBy(file => file.Format)
                .OrderBy(group => SweepFormats.IndexOf(group.Key))
                .Select(group => new FormatTotal(group.Key, group.Count(), group.Sum(file => file.Bytes))),
        ];
}

internal sealed record ManifestRoot(string Path, IReadOnlyList<ManifestFile> Files)
{
    public IReadOnlyList<FormatTotal> Totals => FormatTotal.Of(Files);
}

/// <summary>The in-scope files of a set of project roots.</summary>
internal sealed class Manifest(IReadOnlyList<string> ignored, IReadOnlyList<ManifestRoot> roots)
{
    private const string Header = "darkraise-asset-manifest\t1";

    public static IReadOnlyList<string> DefaultIgnored { get; } =
    [".git", "node_modules", "bin", "obj", "Library", "Temp", "Logs"];

    /// <summary>The folder names the scan did not enter.</summary>
    public IReadOnlyList<string> Ignored { get; } = ignored;

    public IReadOnlyList<ManifestRoot> Roots { get; } = roots;

    /// <summary>Lists the in-scope files under each root, skipping every folder named in <paramref name="ignored"/>.</summary>
    /// <exception cref="DirectoryNotFoundException">A root does not exist.</exception>
    public static Manifest Scan(IReadOnlyList<string> roots, IReadOnlyList<string> ignored)
    {
        var skip = new HashSet<string>(ignored, StringComparer.OrdinalIgnoreCase);
        return new Manifest([.. ignored], [.. roots.Select(root => ScanRoot(Path.GetFullPath(root), skip))]);
    }

    private static ManifestRoot ScanRoot(string root, HashSet<string> ignored)
    {
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"The root '{root}' does not exist.");

        HashSet<string>.AlternateLookup<ReadOnlySpan<char>> skip = ignored.GetAlternateLookup<ReadOnlySpan<char>>();
        // A link or junction is not followed: it can point back into the tree, or out of the project.
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        var found = new FileSystemEnumerable<ManifestFile>(
            root,
            (ref FileSystemEntry entry) =>
                new ManifestFile(
                    SweepFormats.FromPath(entry.FileName)!,
                    entry.Length,
                    Path.GetRelativePath(root, entry.ToFullPath()).Replace(Path.DirectorySeparatorChar, '/')
                ),
            options
        )
        {
            ShouldIncludePredicate = (ref FileSystemEntry entry) =>
                !entry.IsDirectory && SweepFormats.FromPath(entry.FileName) is not null,
            ShouldRecursePredicate = (ref FileSystemEntry entry) => !skip.Contains(entry.FileName),
        };

        List<ManifestFile> files = [.. found];
        files.Sort(
            (a, b) =>
                StringComparer.OrdinalIgnoreCase.Compare(a.RelativePath, b.RelativePath) is not 0 and int order
                    ? order
                    : string.CompareOrdinal(a.RelativePath, b.RelativePath)
        );
        return new ManifestRoot(root, files);
    }

    /// <summary>Writes the manifest: per root its totals, then its files.</summary>
    public void Write(TextWriter writer)
    {
        Line(writer, Header);
        Line(writer, string.Join('\t', ["ignore", .. Ignored]));
        foreach (ManifestRoot root in Roots)
        {
            Line(writer, $"root\t{root.Path}");
            foreach (FormatTotal total in root.Totals)
                Line(writer, string.Create(CultureInfo.InvariantCulture, $"total\t{total.Format}\t{total.Count}\t{total.Bytes}"));
            foreach (ManifestFile file in root.Files)
                Line(
                    writer,
                    string.Create(CultureInfo.InvariantCulture, $"file\t{file.Format}\t{file.Bytes}\t{file.RelativePath}")
                );
        }
    }

    // One line ending on every platform, so a manifest reads the same wherever it was written.
    private static void Line(TextWriter writer, string text)
    {
        writer.Write(text);
        writer.Write('\n');
    }

    /// <summary>Reads what <see cref="Write"/> wrote. The total lines are not read: the files carry them.</summary>
    /// <exception cref="InvalidDataException">The text is not a manifest of this version.</exception>
    public static Manifest Read(TextReader reader)
    {
        if (reader.ReadLine() != Header)
            throw new InvalidDataException("Line 1: not an asset manifest of version 1.");

        string[] ignored = [];
        var roots = new List<ManifestRoot>();
        List<ManifestFile>? files = null;
        for (int number = 2; reader.ReadLine() is { } line; number++)
        {
            string[] fields = line.Split('\t', 4);
            switch (fields[0])
            {
                case "ignore":
                    ignored = line.Split('\t')[1..];
                    break;
                case "root" when fields.Length == 2 && fields[1].Length > 0:
                    files = [];
                    roots.Add(new ManifestRoot(fields[1], files));
                    break;
                case "total" when files is not null:
                    break;
                case "file"
                    when files is not null
                        && fields.Length == 4
                        && SweepFormats.IndexOf(fields[1]) >= 0
                        && long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out long bytes)
                        && fields[3].Length > 0:
                    files.Add(new ManifestFile(fields[1], bytes, fields[3]));
                    break;
                default:
                    throw new InvalidDataException($"Line {number}: not a manifest record: '{line}'.");
            }
        }

        return new Manifest(ignored, roots);
    }
}
