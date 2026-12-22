using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Darkraise.Logging;
using Darkraise.Settings;
using Other = Darkraise.Tests.Settings.SettingsStoreTests.Other;
using Prefs = Darkraise.Tests.Settings.SettingsStoreTests.Prefs;
using WithEnum = Darkraise.Tests.Settings.SettingsStoreTests.WithEnum;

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

    private string CopyOf(byte[] bytes) => SettingsPath + ".corrupted-" + Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];

    private string[] Copies() => Directory.GetFiles(_dir, "*.corrupted-*", SearchOption.AllDirectories);

    private string W2(string copy) =>
        $"Settings file '{SettingsPath}' is unreadable and was kept as '{copy}'; settings run on defaults.";

    private string E2 =>
        $"A copy of the unreadable settings file '{SettingsPath}' could not be written, so the file is not replaced.";

    [Theory]
    [InlineData("{ this is not json ")]
    [InlineData("")]
    [InlineData("[1, 2]")]
    [InlineData("\"text\"")]
    [InlineData("null")]
    public void An_unreadable_file_is_kept_as_a_copy_and_loads_defaults(string content)
    {
        var bytes = Encoding.UTF8.GetBytes(content);
        File.WriteAllBytes(SettingsPath, bytes);
        var logger = new RecordingLogger();
        var store = NewStore(logger);

        Assert.Equal("", store.Section<Prefs>().Settings.Name);
        var copy = CopyOf(bytes);
        Assert.Equal(bytes, File.ReadAllBytes(copy));
        Assert.Equal([W2(copy)], logger.Warnings);

        var failures = SaveFailures(store);
        store.Section<Prefs>().Settings.Name = "new";
        store.Save();

        Assert.Empty(failures);
        Assert.Equal("new", ReadName());
        Assert.Equal(bytes, File.ReadAllBytes(copy));
    }

    [Fact]
    public void Loading_the_same_unreadable_file_twice_leaves_one_copy()
    {
        File.WriteAllText(SettingsPath, "{ not json");

        NewStore().Section<Prefs>();
        NewStore().Section<Prefs>();

        Assert.Single(Copies());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_readable_or_missing_file_leaves_no_copy(bool exists)
    {
        if (exists)
            SaveName("before");
        var store = NewStore();
        store.Section<Prefs>().Settings.Name = "after";

        store.Save();

        Assert.Empty(Copies());
    }

    [Fact]
    public void An_unreadable_old_file_beside_the_executable_is_left_alone()
    {
        var app = Path.Combine(_dir, "app");
        Directory.CreateDirectory(app);
        var old = Path.Combine(app, "settings.json");
        File.WriteAllText(old, "{ not json");
        var before = File.ReadAllBytes(old);
        var store = new SettingsStore(
            new SettingsOptions { UserFolderName = "DrSettingsProbe", TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        )
        {
            BaseDirectoryForTest = app,
            UserDataRootForTest = Path.Combine(_dir, "user"),
        };

        Assert.Equal("", store.Section<Prefs>().Settings.Name);
        store.Save();

        Assert.Empty(Copies());
        Assert.Equal(before, File.ReadAllBytes(old));
        Assert.True(File.Exists(Path.Combine(_dir, "user", "DrSettingsProbe", "settings.json")));
    }

    [Fact]
    public void A_copy_that_cannot_be_written_refuses_saves_until_it_can()
    {
        var bad = Encoding.UTF8.GetBytes("{ not json");
        File.WriteAllBytes(SettingsPath, bad);
        var copy = CopyOf(bad);
        Directory.CreateDirectory(copy);
        File.WriteAllText(Path.Combine(copy, "inside.txt"), "x");
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);

        Assert.Equal("", store.Section<Prefs>().Settings.Name);
        Assert.Equal(
            [
                $"Settings file '{SettingsPath}' is unreadable and its copy '{copy}' could not be kept; settings run on defaults and saves are refused until the copy is written.",
            ],
            logger.Warnings
        );
        Assert.Empty(TemporaryFiles());

        store.Section<Prefs>().Settings.Name = "new";
        store.Save();

        Assert.Equal(bad, File.ReadAllBytes(SettingsPath));
        var failure = Assert.Single(failures);
        Assert.IsType<IOException>(failure.Exception);
        Assert.Equal(E2, failure.Exception.Message);
        Assert.Empty(TemporaryFiles());

        Directory.Delete(copy, recursive: true);
        store.Save();

        Assert.Equal(bad, File.ReadAllBytes(copy));
        Assert.Equal("new", ReadName());
        Assert.Single(failures);
    }

    [Fact]
    public void The_copy_of_an_owner_only_file_is_owner_only()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes only");
            return;
        }

        var bytes = Encoding.UTF8.GetBytes("{ not json");
        File.WriteAllBytes(SettingsPath, bytes);
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(SettingsPath, mode);

        NewStore().Section<Prefs>();

        Assert.Equal(mode, File.GetUnixFileMode(CopyOf(bytes)));
    }

    [Fact]
    public void An_owed_copy_written_after_the_file_is_gone_is_owner_only()
    {
        if (OperatingSystem.IsWindows())
        {
            Assert.Skip("Unix file modes only");
            return;
        }

        var bad = Encoding.UTF8.GetBytes("{ not json");
        File.WriteAllBytes(SettingsPath, bad);
        const UnixFileMode mode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        File.SetUnixFileMode(SettingsPath, mode);
        var copy = CopyOf(bad);
        Directory.CreateDirectory(copy);
        var store = NewStore();
        store.Section<Prefs>();
        File.Delete(SettingsPath);
        Directory.Delete(copy);

        store.Save();

        Assert.Equal(bad, File.ReadAllBytes(copy));
        Assert.Equal(mode, File.GetUnixFileMode(copy));
    }

    private const string UnreadableEnumFile = """{"withEnum":{"mood":"Nope"},"prefs":{"name":"ok","count":5}}""";

    [Theory]
    [InlineData(UnreadableEnumFile, "withEnum")]
    [InlineData("""{"prefs":{"name":"ok","count":"five"},"other":{"flag":true}}""", "prefs")]
    public void A_file_with_an_unreadable_section_is_kept_as_a_copy(string content, string unreadable)
    {
        var file = Encoding.UTF8.GetBytes(content);
        File.WriteAllBytes(SettingsPath, file);
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);

        if (unreadable == "withEnum")
            Assert.Equal("ok", store.Section<Prefs>().Settings.Name);
        else
            Assert.True(store.Section<Other>().Settings.Flag);
        Assert.Empty(Copies());

        if (unreadable == "withEnum")
            Assert.Equal(SettingsStoreTests.Mood.Calm, store.Section<WithEnum>().Settings.Mood);
        else
            Assert.Equal("", store.Section<Prefs>().Settings.Name);
        var copy = CopyOf(file);
        Assert.Equal(file, File.ReadAllBytes(copy));
        Assert.Contains(
            $"Settings section '{unreadable}' of '{SettingsPath}' is unreadable; the file was kept as '{copy}' and the section runs on defaults.",
            logger.Warnings
        );

        store.Save();

        Assert.Empty(failures);
        var reloaded = NewStore();
        if (unreadable == "withEnum")
        {
            Assert.Equal("ok", reloaded.Section<Prefs>().Settings.Name);
            Assert.Equal(5, reloaded.Section<Prefs>().Settings.Count);
        }
        else
        {
            Assert.True(reloaded.Section<Other>().Settings.Flag);
        }

        Assert.Equal(file, File.ReadAllBytes(copy));
    }

    [Fact]
    public void A_file_in_UTF16_with_a_byte_order_mark_still_loads()
    {
        File.WriteAllText(SettingsPath, """{"prefs":{"name":"wide","count":2}}""", Encoding.Unicode);

        Assert.Equal("wide", ReadName());
        Assert.Empty(Copies());
    }

    [Fact]
    public void An_unreadable_section_whose_file_cannot_be_read_refuses_saves_until_it_can()
    {
        var file = Encoding.UTF8.GetBytes(UnreadableEnumFile);
        File.WriteAllBytes(SettingsPath, file);
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);
        var reads = 0;
        var locked = true;
        store.ReadForTest = path => ++reads == 1 || !locked ? File.ReadAllBytes(path) : throw new IOException("locked");

        Assert.Equal(SettingsStoreTests.Mood.Calm, store.Section<WithEnum>().Settings.Mood);
        Assert.Empty(Copies());
        Assert.Contains(
            $"Settings section 'withEnum' of '{SettingsPath}' is unreadable and the file could not be kept as a copy; the section runs on defaults and saves are refused until the copy is written.",
            logger.Warnings
        );

        store.Save();

        Assert.Equal(file, File.ReadAllBytes(SettingsPath));
        var failure = Assert.Single(failures);
        Assert.IsType<IOException>(failure.Exception);
        Assert.Equal(E2, failure.Exception.Message);

        locked = false;
        store.Section<Prefs>().Settings.Count = 6;
        store.Save();

        Assert.Single(failures);
        Assert.Equal(file, File.ReadAllBytes(CopyOf(file)));
        var reloaded = NewStore();
        Assert.Equal("ok", reloaded.Section<Prefs>().Settings.Name);
        Assert.Equal(6, reloaded.Section<Prefs>().Settings.Count);
    }

    [Theory]
    [InlineData("io")]
    [InlineData("access")]
    public void A_file_that_cannot_be_read_is_never_replaced(string kind)
    {
        SaveName("before");
        var before = File.ReadAllBytes(SettingsPath);
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);
        var reads = 0;
        store.ReadForTest = _ =>
        {
            reads++;
            throw kind == "io" ? new IOException("locked") : new UnauthorizedAccessException("denied");
        };

        Assert.Equal("", store.Section<Prefs>().Settings.Name);
        Assert.Equal(3, reads);
        Assert.Equal(
            [$"Settings file unreadable ({SettingsPath}); using defaults, and every save is refused until the next start."],
            logger.Warnings
        );

        store.Section<Prefs>().Settings.Name = "after";
        store.Save();
        store.Save();

        Assert.Equal(2, failures.Count);
        Assert.All(
            failures,
            f =>
            {
                Assert.IsType<IOException>(f.Exception);
                Assert.Equal(
                    $"Settings file '{SettingsPath}' was not read when the store loaded, so it is not replaced.",
                    f.Exception.Message
                );
            }
        );
        Assert.Equal(before, File.ReadAllBytes(SettingsPath));
        Assert.Empty(Copies());
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public void A_read_that_fails_once_loads_the_file()
    {
        SaveName("before");
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = SaveFailures(store);
        var reads = 0;
        store.ReadForTest = path => ++reads == 1 ? throw new IOException("locked") : File.ReadAllBytes(path);

        Assert.Equal("before", store.Section<Prefs>().Settings.Name);
        Assert.Empty(logger.Warnings);

        store.Section<Prefs>().Settings.Name = "after";
        store.Save();

        Assert.Empty(failures);
        Assert.Equal("after", ReadName());
    }
}
