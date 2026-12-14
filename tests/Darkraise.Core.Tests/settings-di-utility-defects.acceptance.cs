using System.Diagnostics;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Helpers;
using Darkraise.Logging;
using Darkraise.Settings;

namespace Darkraise.Tests;

// Acceptance tests for the settings, DI and utility defects design (A1 to A34), written from the spec's acceptance text.

internal sealed class AcceptancePrefs
{
    public string Name { get; set; } = "";
    public int Count { get; set; }
}

internal sealed class AcceptanceOther
{
    public bool Flag { get; set; }
}

[JsonSerializable(typeof(AcceptancePrefs))]
[JsonSerializable(typeof(AcceptanceOther))]
internal sealed partial class SettingsDiUtilityDefectsJsonContext : JsonSerializerContext;

internal sealed class AcceptanceEvents
{
    private readonly List<string> _events = [];

    public void Add(string name)
    {
        lock (_events)
            _events.Add(name);
    }

    public string[] Snapshot()
    {
        lock (_events)
            return [.. _events];
    }
}

internal static class SettingsDiUtilityDefectsSupport
{
    public static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    public static Task Bounded(Task task) => task.WaitAsync(Bound);

    public static Task<T> Bounded<T>(Task<T> task) => task.WaitAsync(Bound);

    // For checks that something did not happen: lets the thread pool run what is queued and a real moment pass.
    public static async Task Settle()
    {
        for (var i = 0; i < 20; i++)
            await Task.Run(() => { });
        await Task.Delay(30);
    }

    // Moves the manual clock until the signal completes; each step is a whole interval, bounded in real time.
    public static async Task AdvanceUntil(ManualClock clock, Task signal, TimeSpan step)
    {
        var watch = Stopwatch.StartNew();
        while (!signal.IsCompleted)
        {
            if (watch.Elapsed > Bound)
                throw new TimeoutException("The signal did not complete while the clock advanced.");
            clock.Advance(step);
            await Task.Delay(1);
        }
    }
}

