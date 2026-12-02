using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Darkraise.Logging;
using Darkraise.Settings;
using Darkraise.Tests.Serialization;

namespace Darkraise.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "drsettings_" + Guid.NewGuid().ToString("N"));

    public SettingsStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch { }
    }

    private string PathFor(string file) => Path.Combine(_dir, file);

    internal sealed class Prefs
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    internal sealed class Other
    {
        public bool Flag { get; set; }
    }

    internal enum Mood
    {
        Calm,
        Happy,
        Excited,
    }

    internal sealed class WithEnum
    {
        public Mood Mood { get; set; } = Mood.Calm;
    }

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
    public void Sections_RoundTrip_ThroughOneFile()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        store.Section<Prefs>().Settings.Name = "alice";
        store.Section<Prefs>().Settings.Count = 3;
        store.Section<Other>().Settings.Flag = true;
        store.Save();

        var reloaded = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        Assert.Equal("alice", reloaded.Section<Prefs>().Settings.Name);
        Assert.Equal(3, reloaded.Section<Prefs>().Settings.Count);
        Assert.True(reloaded.Section<Other>().Settings.Flag);
    }

    [Fact]
    public void Save_WhileAReaderHoldsTheFile_LandsOnceItIsReleased()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "an open reader refuses a write only on Windows");
        var path = PathFor("settings.json");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        store.Section<Prefs>().Settings.Name = "before";
        store.Save();

        store.Section<Prefs>().Settings.Name = "after";
        // A reader opened as File.ReadAllText opens: read access, read sharing. A suite polling the file holds it so.
        // Released when the first write is refused, so the retry, not the scheduler, decides the outcome.
        var reader = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        int refusals = 0;
        store.SaveRefusedForTest = _ =>
        {
            refusals++;
            reader.Dispose();
        };
        store.Save();
        reader.Dispose();
        Assert.Equal(1, refusals);

        var reloaded = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        Assert.Equal("after", reloaded.Section<Prefs>().Settings.Name);
    }

    [Fact]
    public void Section_ReturnsSameCachedView()
    {
        var store = new SettingsStore(
            new SettingsOptions { FilePath = PathFor("s.json"), TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        Assert.Same(store.Section<Prefs>(), store.Section<Prefs>());
    }

    [Fact]
    public void DefaultKey_IsCamelCasedTypeName()
    {
        var path = PathFor("s.json");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        store.Section<Prefs>().Settings.Name = "x";
        store.Save();
        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.True(json.ContainsKey("prefs"));
    }

    [Fact]
    public void Save_PreservesUnknownSections()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, """{"foreign":{"keep":true},"prefs":{"name":"a","count":1}}""");

        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        store.Section<Prefs>().Settings.Count = 2; // materialize + change only prefs
        store.Save();

        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.True((bool)json["foreign"]!["keep"]!); // foreign section survived
        Assert.Equal(2, (int)json["prefs"]!["count"]!);
    }

    [Fact]
    public void Contains_ReflectsFileAsLoaded()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, """{"theme":{}}""");
        var store = new SettingsStore(new SettingsOptions { FilePath = path });
        Assert.True(store.Contains("theme"));
        Assert.False(store.Contains("missing"));
    }

    [Fact]
    public void Enums_SerializeAsStrings()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        store.Section<WithEnum>().Settings.Mood = Mood.Excited;
        store.Save();
        Assert.Contains("\"Excited\"", File.ReadAllText(path));
    }

    [Fact]
    public void CorruptFile_FallsBackToDefaults_NoThrow()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, "{ this is not json ");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        Assert.Equal("", store.Section<Prefs>().Settings.Name); // defaults, no throw
    }

    [Fact]
    public void CorruptSection_DefaultsThatSection_SiblingsLoad()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, """{"withEnum":{"mood":"Nope"},"prefs":{"name":"ok","count":5}}""");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        Assert.Equal(Mood.Calm, store.Section<WithEnum>().Settings.Mood); // bad enum -> default
        Assert.Equal("ok", store.Section<Prefs>().Settings.Name); // sibling fine
    }

    [Fact]
    public void SectionView_Save_WritesWholeDocument()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        store.Section<Prefs>().Settings.Name = "p";
        store.Section<Other>().Settings.Flag = true;
        store.Section<Prefs>().Save(); // saving via one view persists both

        var reloaded = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        Assert.Equal("p", reloaded.Section<Prefs>().Settings.Name);
        Assert.True(reloaded.Section<Other>().Settings.Flag);
    }

    [Fact]
    public void Marshal_RoutesTheWrite()
    {
        var ran = false;
        var path = PathFor("settings.json");
        var store = new SettingsStore(
            new SettingsOptions
            {
                FilePath = path,
                TypeInfoResolver = SettingsStoreTestsJsonContext.Default,
                Marshal = action =>
                {
                    ran = true;
                    action();
                },
            }
        );
        store.Section<Prefs>().Settings.Name = "z";
        store.Save();
        Assert.True(ran);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void SaveFailure_IsLoggedAndSwallowed()
    {
        // Make the parent path a FILE so Directory.CreateDirectory throws IOException.
        var blocker = PathFor("blocker");
        File.WriteAllText(blocker, "x");
        var logger = new RecordingLogger();
        var store = new SettingsStore(
            new SettingsOptions
            {
                FilePath = Path.Combine(blocker, "settings.json"),
                TypeInfoResolver = SettingsStoreTestsJsonContext.Default,
            },
            logger
        );
        store.Section<Prefs>().Settings.Name = "y";

        store.Save(); // must not throw
        Assert.NotEmpty(logger.Warnings);
    }

    // The parent path is a FILE, so Directory.CreateDirectory throws IOException on every save.
    private SettingsStore BlockedStore(RecordingLogger? logger = null, Action<Action>? marshal = null)
    {
        var blocker = PathFor("blocker");
        File.WriteAllText(blocker, "x");
        var store = new SettingsStore(
            new SettingsOptions
            {
                FilePath = Path.Combine(blocker, "settings.json"),
                Marshal = marshal,
                TypeInfoResolver = SettingsStoreTestsJsonContext.Default,
            },
            logger
        );
        store.Section<Prefs>().Settings.Name = "y";
        return store;
    }

    [Fact]
    public async Task SaveFailed_IsRaisedOnTheSavingThread_AfterTheLockIsReleased()
    {
        var store = BlockedStore();
        var raised = new List<(int Thread, SettingsSaveFailedEventArgs Args)>();
        store.SaveFailed += (_, args) =>
        {
            raised.Add((Environment.CurrentManagedThreadId, args));
            // Saving again takes the write lock: this deadlocks unless the lock was released before the event.
            if (raised.Count == 1)
                store.Save();
        };
        var savingThread = 0;

        await Task.Run(() =>
            {
                savingThread = Environment.CurrentManagedThreadId;
                store.Save();
            })
            .WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal(2, raised.Count);
        Assert.All(
            raised,
            entry =>
            {
                Assert.Equal(savingThread, entry.Thread);
                Assert.Equal(store.ResolvedPath, entry.Args.Path);
                Assert.IsAssignableFrom<IOException>(entry.Args.Exception);
            }
        );
    }

    [Fact]
    public void SaveFailed_ThrowingHandler_IsLogged_NextHandlerStillRuns()
    {
        var logger = new RecordingLogger();
        var store = BlockedStore(logger);
        var secondRan = false;
        store.SaveFailed += (_, _) => throw new InvalidOperationException("handler failed");
        store.SaveFailed += (_, _) => secondRan = true;

        store.Save(); // must not throw

        Assert.True(secondRan);
        Assert.Equal(2, logger.Warnings.Count);
    }

    [Fact]
    public void SaveFailed_IsNotRaisedForASuccessfulSave()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        store.Section<Prefs>().Settings.Name = "ok";
        var raised = 0;
        store.SaveFailed += (_, _) => raised++;

        store.Save();

        Assert.Equal(0, raised);
        Assert.True(File.Exists(path));
    }

    [Fact]
    public void SaveFailed_IsRaisedInsideTheMarshal()
    {
        var inMarshal = false;
        bool? raisedInMarshal = null;
        var store = BlockedStore(marshal: action =>
        {
            inMarshal = true;
            try
            {
                action();
            }
            finally
            {
                inMarshal = false;
            }
        });
        store.SaveFailed += (_, _) => raisedInMarshal = inMarshal;

        store.Save();

        Assert.True(raisedInMarshal);
    }

    [Fact]
    public void MissingFile_IsNotCreatedOnLoad()
    {
        var path = PathFor("settings.json");
        _ = new SettingsStore(new SettingsOptions { FilePath = path }).Contains("anything");
        Assert.False(File.Exists(path)); // lazy: no eager write
    }

    [Fact]
    public void ConcurrentSaves_DoNotProduceTornFile()
    {
        var path = PathFor("settings.json");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );
        store.Section<Prefs>().Settings.Name = "concurrent";

        Parallel.For(0, 20, _ => store.Save()); // semaphore serializes writes

        var json = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        Assert.Equal("concurrent", (string)json["prefs"]!["name"]!);
    }

    [Fact]
    public void ConcurrentFirstAccess_DoesNotDoubleMaterialize()
    {
        var path = PathFor("settings.json");
        File.WriteAllText(path, """{"prefs":{"name":"seed","count":7}}""");
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = SettingsStoreTestsJsonContext.Default }
        );

        var views = new System.Collections.Concurrent.ConcurrentBag<IApplicationSettings<Prefs>>();
        Parallel.For(0, 16, _ => views.Add(store.Section<Prefs>()));

        Assert.All(views, v => Assert.Same(views.First(), v)); // one cached instance
        Assert.Equal("seed", views.First().Settings.Name);
    }

    [Fact]
    public void Store_HonorsSuppliedTypeInfoResolver()
    {
        // Guards the NativeAOT seam: serialization goes through the supplied source-generated
        // context, not reflection (enums via UseStringEnumConverter).
        var path = PathFor("settings.json");
        var resolver = new RecordingResolver(AotProbeContext.Default);
        var store = new SettingsStore(new SettingsOptions { FilePath = path, TypeInfoResolver = resolver });
        var s = store.Section<AotProbe>();
        s.Settings.Name = "x";
        s.Settings.Mood = ProbeMood.Happy;
        store.Save();

        Assert.Contains("\"Happy\"", File.ReadAllText(path));
        Assert.Contains(typeof(AotProbe), resolver.Requested);

        var back = new SettingsStore(new SettingsOptions { FilePath = path, TypeInfoResolver = AotProbeContext.Default })
            .Section<AotProbe>()
            .Settings;
        Assert.Equal("x", back.Name);
        Assert.Equal(ProbeMood.Happy, back.Mood);
    }
}

internal enum ProbeMood
{
    Calm,
    Happy,
}

internal sealed class AotProbe
{
    public string Name { get; set; } = "";
    public ProbeMood Mood { get; set; } = ProbeMood.Calm;
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true
)]
[JsonSerializable(typeof(AotProbe))]
internal sealed partial class AotProbeContext : JsonSerializerContext;

[JsonSourceGenerationOptions(UseStringEnumConverter = true)]
[JsonSerializable(typeof(SettingsStoreTests.Prefs))]
[JsonSerializable(typeof(SettingsStoreTests.Other))]
[JsonSerializable(typeof(SettingsStoreTests.WithEnum))]
internal sealed partial class SettingsStoreTestsJsonContext : JsonSerializerContext;
