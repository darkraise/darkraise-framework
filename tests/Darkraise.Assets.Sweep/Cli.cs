using System.Globalization;
using System.Text;

namespace Darkraise.Assets.Sweep;

/// <summary>The tool's command line: the verbs <c>manifest</c> and <c>sweep</c>.</summary>
internal static class Cli
{
    public const string DefaultManifest = "artifacts/assets-manifest.tsv";

    private const string Usage = """
        darkraise-assets-sweep manifest [--out FILE] [--ignore NAME]... [--parent DIR]... [ROOT]...
            Writes the in-scope files of each ROOT and of each folder directly under a DIR, with totals per format.
        darkraise-assets-sweep sweep [--manifest FILE] [--formats a,b] [--timeout SECONDS] [--workers N] [--failures FILE]
            Runs the manifest's files through their readers in child processes and prints the counts per format.
            Exits 1 when a file crashed or hung its reader.
        FILE defaults to artifacts/assets-manifest.tsv under the current directory.
        """;

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(60);
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private sealed class CliException(string message, bool showUsage = false) : Exception(message)
    {
        public bool ShowUsage { get; } = showUsage;
    }

    /// <summary>Runs one command line. Exit 2: the arguments or what they name cannot be used.</summary>
    public static int Run(string[] args, TextWriter output, TextWriter error, Func<IWorkerChannel> startWorker)
    {
        try
        {
            return args switch
            {
                ["manifest", .. string[] rest] => WriteManifest(rest, output),
                ["sweep", .. string[] rest] => Sweep(rest, output, error, startWorker),
                _ => throw new CliException("Name a verb: manifest or sweep.", showUsage: true),
            };
        }
        catch (CliException refusal)
        {
            error.WriteLine(refusal.Message);
            if (refusal.ShowUsage)
                error.WriteLine(Usage);
            return 2;
        }
    }

    private static int WriteManifest(string[] args, TextWriter output)
    {
        string file = DefaultManifest;
        List<string> ignored = [.. Manifest.DefaultIgnored];
        var folders = new List<(bool IsParent, string Path)>();
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--out":
                    file = Value(args, ref index);
                    break;
                case "--ignore":
                    ignored.Add(Value(args, ref index));
                    break;
                case "--parent":
                    folders.Add((true, Value(args, ref index)));
                    break;
                case var option when option.StartsWith("--", StringComparison.Ordinal):
                    throw new CliException($"manifest has no option '{option}'.", showUsage: true);
                default:
                    folders.Add((false, args[index]));
                    break;
            }
        }

        if (folders.Count == 0)
            throw new CliException("manifest needs a ROOT or a --parent DIR.", showUsage: true);

        var roots = new List<string>();
        foreach ((bool isParent, string path) in folders)
        {
            if (isParent)
                roots.AddRange(ProjectsUnder(Path.GetFullPath(path), ignored));
            else
                roots.Add(path);
        }

        Manifest manifest;
        try
        {
            manifest = Manifest.Scan(roots, ignored);
        }
        catch (DirectoryNotFoundException missing)
        {
            throw new CliException(missing.Message);
        }

        file = Path.GetFullPath(file);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using (var writer = new StreamWriter(file, append: false, Utf8))
            manifest.Write(writer);

        foreach (ManifestRoot root in manifest.Roots)
            output.WriteLine($"{root.Path}: {(root.Files.Count == 0 ? "no in-scope file" : Describe(root.Totals))}");
        ManifestFile[] all = [.. manifest.Roots.SelectMany(root => root.Files)];
        string totals = all.Length == 0 ? "" : $": {Describe(FormatTotal.Of(all))}";
        output.WriteLine(
            string.Create(CultureInfo.InvariantCulture, $"total: {manifest.Roots.Count} roots, {all.Length} files{totals}")
        );
        output.WriteLine($"wrote {file}");
        return 0;
    }

    private static IEnumerable<string> ProjectsUnder(string parent, List<string> ignored)
    {
        if (!Directory.Exists(parent))
            throw new CliException($"The folder '{parent}' does not exist.");
        return Directory
            .GetDirectories(parent)
            .Where(folder => !ignored.Contains(Path.GetFileName(folder), StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);
    }

    private static string Describe(IEnumerable<FormatTotal> totals) =>
        string.Join(
            ", ",
            totals.Select(total =>
                string.Create(CultureInfo.InvariantCulture, $"{total.Count} {total.Format} ({total.Bytes} bytes)")
            )
        );

    private static int Sweep(string[] args, TextWriter output, TextWriter error, Func<IWorkerChannel> startWorker)
    {
        string file = DefaultManifest;
        string[] formats = [.. SweepFormats.Ids.Where(id => Readers.For(id) is not null)];
        TimeSpan timeout = DefaultTimeout;
        int workers = Math.Max(1, Environment.ProcessorCount / 2);
        string? failures = null;
        for (int index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--manifest":
                    file = Value(args, ref index);
                    break;
                case "--formats":
                    formats = Value(args, ref index).Split(',');
                    break;
                case "--timeout":
                    string seconds = Value(args, ref index);
                    if (
                        !double.TryParse(seconds, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
                        || value is not (> 0 and <= 86400)
                    )
                        throw new CliException($"--timeout takes seconds, above 0 and up to 86400, not '{seconds}'.");
                    timeout = TimeSpan.FromSeconds(value);
                    break;
                case "--workers":
                    string count = Value(args, ref index);
                    if (!int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out workers) || workers == 0)
                        throw new CliException($"--workers takes a whole number above 0, not '{count}'.");
                    break;
                case "--failures":
                    failures = Value(args, ref index);
                    break;
                default:
                    throw new CliException($"sweep does not take '{args[index]}'.", showUsage: true);
            }
        }

        foreach (string format in formats)
        {
            if (SweepFormats.IndexOf(format) < 0)
                throw new CliException($"'{format}' is not a format; the formats are {string.Join(", ", SweepFormats.Ids)}.");
            if (Readers.For(format) is null)
                throw new CliException($"There is no reader for '{format}' yet.");
        }

        file = Path.GetFullPath(file);
        Manifest manifest;
        try
        {
            using StreamReader reader = File.OpenText(file);
            manifest = Manifest.Read(reader);
        }
        catch (Exception unusable) when (unusable is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            throw new CliException($"{file}: {unusable.Message}");
        }

        SweepItem[] items =
        [
            .. manifest.Roots.SelectMany(root =>
                root.Files.Where(entry => formats.Contains(entry.Format))
                    .Select(entry => new SweepItem(
                        entry.Format,
                        Path.Combine(root.Path, entry.RelativePath.Replace('/', Path.DirectorySeparatorChar))
                    ))
            ),
        ];

        var progressGate = new Lock();
        IReadOnlyList<SweepResult> results = new Sweeper(startWorker, timeout, workers).Run(
            items,
            done =>
            {
                if (done % 1000 == 0 || done == items.Length)
                {
                    lock (progressGate)
                        error.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{done}/{items.Length}"));
                }
            }
        );

        SweepReport.Write(output, results);
        if (failures is not null)
        {
            failures = Path.GetFullPath(failures);
            Directory.CreateDirectory(Path.GetDirectoryName(failures)!);
            using var writer = new StreamWriter(failures, append: false, Utf8);
            SweepReport.WriteFailures(writer, results);
        }

        return SweepReport.ExitCode(results);
    }

    private static string Value(string[] args, ref int index) =>
        ++index < args.Length ? args[index] : throw new CliException($"{args[index - 1]} needs a value.", showUsage: true);
}