public sealed class SettingsDiUtilityDefectsAcceptanceSettingsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dracc_settings_" + Guid.NewGuid().ToString("N"));

    public SettingsDiUtilityDefectsAcceptanceSettingsTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch { }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private sealed class RecordingLogger : ISimpleLogger
    {
        private readonly List<string> _warnings = [];

        public string CategoryName => "acceptance";

        public string[] Warnings
        {
            get
            {
                lock (_warnings)
                    return [.. _warnings];
            }
        }

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (level != LogLevel.Warning)
                return;
            lock (_warnings)
                _warnings.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }

    private SettingsStore NewStore(ISimpleLogger? logger = null, string? path = null) =>
        new(
            new SettingsOptions
            {
                FilePath = path ?? SettingsPath,
                TypeInfoResolver = SettingsDiUtilityDefectsJsonContext.Default,
            },
            logger
        );

    private static List<SettingsSaveFailedEventArgs> Failures(SettingsStore store)
    {
        var failures = new List<SettingsSaveFailedEventArgs>();
        store.SaveFailed += (_, e) => failures.Add(e);
        return failures;
    }

    private string[] TemporaryFiles() => Directory.GetFiles(_dir, "*.tmp", SearchOption.AllDirectories);

    private string[] Copies() => Directory.GetFiles(_dir, "settings.json.corrupted-*", SearchOption.AllDirectories);

    private static string Hash16(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes))[..16];

    private static JsonObject ParseWithBom(byte[] bytes)
    {
        Assert.True(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF);
        return (JsonObject)JsonNode.Parse(Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3))!;
    }

    private void WriteValid(string name = "old", int count = 1) =>
        File.WriteAllText(SettingsPath, $$$"""{"prefs":{"name":"{{{name}}}","count":{{{count}}}}}""");

    [Fact]
    public void a1_save_writes_every_section_with_a_byte_order_mark_and_leaves_no_temporary_file()
    {
        var store = NewStore();
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "alpha";
        store.Section<AcceptanceOther>("other").Settings.Flag = true;

        store.Save();

        var document = ParseWithBom(File.ReadAllBytes(SettingsPath));
        Assert.Equal("alpha", (string)document["prefs"]!["name"]!);
        Assert.True((bool)document["other"]!["flag"]!);
        Assert.Empty(Directory.GetFiles(_dir, "settings.json.*.tmp"));
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public void a2_a_handle_opened_before_a_save_still_reads_the_previous_content()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "a handle without delete sharing refuses the rename on Windows");
        WriteValid("old", 1);
        var before = File.ReadAllBytes(SettingsPath);
        var store = NewStore();
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "a-much-longer-new-name-than-the-old-one";

        using var held = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        store.Save();

        var viaHandle = new byte[before.Length + 1024];
        held.Position = 0;
        var read = held.Read(viaHandle, 0, viaHandle.Length);
        Assert.Equal(before, viaHandle[..read]);
        Assert.NotEqual(before, File.ReadAllBytes(SettingsPath));
    }

    [Theory]
    [InlineData("io")]
    [InlineData("unauthorized")]
    public void a3_a_move_that_fails_once_then_succeeds_lands_the_save(string kind)
    {
        WriteValid();
        var logger = new RecordingLogger();
        var calls = 0;
        var store = NewStore(logger);
        store.MoveForTest = (temporary, target) =>
        {
            if (calls++ == 0)
                throw kind == "io" ? new IOException("refused") : new UnauthorizedAccessException("refused");
            File.Move(temporary, target, overwrite: true);
        };
        var failures = Failures(store);
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "new";

        store.Save();

        Assert.Equal(2, calls);
        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
        Assert.Empty(failures);
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public void a3_a_move_refused_on_every_attempt_writes_in_place_with_one_warning()
    {
        WriteValid();
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        store.MoveForTest = (_, _) => throw new IOException("refused");
        var failures = Failures(store);
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "new";

        store.Save();

        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
        Assert.Empty(failures);
        Assert.Empty(TemporaryFiles());
        Assert.Single(logger.Warnings, w => w.Contains("in place", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void a3_a_temporary_file_that_cannot_be_created_writes_in_place_with_one_warning()
    {
        WriteValid();
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        store.CreateTemporaryForTest = _ => throw new IOException("no new files");
        var failures = Failures(store);
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "new";

        store.Save();

        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
        Assert.Empty(failures);
        Assert.Empty(TemporaryFiles());
        Assert.Single(logger.Warnings, w => w.Contains("in place", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("move")]
    [InlineData("create")]
    public void a3_when_the_in_place_write_fails_as_well_save_does_not_throw_and_raises_save_failed_once(string refusal)
    {
        // A directory under the file's name: the in-place write cannot succeed for any user, root included.
        Directory.CreateDirectory(SettingsPath);
        var store = NewStore();
        if (refusal == "move")
            store.MoveForTest = (_, _) => throw new IOException("refused");
        else
            store.CreateTemporaryForTest = _ => throw new IOException("no new files");
        var failures = Failures(store);
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "new";

        store.Save();

        Assert.Single(failures);
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public void a3_a_temporary_file_that_cannot_be_written_fails_the_save_and_keeps_the_old_bytes()
    {
        WriteValid();
        var before = File.ReadAllBytes(SettingsPath);
        var store = NewStore();
        store.WriteTemporaryForTest = (_, _) => throw new IOException("disk full");
        var failures = Failures(store);
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "new";

        store.Save();

        Assert.Single(failures);
        Assert.Empty(TemporaryFiles());
        Assert.Equal(before, File.ReadAllBytes(SettingsPath));
    }

    [Fact]
    public void a4_a_save_made_while_a_reader_holds_the_file_lands_once_the_reader_closes()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "only Windows refuses a rename over a file another handle holds");
        WriteValid();
        var store = NewStore();
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "new";
        var reader = new FileStream(SettingsPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            store.SaveRefusedForTest = _ => reader.Dispose();
            var failures = Failures(store);

            store.Save();

            Assert.Empty(failures);
        }
        finally
        {
            reader.Dispose();
        }

        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
    }

    [Fact]
    public void a5_a_symbolic_link_stays_a_link_and_its_target_holds_the_new_content()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "creating a symbolic link needs a privilege on Windows");
        var real = Path.Combine(_dir, "real");
        Directory.CreateDirectory(real);
        var target = Path.Combine(real, "target.json");
        File.WriteAllText(target, """{"prefs":{"name":"old","count":1}}""");
        File.CreateSymbolicLink(SettingsPath, target);
        var store = NewStore();
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "through-the-link";

        store.Save();

        Assert.NotNull(new FileInfo(SettingsPath).LinkTarget);
        Assert.Equal("through-the-link", (string)ParseWithBom(File.ReadAllBytes(target))["prefs"]!["name"]!);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void a6_owner_only_permission_bits_survive_a_save_and_are_given_to_the_kept_copy()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permission bits");
        const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        WriteValid();
        File.SetUnixFileMode(SettingsPath, OwnerOnly);
        var store = NewStore();
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "new";

        store.Save();

        Assert.Equal(OwnerOnly, File.GetUnixFileMode(SettingsPath));

        File.WriteAllText(SettingsPath, "this is not json {");
        File.SetUnixFileMode(SettingsPath, OwnerOnly);
        NewStore().Section<AcceptancePrefs>("prefs");

        var copy = Assert.Single(Copies());
        Assert.Equal(OwnerOnly, File.GetUnixFileMode(copy));
    }

    [Theory]
    [InlineData("this is not json {")]
    [InlineData("")]
    [InlineData("[1,2,3]")]
    [InlineData("42")]
    public void a7_an_unreadable_file_loads_as_defaults_and_is_kept_byte_for_byte(string content)
    {
        File.WriteAllText(SettingsPath, content);
        var bytes = File.ReadAllBytes(SettingsPath);
        var logger = new RecordingLogger();
        var store = NewStore(logger);

        var prefs = store.Section<AcceptancePrefs>("prefs");

        Assert.Equal("", prefs.Settings.Name);
        Assert.Equal(0, prefs.Settings.Count);
        var copy = Assert.Single(Copies());
        Assert.Equal(SettingsPath + ".corrupted-" + Hash16(bytes), copy);
        Assert.Equal(bytes, File.ReadAllBytes(copy));
        Assert.Contains(
            logger.Warnings,
            w =>
                w.Replace(copy, "", StringComparison.Ordinal).Contains(SettingsPath, StringComparison.Ordinal)
                && w.Contains(copy, StringComparison.Ordinal)
        );

        prefs.Settings.Name = "new";
        store.Save();

        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
        Assert.Equal(bytes, File.ReadAllBytes(copy));
        Assert.Single(Copies());
    }

    [Fact]
    public void a8_loading_the_same_unreadable_file_twice_leaves_one_copy()
    {
        File.WriteAllText(SettingsPath, "this is not json {");

        NewStore().Section<AcceptancePrefs>("prefs");
        NewStore().Section<AcceptancePrefs>("prefs");

        Assert.Single(Copies());
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public void a8_a_readable_file_and_a_missing_file_leave_no_copy()
    {
        WriteValid();
        NewStore().Section<AcceptancePrefs>("prefs");
        File.Delete(SettingsPath);
        var store = NewStore();
        store.Section<AcceptancePrefs>("prefs");
        store.Save();

        Assert.Empty(Copies());
    }

    [Fact]
    public void a8_an_unreadable_old_file_beside_the_executable_leaves_no_copy_and_is_not_changed()
    {
        var baseDirectory = Path.Combine(_dir, "base");
        var userRoot = Path.Combine(_dir, "roaming");
        Directory.CreateDirectory(baseDirectory);
        Directory.CreateDirectory(userRoot);
        var old = Path.Combine(baseDirectory, "settings.json");
        File.WriteAllText(old, "this is not json {");
        var bytes = File.ReadAllBytes(old);
        var store = new SettingsStore(
            new SettingsOptions
            {
                UserFolderName = "AcceptanceApp",
                TypeInfoResolver = SettingsDiUtilityDefectsJsonContext.Default,
            }
        )
        {
            BaseDirectoryForTest = baseDirectory,
            UserDataRootForTest = userRoot,
        };

        var prefs = store.Section<AcceptancePrefs>("prefs");
        prefs.Settings.Name = "new";
        store.Save();

        Assert.Empty(Copies());
        Assert.Equal(bytes, File.ReadAllBytes(old));
        Assert.True(File.Exists(Path.Combine(userRoot, "AcceptanceApp", "settings.json")));
    }

    [Fact]
    public void a9_a_copy_that_cannot_be_written_stops_saves_until_it_can()
    {
        var bytes = Encoding.UTF8.GetBytes("this is not json {");
        File.WriteAllBytes(SettingsPath, bytes);
        // A directory where the copy's name would go makes the copy fail for any user, root included.
        var hash = Hash16(bytes);
        var blockers = new[] { SettingsPath + ".corrupted-" + hash, SettingsPath + ".corrupted-" + hash.ToUpperInvariant() };
        foreach (var blocker in blockers.Distinct())
            Directory.CreateDirectory(blocker);
        var logger = new RecordingLogger();
        var store = NewStore(logger);
        var failures = Failures(store);

        var prefs = store.Section<AcceptancePrefs>("prefs");

        Assert.Equal("", prefs.Settings.Name);
        Assert.Contains(logger.Warnings, w => w.Contains("could not be kept", StringComparison.OrdinalIgnoreCase));

        prefs.Settings.Name = "new";
        store.Save();

        Assert.Equal(bytes, File.ReadAllBytes(SettingsPath));
        var failure = Assert.Single(failures);
        Assert.IsAssignableFrom<IOException>(failure.Exception);

        // Both spellings can refer to the same directory on a case-insensitive volume.
        foreach (var blocker in blockers)
        {
            if (Directory.Exists(blocker))
                Directory.Delete(blocker);
        }
        store.Save();

        var copy = Assert.Single(Copies());
        Assert.Equal(bytes, File.ReadAllBytes(copy));
        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
        Assert.Single(failures);
    }

    [Fact]
    public void a31_a_file_with_one_unreadable_section_is_kept_and_loads_the_other_sections()
    {
        File.WriteAllText(SettingsPath, """{"prefs":{"name":5,"count":"x"},"other":{"flag":true}}""");
        var bytes = File.ReadAllBytes(SettingsPath);
        var store = NewStore();

        var prefs = store.Section<AcceptancePrefs>("prefs");
        var other = store.Section<AcceptanceOther>("other");

        Assert.Equal("", prefs.Settings.Name);
        Assert.Equal(0, prefs.Settings.Count);
        Assert.True(other.Settings.Flag);
        var copy = Assert.Single(Copies());
        Assert.Equal(SettingsPath + ".corrupted-" + Hash16(bytes), copy);
        Assert.Equal(bytes, File.ReadAllBytes(copy));

        prefs.Settings.Name = "new";
        store.Save();

        Assert.Equal(bytes, File.ReadAllBytes(copy));
        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
    }

    [Fact]
    public void a31_when_the_file_cannot_be_read_at_that_moment_saves_are_refused_until_the_copy_is_written()
    {
        File.WriteAllText(SettingsPath, """{"prefs":{"name":5,"count":"x"},"other":{"flag":true}}""");
        var bytes = File.ReadAllBytes(SettingsPath);
        var store = NewStore();
        var failures = Failures(store);
        var other = store.Section<AcceptanceOther>("other");
        Assert.True(other.Settings.Flag);

        store.ReadForTest = _ => throw new IOException("unreadable now");
        var prefs = store.Section<AcceptancePrefs>("prefs");
        prefs.Settings.Name = "new";
        store.Save();

        Assert.Equal(bytes, File.ReadAllBytes(SettingsPath));
        Assert.Empty(Copies());
        Assert.Single(failures);

        store.ReadForTest = null;
        store.Save();

        var copy = Assert.Single(Copies());
        Assert.Equal(bytes, File.ReadAllBytes(copy));
        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
        Assert.Single(failures);
    }

    [Fact]
    public void a32_a_first_read_that_fails_on_all_three_attempts_refuses_every_save()
    {
        WriteValid("old", 7);
        var bytes = File.ReadAllBytes(SettingsPath);
        var reads = 0;
        var store = NewStore();
        store.ReadForTest = _ =>
        {
            reads++;
            throw new IOException("unreadable");
        };
        var failures = Failures(store);

        var prefs = store.Section<AcceptancePrefs>("prefs");

        Assert.Equal(3, reads);
        Assert.Equal("", prefs.Settings.Name);
        prefs.Settings.Name = "new";
        store.Save();
        store.Save();

        Assert.Equal(bytes, File.ReadAllBytes(SettingsPath));
        Assert.Equal(2, failures.Count);
        Assert.All(failures, f => Assert.IsAssignableFrom<IOException>(f.Exception));
        Assert.All(failures, f => Assert.Contains("not read", f.Exception.Message, StringComparison.OrdinalIgnoreCase));
        Assert.Empty(TemporaryFiles());
    }

    [Fact]
    public void a32_a_read_that_fails_once_and_then_succeeds_loads_the_file_and_saves_land()
    {
        WriteValid("old", 7);
        var reads = 0;
        var store = NewStore();
        store.ReadForTest = path => reads++ == 0 ? throw new IOException("passing refusal") : File.ReadAllBytes(path);
        var failures = Failures(store);

        var prefs = store.Section<AcceptancePrefs>("prefs");

        Assert.Equal("old", prefs.Settings.Name);
        Assert.Equal(7, prefs.Settings.Count);
        prefs.Settings.Name = "new";
        store.Save();

        Assert.Empty(failures);
        Assert.Equal("new", (string)ParseWithBom(File.ReadAllBytes(SettingsPath))["prefs"]!["name"]!);
    }

    [Fact]
    [UnsupportedOSPlatform("windows")]
    public void a34_a_save_over_a_file_without_write_permission_writes_nothing()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unix permission bits");
        Assert.SkipWhen(
            Environment.IsPrivilegedProcess,
            "a privileged process can open any file for writing, so the permission refuses nothing"
        );
        WriteValid();
        var before = File.ReadAllBytes(SettingsPath);
        const UnixFileMode ReadOnly = UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead;
        File.SetUnixFileMode(SettingsPath, ReadOnly);
        var store = NewStore();
        var failures = Failures(store);
        store.Section<AcceptancePrefs>("prefs").Settings.Name = "new";

        store.Save();

        Assert.Equal(before, File.ReadAllBytes(SettingsPath));
        Assert.Equal(ReadOnly, File.GetUnixFileMode(SettingsPath));
        Assert.Empty(TemporaryFiles());
        Assert.Single(failures);
    }
}

public sealed class SettingsDiUtilityDefectsAcceptanceDependencyInjectionTests
{
    private sealed class Dependency;

    private sealed class Target
    {
        public Target() { }

        public Target(Dependency dependency) => Dependency = dependency;

        public Dependency? Dependency { get; }
    }

    private sealed class Second;

    private sealed class First(Second? second)
    {
        public Second? Second { get; } = second;
    }

    private sealed class Counted;

    private sealed class Left(Right right)
    {
        public Right Right { get; } = right;
    }

    private sealed class Right(Left left)
    {
        public Left Left { get; } = left;
    }

    private sealed class Flaky;

    [Fact]
    public void a10_a_container_without_the_dependency_does_not_use_the_constructor_another_container_chose()
    {
        using var with = new ServiceContainer();
        with.AddSingleton<Dependency, Dependency>();
        with.AddTransient<Target, Target>();
        using var without = new ServiceContainer();
        without.AddTransient<Target, Target>();

        Assert.NotNull(with.GetRequiredService<Target>().Dependency);
        Assert.Null(without.GetRequiredService<Target>().Dependency);
    }

    [Fact]
    public void a10_in_the_opposite_order_the_container_with_the_dependency_still_receives_it()
    {
        using var without = new ServiceContainer();
        without.AddTransient<Target, Target>();
        using var with = new ServiceContainer();
        with.AddSingleton<Dependency, Dependency>();
        with.AddTransient<Target, Target>();

        Assert.Null(without.GetRequiredService<Target>().Dependency);
        Assert.NotNull(with.GetRequiredService<Target>().Dependency);
    }

    [Fact]
    public void a11_one_container_builds_the_type_differently_once_the_dependency_is_registered()
    {
        using var container = new ServiceContainer();
        container.AddTransient<Target, Target>();

        Assert.Null(container.GetRequiredService<Target>().Dependency);

        container.AddSingleton<Dependency, Dependency>();

        Assert.NotNull(container.GetRequiredService<Target>().Dependency);
    }

    [Fact]
    public void a12_a_scoped_factory_can_wait_for_another_thread_that_resolves_a_different_scoped_service()
    {
        using var container = new ServiceContainer();
        bool? finishedWhileFactoryRuns = null;
        container.AddScoped<Second, Second>();
        container.AddScoped(resolver =>
        {
            var other = Task.Run(() => resolver.GetRequiredService<Second>());
            finishedWhileFactoryRuns = other.Wait(SettingsDiUtilityDefectsSupport.Bound);
            return new First(finishedWhileFactoryRuns == true ? other.Result : null);
        });
        using var scope = container.CreateScope();

        var first = scope.Resolver.GetRequiredService<First>();

        Assert.True(finishedWhileFactoryRuns);
        Assert.NotNull(first.Second);
        Assert.Same(scope.Resolver.GetRequiredService<Second>(), first.Second);
    }

    [Fact]
    public void a13_sixteen_threads_resolving_one_scoped_service_share_one_instance()
    {
        using var container = new ServiceContainer();
        var created = 0;
        container.AddScoped(_ =>
        {
            Interlocked.Increment(ref created);
            Thread.SpinWait(200_000);
            return new Counted();
        });
        using var scope = container.CreateScope();
        using var start = new ManualResetEventSlim();
        var results = new Counted?[16];
        var threads = Enumerable
            .Range(0, results.Length)
            .Select(index =>
            {
                var thread = new Thread(() =>
                {
                    start.Wait();
                    results[index] = scope.Resolver.GetRequiredService<Counted>();
                });
                thread.Start();
                return thread;
            })
            .ToArray();

        start.Set();
        foreach (var thread in threads)
            Assert.True(thread.Join(SettingsDiUtilityDefectsSupport.Bound));

        Assert.Equal(1, created);
        Assert.NotNull(results[0]);
        Assert.All(results, result => Assert.Same(results[0], result));
    }

    [Fact]
    public void a14_a_scoped_cycle_on_one_thread_throws_a_circular_dependency_error()
    {
        using var container = new ServiceContainer();
        container.AddScoped<Left, Left>();
        container.AddScoped<Right, Right>();
        using var scope = container.CreateScope();

        var error = Assert.Throws<InvalidOperationException>(() => scope.Resolver.GetRequiredService<Left>());

        Assert.Contains("Circular dependency detected", error.Message);
    }

    [Fact]
    public void a14_a_scoped_factory_that_throws_caches_nothing()
    {
        using var container = new ServiceContainer();
        var calls = 0;
        container.AddScoped<Flaky>(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("first call fails");
            return new Flaky();
        });
        using var scope = container.CreateScope();

        Assert.Throws<InvalidOperationException>(() => scope.Resolver.GetRequiredService<Flaky>());
        var second = scope.Resolver.GetRequiredService<Flaky>();

        Assert.Equal(2, calls);
        Assert.Same(second, scope.Resolver.GetRequiredService<Flaky>());
        Assert.Equal(2, calls);
    }
}

public sealed class SettingsDiUtilityDefectsAcceptanceDebounceTests
{
    private const int IntervalMilliseconds = 100;
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(IntervalMilliseconds);

    private sealed class Probe(string name, int result, AcceptanceEvents events, bool gated = false, bool throws = false)
    {
        private int _calls;

        public int Calls => Volatile.Read(ref _calls);

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<int> Run()
        {
            Interlocked.Increment(ref _calls);
            events.Add(name + "-start");
            Started.TrySetResult();
            if (gated)
                await Gate.Task.WaitAsync(SettingsDiUtilityDefectsSupport.Bound);
            events.Add(name + "-end");
            if (throws)
                throw new InvalidOperationException(name);
            return result;
        }
    }

    private static Task Advance(ManualClock clock, Task signal) =>
        SettingsDiUtilityDefectsSupport.AdvanceUntil(clock, signal, Interval);

    private static Task Settle() => SettingsDiUtilityDefectsSupport.Settle();

    private static Task<T> Bounded<T>(Task<T> task) => SettingsDiUtilityDefectsSupport.Bounded(task);

    [Fact]
    public async Task a15_calls_within_the_interval_run_the_last_function_once_after_the_interval_since_the_last_call()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var one = new Probe("1", 1, events);
        var two = new Probe("2", 2, events);
        var three = new Probe("3", 3, events);

        var first = dispatcher.DebounceAsync(one.Run);
        await Settle();
        clock.Advance(TimeSpan.FromMilliseconds(60));
        var second = dispatcher.DebounceAsync(two.Run);
        await Settle();
        clock.Advance(TimeSpan.FromMilliseconds(60));
        var third = dispatcher.DebounceAsync(three.Run);
        await Settle();
        clock.Advance(TimeSpan.FromMilliseconds(99));
        await Settle();

        Assert.False(third.IsCompleted);
        Assert.Equal(0, three.Calls);

        await Advance(clock, third);

        Assert.Equal(3, await Bounded(first));
        Assert.Equal(3, await Bounded(second));
        Assert.Equal(3, await Bounded(third));
        Assert.Same(first, second);
        Assert.Same(second, third);
        Assert.Equal(0, one.Calls);
        Assert.Equal(0, two.Calls);
        Assert.Equal(1, three.Calls);

        clock.Advance(Interval * 5);
        await Settle();
        Assert.Equal(1, three.Calls);
    }

    [Fact]
    public async Task a16_a_call_made_while_an_action_runs_gets_its_own_task_and_runs_after_the_action_and_its_interval()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var running = new Probe("A", 1, events, gated: true);
        var late = new Probe("B", 2, events);

        var runningTask = dispatcher.DebounceAsync(running.Run);
        await Advance(clock, running.Started.Task);
        var lateTask = dispatcher.DebounceAsync(late.Run);
        Assert.NotSame(runningTask, lateTask);
        await Settle();
        clock.Advance(Interval - TimeSpan.FromMilliseconds(1));
        await Settle();
        running.Gate.SetResult();
        Assert.Equal(1, await Bounded(runningTask));
        await Settle();

        Assert.Equal(0, late.Calls);

        await Advance(clock, lateTask);

        Assert.Equal(2, await Bounded(lateTask));
        Assert.Equal(["A-start", "A-end", "B-start", "B-end"], events.Snapshot());
    }

    [Fact]
    public async Task a16_the_same_holds_through_debounce_of_an_action()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var startedA = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gateA = new ManualResetEventSlim();
        var ranB = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        dispatcher.Debounce(() =>
        {
            events.Add("A-start");
            startedA.TrySetResult();
            gateA.Wait(SettingsDiUtilityDefectsSupport.Bound);
            events.Add("A-end");
        });
        await Advance(clock, startedA.Task);
        dispatcher.Debounce(() =>
        {
            events.Add("B");
            ranB.TrySetResult();
        });
        await Settle();
        clock.Advance(Interval * 3);
        await Settle();
        Assert.Equal(["A-start"], events.Snapshot());
        gateA.Set();
        await Advance(clock, ranB.Task);

        Assert.Equal(["A-start", "A-end", "B"], events.Snapshot());
        gateA.Dispose();
    }

    [Fact]
    public async Task a17_a_late_function_does_not_start_before_the_running_action_ends_however_long_it_runs()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var running = new Probe("A", 1, events, gated: true);
        var late = new Probe("B", 2, events);

        var runningTask = dispatcher.DebounceAsync(running.Run);
        await Advance(clock, running.Started.Task);
        var lateTask = dispatcher.DebounceAsync(late.Run);
        await Settle();
        for (var i = 0; i < 10; i++)
        {
            clock.Advance(Interval);
            await Settle();
        }

        Assert.Equal(0, late.Calls);
        Assert.Equal(["A-start"], events.Snapshot());

        running.Gate.SetResult();
        await Bounded(runningTask);
        await Advance(clock, lateTask);

        Assert.Equal(["A-start", "A-end", "B-start", "B-end"], events.Snapshot());
    }

    [Fact]
    public async Task a18_several_calls_during_a_running_action_lead_to_one_run_of_the_last_function()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var running = new Probe("A", 1, events, gated: true);
        var one = new Probe("B1", 11, events);
        var two = new Probe("B2", 12, events);
        var three = new Probe("B3", 13, events);

        var runningTask = dispatcher.DebounceAsync(running.Run);
        await Advance(clock, running.Started.Task);
        var lateOne = dispatcher.DebounceAsync(one.Run);
        await Settle();
        var lateTwo = dispatcher.DebounceAsync(two.Run);
        await Settle();
        var lateThree = dispatcher.DebounceAsync(three.Run);
        await Settle();
        running.Gate.SetResult();
        await Bounded(runningTask);
        await Advance(clock, lateThree);

        Assert.Equal(13, await Bounded(lateOne));
        Assert.Equal(13, await Bounded(lateTwo));
        Assert.Equal(13, await Bounded(lateThree));
        clock.Advance(Interval * 5);
        await Settle();

        Assert.Equal(0, one.Calls);
        Assert.Equal(0, two.Calls);
        Assert.Equal(1, three.Calls);
        Assert.Equal(["A-start", "A-end", "B3-start", "B3-end"], events.Snapshot());
    }

    [Fact]
    public async Task a19_cancelling_the_latest_callers_token_cancels_every_caller_of_the_cycle_and_the_function_never_runs()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var one = new Probe("1", 1, events);
        var two = new Probe("2", 2, events);
        var next = new Probe("3", 3, events);
        using var latest = new CancellationTokenSource();

        var first = dispatcher.DebounceAsync(one.Run);
        await Settle();
        var second = dispatcher.DebounceAsync(two.Run, latest.Token);
        await Settle();
        latest.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(first));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(second));
        Assert.True(first.IsCanceled);
        Assert.True(second.IsCanceled);

        var after = dispatcher.DebounceAsync(next.Run);
        await Advance(clock, after);

        Assert.Equal(3, await Bounded(after));
        Assert.Equal(0, one.Calls);
        Assert.Equal(0, two.Calls);
        Assert.Equal(1, next.Calls);
    }

    [Fact]
    public async Task a20_cancelling_a_replaced_callers_token_cancels_only_that_caller()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var one = new Probe("1", 1, events);
        var two = new Probe("2", 2, events);
        using var replaced = new CancellationTokenSource();
        using var latest = new CancellationTokenSource();

        var first = dispatcher.DebounceAsync(one.Run, replaced.Token);
        await Settle();
        var second = dispatcher.DebounceAsync(two.Run, latest.Token);
        await Settle();
        replaced.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(first));
        Assert.False(second.IsCompleted);

        await Advance(clock, second);

        Assert.Equal(2, await Bounded(second));
        Assert.Equal(0, one.Calls);
        Assert.Equal(1, two.Calls);
    }

    [Fact]
    public async Task a21_a_call_with_an_already_cancelled_token_is_cancelled_and_a_pending_function_still_runs()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var pending = new Probe("1", 1, events);
        var refused = new Probe("2", 2, events);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        var first = dispatcher.DebounceAsync(pending.Run);
        await Settle();
        var second = dispatcher.DebounceAsync(refused.Run, cancelled.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(second));
        await Advance(clock, first);

        Assert.Equal(1, await Bounded(first));
        Assert.Equal(1, pending.Calls);
        Assert.Equal(0, refused.Calls);
    }

    [Fact]
    public async Task a22_a_function_that_throws_faults_its_callers_and_the_next_call_still_runs()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var failing = new Probe("F", 1, events, throws: true);
        var next = new Probe("N", 2, events);

        var first = dispatcher.DebounceAsync(failing.Run);
        var second = dispatcher.DebounceAsync(failing.Run);
        await Advance(clock, second);

        await Assert.ThrowsAsync<InvalidOperationException>(() => Bounded(first));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Bounded(second));

        var after = dispatcher.DebounceAsync(next.Run);
        await Advance(clock, after);

        Assert.Equal(2, await Bounded(after));
    }

    [Fact]
    public async Task a22_a_call_made_while_a_throwing_function_runs_still_runs()
    {
        var clock = new ManualClock();
        var dispatcher = new DebounceDispatcher<int>(IntervalMilliseconds, clock);
        var events = new AcceptanceEvents();
        var failing = new Probe("F", 1, events, gated: true, throws: true);
        var late = new Probe("L", 2, events);

        var first = dispatcher.DebounceAsync(failing.Run);
        await Advance(clock, failing.Started.Task);
        var second = dispatcher.DebounceAsync(late.Run);
        await Settle();
        failing.Gate.SetResult();

        await Assert.ThrowsAsync<InvalidOperationException>(() => Bounded(first));
        await Advance(clock, second);

        Assert.Equal(2, await Bounded(second));
        Assert.Equal(["F-start", "F-end", "L-start", "L-end"], events.Snapshot());
    }
}

