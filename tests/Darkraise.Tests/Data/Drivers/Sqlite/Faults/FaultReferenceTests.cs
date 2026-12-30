using System.Text;
using Darkraise.Data.Drivers.Sqlite.Storage;

namespace Darkraise.Tests.Data.Drivers.Sqlite.Faults;

// A3 against the reference sqlite3: it recovers a sample of each workload's crash images itself, from the files as the
// crash left them, to a sound database in the state the engine recovers from the same files.
[Trait("Category", ReferenceSqlite.Category)]
[Trait("Category", FaultMatrix.Category)]
public sealed class FaultReferenceTests : IDisposable
{
    private const int Images = 24;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sqlite-faults-" + Guid.NewGuid().ToString("N"));

    public FaultReferenceTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    [Theory]
    [MemberData(nameof(FaultWorkload.Cases), MemberType = typeof(FaultWorkload))]
    public async Task The_reference_recovers_a_crash_image_to_the_state_the_engine_does(string workload, string mode)
    {
        Assert.False(string.IsNullOrEmpty(ReferenceSqlite.Executable));
        FaultRecording recording = await FaultRecording.OfAsync(workload, mode);
        CrashPoint[] points = [.. recording.Sample(Images)];

        // Each crash image, and after it the state the engine recovers from it as a database file of its own.
        var paths = new List<string>();
        foreach (CrashPoint point in points)
        {
            FaultFileSystem crashed = recording.Crash(point);
            string path = Add(paths, crashed.ReadFile("db") ?? []);
            foreach (string suffix in (string[])["-journal", "-wal"])
            {
                if (crashed.ReadFile("db" + suffix) is { } content)
                    await File.WriteAllBytesAsync(path + suffix, content, TestContext.Current.CancellationToken);
            }
            Add(paths, await recording.AssertAtomicAsync(point));
        }

        string[] found = Read(paths);
        for (int i = 0; i < points.Length; i++)
        {
            string where = recording.Describe(points[i]);
            Assert.True(found[2 * i].StartsWith("ok\n", StringComparison.Ordinal), $"{where}: {found[2 * i]}");
            Assert.True(found[2 * i] == found[2 * i + 1], $"{where}: {found[2 * i]} instead of {found[2 * i + 1]}");
        }
    }

    private string Add(List<string> paths, byte[] database)
    {
        string path = Path.Combine(_folder, paths.Count + ".db");
        File.WriteAllBytes(path, database);
        paths.Add(path);
        return path;
    }

    // What one sqlite3 process says of each database: its integrity, the header fields a workload sets, and a hash of its
    // schema and rows.
    private string[] Read(List<string> paths)
    {
        const string End = "====";
        var script = new StringBuilder();
        foreach (string path in paths)
        {
            script.Append(".open '").Append(path).Append("'\n");
            script.Append("PRAGMA integrity_check;\nPRAGMA user_version;\nPRAGMA schema_version;\n.sha3sum --schema\n");
            script.Append(".print ").Append(End).Append('\n');
        }
        string file = Path.Combine(_folder, "script.sql");
        File.WriteAllText(file, script.ToString());
        ReferenceSqlite.Result result = ReferenceSqlite.Run(":memory:", $".read '{file}'");
        Assert.True(result.ExitCode == 0, result.Error);
        string[] found = result.Output.ReplaceLineEndings("\n").Split(End + "\n");
        found[^1] = found[^1].Replace(End, "", StringComparison.Ordinal);
        Assert.Equal(paths.Count, found.Length);
        return found;
    }
}
