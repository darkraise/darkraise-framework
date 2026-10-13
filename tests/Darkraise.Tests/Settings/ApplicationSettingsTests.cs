#pragma warning disable CS0618 // ApplicationSettings<T> is obsolete; these tests pin its behaviour until it is removed.
using System.Reflection;
using System.Text;
using Darkraise.Settings;

namespace Darkraise.Tests.Settings;

public sealed class ApplicationSettingsTests : IDisposable
{
    private static readonly string FileName = $"{AppDomain.CurrentDomain.FriendlyName}.config";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "drappsettings_" + Guid.NewGuid().ToString("N"));
    private readonly string _base;
    private readonly string _work;

    public ApplicationSettingsTests()
    {
        _base = Directory.CreateDirectory(Path.Combine(_root, "base")).FullName;
        _work = Directory.CreateDirectory(Path.Combine(_root, "work")).FullName;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch { }
    }

    private sealed class Prefs
    {
        public string Name { get; set; } = "";
        public int Count { get; set; }
    }

    private static byte[] WriteJson(string path, string json)
    {
        var bytes = Encoding.UTF8.GetBytes(json);
        File.WriteAllBytes(path, bytes);
        return bytes;
    }

    [Fact]
    public void NoFiles_CreatesTheFileBesideTheExecutable_AndNothingInTheWorkingDirectory()
    {
        var settings = new ApplicationSettings<Prefs>(null, _base, _work);

        Assert.Equal("", settings.Settings.Name);
        Assert.True(File.Exists(Path.Combine(_base, FileName)));
        Assert.Empty(Directory.GetFiles(_work));
    }

    [Fact]
    public void OnlyTheOldFile_IsCarriedOver_AndNeverChanged()
    {
        var oldPath = Path.Combine(_work, FileName);
        var oldBytes = WriteJson(oldPath, """{"name":"old","count":3}""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _work);

        Assert.Equal("old", settings.Settings.Name);
        Assert.Equal(3, settings.Settings.Count);
        Assert.Contains("\"old\"", File.ReadAllText(Path.Combine(_base, FileName)), StringComparison.Ordinal);

        settings.Settings.Name = "changed";
        settings.Save();

        Assert.Equal(oldBytes, File.ReadAllBytes(oldPath));
        Assert.Equal("changed", new ApplicationSettings<Prefs>(null, _base, _work).Settings.Name);
    }

    [Fact]
    public void BothFiles_TheFileBesideTheExecutableWins()
    {
        var oldPath = Path.Combine(_work, FileName);
        var oldBytes = WriteJson(oldPath, """{"name":"old"}""");
        WriteJson(Path.Combine(_base, FileName), """{"name":"new"}""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _work);

        Assert.Equal("new", settings.Settings.Name);
        Assert.Equal(oldBytes, File.ReadAllBytes(oldPath));
    }

    [Fact]
    public void WorkingDirectoryIsTheBaseDirectory_LoadsTheOneFile()
    {
        WriteJson(Path.Combine(_base, FileName), """{"name":"same"}""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _base);

        Assert.Equal("same", settings.Settings.Name);
        Assert.Single(Directory.GetFiles(_base));
    }

    [Fact]
    public void WorkingDirectoryDiffersOnlyInCase_OnWindows_LoadsTheOneFile()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows paths ignore letter case");
        WriteJson(Path.Combine(_base, FileName), """{"name":"same"}""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _base.ToUpperInvariant());

        Assert.Equal("same", settings.Settings.Name);
        Assert.Single(Directory.GetFiles(_base));
    }

    [Fact]
    public void ExplicitPath_IgnoresAndNeverTouchesTheOldFile()
    {
        var oldPath = Path.Combine(_work, FileName);
        var oldBytes = WriteJson(oldPath, """{"name":"old"}""");
        var explicitPath = Path.Combine(_root, "explicit.json");

        var settings = new ApplicationSettings<Prefs>(explicitPath, _base, _work);
        settings.Save();

        Assert.Equal("", settings.Settings.Name);
        Assert.True(File.Exists(explicitPath));
        Assert.False(File.Exists(Path.Combine(_base, FileName)));
        Assert.Equal(oldBytes, File.ReadAllBytes(oldPath));
    }

    [Fact]
    public void UnparsableOldFile_IsLeftAlone_AndNotCopied()
    {
        var oldPath = Path.Combine(_work, FileName);
        var oldBytes = WriteJson(oldPath, """{"name": "half""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _work);

        Assert.Equal("", settings.Settings.Name);
        Assert.True(File.Exists(Path.Combine(_base, FileName)));
        Assert.Equal(oldBytes, File.ReadAllBytes(oldPath));
        Assert.Empty(Directory.GetFiles(_work, "*.corrupt-*"));
        Assert.Empty(Directory.GetFiles(_base, "*.corrupt-*"));
    }

    [Fact]
    public void UnparsableFile_IsCopiedAside_AndTheCopySurvivesASave()
    {
        var path = Path.Combine(_base, FileName);
        var corrupt = WriteJson(path, """{"name": "half""");

        var settings = new ApplicationSettings<Prefs>(null, _base, _work);
        Assert.Equal("", settings.Settings.Name);
        settings.Settings.Name = "fresh";
        settings.Save();

        var copy = Assert.Single(Directory.GetFiles(_base, FileName + ".corrupt-*"));
        Assert.Equal(corrupt, File.ReadAllBytes(copy));
        Assert.Contains("\"fresh\"", File.ReadAllText(path), StringComparison.Ordinal);
    }

    [Fact]
    public void TheClassAndItsRegistration_AreObsolete_PointingAtSettingsStore()
    {
        var members = new List<MemberInfo> { typeof(ApplicationSettings<>) };
        members.AddRange(
            typeof(ApplicationSettingsRegistration)
                .GetMethods(BindingFlags.Public | BindingFlags.Static)
                .Where(m => m.Name == nameof(ApplicationSettingsRegistration.AddApplicationSettings))
        );

        Assert.Equal(5, members.Count);
        Assert.All(
            members,
            m =>
                Assert.Contains(
                    "AddSettingsSection<T>()",
                    m.GetCustomAttribute<ObsoleteAttribute>()?.Message ?? "",
                    StringComparison.Ordinal
                )
        );
    }
}