public sealed class SettingsDiUtilityDefectsAcceptancePauseTests
{
    private static Task Bounded(Task task) => SettingsDiUtilityDefectsSupport.Bounded(task);

    private static Task Settle() => SettingsDiUtilityDefectsSupport.Settle();

    [Fact]
    public async Task a23_pause_completes_when_resume_comes_before_any_worker_waits()
    {
        var source = new PauseTokenSource();

        var pause = source.PauseAsync();
        Assert.False(pause.IsCompleted);
        source.Resume();
        await Bounded(pause);

        Assert.True(pause.IsCompletedSuccessfully);

        var again = source.PauseAsync();
        await Settle();
        Assert.False(again.IsCompleted);

        var wait = source.Token.WaitForResumeAsync();
        await Bounded(again);
        Assert.True(again.IsCompletedSuccessfully);
        Assert.False(wait.IsCompleted);
        source.Resume();
        await Bounded(wait);
    }

    [Fact]
    public async Task a24_while_paused_a_cancelled_token_cancels_the_wait_with_that_token()
    {
        var source = new PauseTokenSource();
        using var cancellation = new CancellationTokenSource();
        var pause = source.PauseAsync();
        var wait = source.Token.WaitForResumeAsync(cancellation.Token);
        await Bounded(pause);
        Assert.False(wait.IsCompleted);

        cancellation.Cancel();

        var error = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(wait));
        Assert.Equal(cancellation.Token, error.CancellationToken);
        Assert.True(wait.IsCanceled);
    }

    [Fact]
    public async Task a24_while_paused_a_wait_with_a_cancelled_token_is_cancelled_at_once_and_acknowledges_nothing()
    {
        var source = new PauseTokenSource();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var pause = source.PauseAsync();

        var wait = source.Token.WaitForResumeAsync(cancelled.Token);

        Assert.True(wait.IsCanceled);
        await Settle();
        Assert.False(pause.IsCompleted);
        source.Resume();
        await Bounded(pause);
    }

    [Fact]
    public async Task a24_on_a_source_that_is_not_paused_a_cancelled_token_is_cancelled_and_any_other_is_completed()
    {
        var source = new PauseTokenSource();
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        using var live = new CancellationTokenSource();

        var refused = source.Token.WaitForResumeAsync(cancelled.Token);
        var accepted = source.Token.WaitForResumeAsync(live.Token);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(refused));
        Assert.True(refused.IsCanceled);
        Assert.True(accepted.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task a25_cancelling_during_a_pause_cancels_the_async_wait()
    {
        using var source = new InterruptionTokenSource();
        var pause = source.PauseAsync();
        var wait = source.Token.WaitForCancelOrPauseAsync();
        await Bounded(pause);
        Assert.False(wait.IsCompleted);

        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(wait));
        Assert.True(wait.IsCanceled);
        Assert.True(source.IsPaused);
    }

    [Fact]
    public async Task a25_cancelling_during_a_pause_makes_a_blocked_synchronous_wait_throw()
    {
        using var source = new InterruptionTokenSource();
        var token = source.Token;
        var pause = source.PauseAsync();
        var blocked = Task.Run(() => token.WaitForCancelOrPause());
        await Bounded(pause);
        Assert.False(blocked.IsCompleted);

        source.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(blocked));
        Assert.True(source.IsPaused);
    }

    [Fact]
    public async Task a25_cancelling_during_a_pause_makes_a_blocked_timed_wait_return()
    {
        using var source = new InterruptionTokenSource();
        var token = source.Token;
        var pause = source.PauseAsync();
        var blocked = Task.Run(() => token.Wait(5000));
        await Bounded(pause);
        Assert.False(blocked.IsCompleted);

        source.Cancel();

        await Bounded(blocked);
        Assert.True(blocked.IsCompletedSuccessfully);
        Assert.True(source.IsPaused);
    }

    [Fact]
    public async Task a26_a_cancelled_wait_releases_no_other_waiter_and_resume_releases_the_rest()
    {
        var source = new PauseTokenSource();
        using var cancelled = new CancellationTokenSource();
        using var kept = new CancellationTokenSource();
        var pause = source.PauseAsync();
        var leaving = source.Token.WaitForResumeAsync(cancelled.Token);
        var plain = source.Token.WaitForResumeAsync();
        var withToken = source.Token.WaitForResumeAsync(kept.Token);
        await Bounded(pause);

        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Bounded(leaving));
        await Settle();

        Assert.False(plain.IsCompleted);
        Assert.False(withToken.IsCompleted);

        source.Resume();

        await Bounded(plain);
        await Bounded(withToken);
        Assert.True(plain.IsCompletedSuccessfully);
        Assert.True(withToken.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task a27_the_interruption_tokens_wait_for_resume_ignores_a_cancel_and_ends_at_resume()
    {
        using var source = new InterruptionTokenSource();
        var pause = source.PauseAsync();
        var wait = source.Token.WaitForResumeAsync();
        await Bounded(pause);

        source.Cancel();
        await Settle();

        Assert.False(wait.IsCompleted);

        source.Resume();
        await Bounded(wait);
        Assert.True(wait.IsCompletedSuccessfully);
    }

    [Fact]
    public async Task a33_the_continuation_of_a_cancelled_wait_does_not_run_inside_cancel()
    {
        using var source = new InterruptionTokenSource();
        var pause = source.PauseAsync();
        var wait = source.Token.WaitForCancelOrPauseAsync();
        await Bounded(pause);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var continuation = wait.ContinueWith(
            _ =>
            {
                entered.TrySetResult(Environment.CurrentManagedThreadId);
                release.Wait(SettingsDiUtilityDefectsSupport.Bound);
            },
            TaskContinuationOptions.ExecuteSynchronously
        );
        var cancellingThread = 0;

        var cancel = Task.Factory.StartNew(
            () =>
            {
                cancellingThread = Environment.CurrentManagedThreadId;
                source.Cancel();
            },
            TaskCreationOptions.LongRunning
        );

        var continuationThread = await entered.Task.WaitAsync(SettingsDiUtilityDefectsSupport.Bound);
        await Bounded(cancel);

        Assert.False(continuation.IsCompleted);
        Assert.NotEqual(cancellingThread, continuationThread);

        release.Set();
        await Bounded(continuation);
    }
}

