using System.Text;
using System.Text.Json.Serialization;
using Darkraise.Logging;
using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class SettingsStoreUserFolderTests : IDisposable
{
    private const string Folder = "DrSettingsProbe";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "drsettings_" + Guid.NewGuid().ToString("N"));
    private readonly string _baseDir;
    private readonly string _userRoot;

    public SettingsStoreUserFolderTests()
    {
        _baseDir = Path.Combine(_root, "app");
        _userRoot = Path.Combine(_root, "user");
        Directory.CreateDirectory(_baseDir);
        Directory.CreateDirectory(_userRoot);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch { }
    }

    private string BaseFile => Path.Combine(_baseDir, "settings.json");

    private string UserFile => Path.Combine(_userRoot, Folder, "settings.json");

    internal sealed class Prefs
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];
        public string CategoryName => "test";

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null) => Entries.Add((level, message));

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }

    private SettingsStore Store(SettingsOptions options, ISimpleLogger? logger = null) =>
        new(options, logger) { BaseDirectoryForTest = _baseDir, UserDataRootForTest = _userRoot };

    private static void Write(string path, string name, int count)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, $$"""{ "prefs": { "name": "{{name}}", "count": {{count}} } }""", Encoding.UTF8);
    }

    [Fact]
    public void NeitherOption_ResolvesBesideTheExecutable()
    {
        Assert.Equal(BaseFile, Store(new SettingsOptions()).ResolvedPath);
    }

    [Fact]
    public void UserFolderName_ResolvesUnderTheUserDataRoot()
    {
        Assert.Equal(UserFile, Store(new SettingsOptions { UserFolderName = Folder }).ResolvedPath);
    }

    [Fact]
    public void FilePath_WinsOverUserFolderName_AndCarriesNothingOver()
    {
        Write(BaseFile, "old", 3);
        string path = Path.Combine(_root, "explicit", "settings.json");

        var store = Store(
            new SettingsOptions
            {
                FilePath = path,
                UserFolderName = Folder,
                TypeInfoResolver = SettingsStoreUserFolderTestsJsonContext.Default,
            }
        );

        Assert.Equal(path, store.ResolvedPath);
        Assert.Equal("", store.Section<Prefs>().Settings.Name);
    }

    [Fact]
    public void EmptyUserDataRoot_WarnsAndStaysBesideTheExecutable()
    {
        Write(BaseFile, "old", 3);
        var logger = new RecordingLogger();
        var store = new SettingsStore(
            new SettingsOptions { UserFolderName = Folder, TypeInfoResolver = SettingsStoreUserFolderTestsJsonContext.Default },
            logger
        )
        {
            BaseDirectoryForTest = _baseDir,
            UserDataRootForTest = "",
        };

        Assert.Equal(BaseFile, store.ResolvedPath);
        Assert.Equal("old", store.Section<Prefs>().Settings.Name);
        Assert.Contains(
            logger.Entries,
            e => e.Level == LogLevel.Warning && e.Message.Contains(BaseFile, StringComparison.Ordinal)
        );
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Information);
    }

    [Fact]
    public void CarryOver_ReadsTheOldFile_SaveWritesThePerUserFile_OldFileUnchanged()
    {
        Write(BaseFile, "old", 3);
        byte[] before = File.ReadAllBytes(BaseFile);
        var logger = new RecordingLogger();
        var store = Store(
            new SettingsOptions { UserFolderName = Folder, TypeInfoResolver = SettingsStoreUserFolderTestsJsonContext.Default },
            logger
        );

        var prefs = store.Section<Prefs>().Settings;

        Assert.Equal(("old", 3), (prefs.Name, prefs.Count));
        Assert.True(store.Contains("prefs"));
        Assert.Equal(UserFile, store.ResolvedPath);
        Assert.False(File.Exists(UserFile));
        Assert.Single(
            logger.Entries,
            e =>
                e.Level == LogLevel.Information
                && e.Message.Contains(BaseFile, StringComparison.Ordinal)
                && e.Message.Contains(UserFile, StringComparison.Ordinal)
        );

        prefs.Count = 4;
        store.Save();

        var reloaded = new SettingsStore(
            new SettingsOptions { FilePath = UserFile, TypeInfoResolver = SettingsStoreUserFolderTestsJsonContext.Default }
        )
            .Section<Prefs>()
            .Settings;
        Assert.Equal(("old", 4), (reloaded.Name, reloaded.Count));
        Assert.Equal(before, File.ReadAllBytes(BaseFile));
    }

    [Fact]
    public void PerUserFile_WinsOverTheOldFile()
    {
        Write(BaseFile, "old", 3);
        Write(UserFile, "new", 7);
        var logger = new RecordingLogger();

        var prefs = Store(
                new SettingsOptions
                {
                    UserFolderName = Folder,
                    TypeInfoResolver = SettingsStoreUserFolderTestsJsonContext.Default,
                },
                logger
            )
            .Section<Prefs>()
            .Settings;

        Assert.Equal(("new", 7), (prefs.Name, prefs.Count));
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Information);
    }

    [Fact]
    public void UnreadableOldFile_GivesDefaults_AndWarnsWithItsPath()
    {
        File.WriteAllText(BaseFile, "{ not json", Encoding.UTF8);
        var logger = new RecordingLogger();
        var store = Store(
            new SettingsOptions { UserFolderName = Folder, TypeInfoResolver = SettingsStoreUserFolderTestsJsonContext.Default },
            logger
        );

        Assert.Equal("", store.Section<Prefs>().Settings.Name);
        Assert.Equal(UserFile, store.ResolvedPath);
        Assert.Contains(
            logger.Entries,
            e => e.Level == LogLevel.Warning && e.Message.Contains(BaseFile, StringComparison.Ordinal)
        );
        Assert.DoesNotContain(logger.Entries, e => e.Level == LogLevel.Information);
    }
}

[JsonSerializable(typeof(SettingsStoreUserFolderTests.Prefs))]
internal sealed partial class SettingsStoreUserFolderTestsJsonContext : JsonSerializerContext;
