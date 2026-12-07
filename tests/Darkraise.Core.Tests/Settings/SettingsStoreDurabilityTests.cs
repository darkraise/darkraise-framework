using System.Text.Json.Nodes;
using Darkraise.Logging;
using Darkraise.Settings;
using Other = Darkraise.Tests.Settings.SettingsStoreTests.Other;
using Prefs = Darkraise.Tests.Settings.SettingsStoreTests.Prefs;

namespace Darkraise.Tests.Settings;

public sealed class SettingsStoreDurabilityTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drsettings_durable_" + Guid.NewGuid().ToString("N"));

    public SettingsStoreDurabilityTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch { }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private SettingsStore NewStore(ISimpleLogger? logger = null, string? path = null) =>
        new(
            new SettingsOptions { FilePath = path ?? SettingsPath, TypeInfoResolver = SettingsStoreTestsJsonContext.Default },
            logger
        );

    private string[] TemporaryFiles() =>
        Directory
            .GetFiles(_dir, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".tmp", StringComparison.Ordinal))
            .ToArray();

    private static List<SettingsSaveFailedEventArgs> SaveFailures(SettingsStore store)
    {
        var failures = new List<SettingsSaveFailedEventArgs>();
        store.SaveFailed += (_, e) => failures.Add(e);
        return failures;
    }

    private void SaveName(string name, string? path = null)
    {
        var store = NewStore(path: path);
        store.Section<Prefs>().Settings.Name = name;
        store.Save();
    }

    private string ReadName(string? path = null) => NewStore(path: path).Section<Prefs>().Settings.Name;

    private sealed class RecordingLogger : ISimpleLogger
    {
        public List<string> Warnings { get; } = [];
        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (level == LogLevel.Warning)
                Warnings.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }

    [Fact]
    public void Save_writes_every_section_with_the_byte_order_mark_and_leaves_no_temporary_file()
    {
        var store = NewStore();
        store.Section<Prefs>().Settings.Name = "alice";
        store.Section<Other>().Settings.Flag = true;

        store.Save();

        var bytes = File.ReadAllBytes(SettingsPath);
        Assert.Equal(new byte[] { 0xEF, 0xBB, 0xBF }, bytes[..3]);
        var json = JsonNode.Parse(bytes.AsSpan(3))!.AsObject();
        Assert.Equal("alice", (string?)json["prefs"]!["name"]);
        Assert.True((bool)json["other"]!["flag"]!);
        Assert.Empty(TemporaryFiles());
        Assert.Single(Directory.GetFiles(_dir, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public void Save_leaves_a_previously_opened_handle_reading_the_old_content()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a handle without delete sharing refuses the rename on Windows");
        SaveName("before");
        var before = File.ReadAllBytes(SettingsPath);
        var store = NewStore();
        store.Section<Prefs>().Settings.Name = "after";

        using (var held = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            store.Save();

            held.Position = 0;
            using var copy = new MemoryStream();
            held.CopyTo(copy);
            Assert.Equal(before, copy.ToArray());
        }

        Assert.Contains("\"after\"", File.ReadAllText(SettingsPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Save_fails_once_when_the_in_place_write_fails_too()
    {
        Directory.CreateDirectory(SettingsPath);
        var inside = Path.Combine(SettingsPath, "inside.txt");
        File.WriteAllText(inside, "x");
        var store = NewStore();
        var failures = SaveFailures(store);
        store.Section<Prefs>().Settings.Name = "after";

        store.Save();

        var failure = Assert.Single(failures);
        Assert.True(failure.Exception is IOException or UnauthorizedAccessException, $"unexpected {failure.Exception.GetType()}");
        Assert.True(Directory.Exists(SettingsPath));
        Assert.True(File.Exists(inside));
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public void Save_writes_through_a_symbolic_link()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "creating a symbolic link needs a privilege on Windows");
        var real = Path.Combine(_dir, "real", "settings.json");
        SaveName("before", real);
        File.CreateSymbolicLink(SettingsPath, real);
        var store = NewStore();
        Assert.Equal("before", store.Section<Prefs>().Settings.Name);
        store.Section<Prefs>().Settings.Name = "after";

        store.Save();

        Assert.NotNull(new FileInfo(SettingsPath).LinkTarget);
        Assert.Contains("\"after\"", File.ReadAllText(real), StringComparison.Ordinal);
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public void Save_keeps_the_permission_bits_of_the_file()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes only");
            return;
        }

        SaveName("before");
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(SettingsPath, mode);

        SaveName("after");

        Assert.Equal(mode, File.GetUnixFileMode(SettingsPath));
        Assert.Equal("after", ReadName());
    }

    [Fact]
    public void Save_is_refused_for_a_file_without_write_permission()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes only");
            return;
        }

        Assert.SkipWhen(Environment.IsPrivilegedProcess, "permission bits refuse nothing to a privileged process");
        SaveName("before");
        File.SetUnixFileMode(SettingsPath, UnixFileMode.UserRead);
        var before = File.ReadAllBytes(SettingsPath);
        var store = NewStore();
        var failures = SaveFailures(store);
        store.Section<Prefs>().Settings.Name = "after";

        store.Save();

        Assert.Equal(before, File.ReadAllBytes(SettingsPath));
        Assert.Equal(UnixFileMode.UserRead, File.GetUnixFileMode(SettingsPath));
        Assert.Empty(TemporaryFiles());
        Assert.IsType<UnauthorizedAccessException>(Assert.Single(failures).Exception);
    }

    private static Exception Refusal(string kind) =>
        kind == "io" ? new IOException("refused") : new UnauthorizedAccessException("refused");

    [Theory]
    [InlineData("io")]
    [InlineData("access")]
    public void Save_lands_when_the_move_is_refused_once(string kind)
    {
        SaveName("before");
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);
        var refusals = new List<int>();
        var moves = 0;
        store.SaveRefusedForTest = refusals.Add;
        store.MoveForTest = (temporary, target) =>
        {
            if (++moves == 1)
                throw Refusal(kind);
            File.Move(temporary, target, overwrite: true);
        };
        store.Section<Prefs>().Settings.Name = "after";

        store.Save();

        Assert.Equal([1], refusals);
        Assert.Equal("after", ReadName());
        Assert.Empty(failures);
        Assert.Empty(TemporaryFiles());
        Assert.Empty(logger.Warnings);
    }

    [Fact]
    public void Save_writes_in_place_when_the_move_stays_refused()
    {
        SaveName("before");
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);
        var refusals = new List<int>();
        var moves = 0;
        store.SaveRefusedForTest = refusals.Add;
        store.MoveForTest = (_, _) =>
        {
            moves++;
            throw new IOException("held");
        };
        store.Section<Prefs>().Settings.Name = "after";

        store.Save();

        Assert.Equal(3, moves);
        Assert.Equal([1, 2], refusals);
        Assert.Equal("after", ReadName());
        Assert.Empty(failures);
        Assert.Empty(TemporaryFiles());
        Assert.Equal(
            [$"Settings file '{SettingsPath}' could not be replaced through a temporary file and was written in place: held"],
            logger.Warnings
        );

        store.Section<Prefs>().Settings.Name = "again";
        store.Save();

        Assert.Equal("again", ReadName());
        Assert.Single(logger.Warnings);
    }

    [Theory]
    [InlineData("io")]
    [InlineData("access")]
    public void Save_writes_in_place_when_the_temporary_file_cannot_be_created(string kind)
    {
        SaveName("before");
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);
        var moves = 0;
        store.CreateTemporaryForTest = _ => throw Refusal(kind);
        store.MoveForTest = (_, _) => moves++;
        store.Section<Prefs>().Settings.Name = "after";

        store.Save();

        Assert.Equal(0, moves);
        Assert.Equal("after", ReadName());
        Assert.Empty(failures);
        Assert.Empty(TemporaryFiles());
        Assert.StartsWith(
            $"Settings file '{SettingsPath}' could not be replaced through a temporary file and was written in place: ",
            Assert.Single(logger.Warnings),
            StringComparison.Ordinal
        );
    }

    [Fact]
    public void Save_fails_and_keeps_the_file_when_the_temporary_file_cannot_be_written()
    {
        SaveName("before");
        var before = File.ReadAllBytes(SettingsPath);
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);
        var moves = 0;
        store.WriteTemporaryForTest = (_, _) => throw new IOException("disk full");
        store.MoveForTest = (_, _) => moves++;
        store.Section<Prefs>().Settings.Name = "after";

        store.Save();

        Assert.Equal("disk full", Assert.Single(failures).Exception.Message);
        Assert.Equal(before, File.ReadAllBytes(SettingsPath));
        Assert.Empty(TemporaryFiles());
        Assert.Equal(0, moves);
        Assert.DoesNotContain(logger.Warnings, w => w.Contains("written in place", StringComparison.Ordinal));
    }
}