public sealed class SettingsDiUtilityDefectsAcceptancePathTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "dracc_path_" + Guid.NewGuid().ToString("N"));

    public SettingsDiUtilityDefectsAcceptancePathTests()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Source, "payload");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch { }
    }

    private string Source => Path.Combine(_dir, "source.txt");

    private string Missing => Path.Combine(_dir, "missing.txt");

    private string[] Snapshot() => Directory.GetFileSystemEntries(_dir, "*", SearchOption.AllDirectories).Order().ToArray();

    [Fact]
    public void a28_a_bare_file_name_is_copied_into_the_current_directory()
    {
        var name = "dracc_copy_" + Guid.NewGuid().ToString("N") + ".tmp";
        var copied = Path.Combine(Directory.GetCurrentDirectory(), name);
        try
        {
            PathHelper.CopyFileSafe(Source, name);

            Assert.True(File.Exists(copied));
            Assert.Equal("payload", File.ReadAllText(copied));
        }
        finally
        {
            File.Delete(copied);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void a29_an_empty_or_root_destination_throws_argument_exception_and_copies_nothing(bool sourceExists)
    {
        var source = sourceExists ? Source : Missing;
        var root = Path.GetPathRoot(Path.GetFullPath(_dir))!;
        var before = Snapshot();

        Assert.Throws<ArgumentException>(() => PathHelper.CopyFileSafe(source, ""));
        Assert.Throws<ArgumentException>(() => PathHelper.CopyFileSafe(source, root));
        Assert.Throws<ArgumentException>(() => PathHelper.CopyFileSafe(source, "", overwrite: true));
        Assert.Throws<ArgumentException>(() => PathHelper.CopyFileSafe(source, root, overwrite: true));

        Assert.Equal(before, Snapshot());
        Assert.False(File.Exists(Path.Combine(root, "source.txt")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void a29_a_null_destination_throws_argument_null_exception(bool sourceExists)
    {
        var source = sourceExists ? Source : Missing;

        Assert.Throws<ArgumentNullException>(() => PathHelper.CopyFileSafe(source, null!));
    }

    [Fact]
    public void a30_a_missing_source_returns_and_creates_nothing()
    {
        var destination = Path.Combine(_dir, "new-folder", "deeper", "copy.txt");
        var before = Snapshot();

        PathHelper.CopyFileSafe(Missing, destination);

        Assert.False(Directory.Exists(Path.Combine(_dir, "new-folder")));
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public void a30_the_destinations_missing_folders_are_created()
    {
        var destination = Path.Combine(_dir, "new-folder", "deeper", "copy.txt");

        PathHelper.CopyFileSafe(Source, destination);

        Assert.Equal("payload", File.ReadAllText(destination));
    }

    [Fact]
    public void a30_an_existing_destination_throws_io_exception_unless_overwrite_is_set()
    {
        var destination = Path.Combine(_dir, "copy.txt");
        File.WriteAllText(destination, "old");

        Assert.Throws<IOException>(() => PathHelper.CopyFileSafe(Source, destination));
        Assert.Equal("old", File.ReadAllText(destination));

        PathHelper.CopyFileSafe(Source, destination, overwrite: true);

        Assert.Equal("payload", File.ReadAllText(destination));
    }
}
