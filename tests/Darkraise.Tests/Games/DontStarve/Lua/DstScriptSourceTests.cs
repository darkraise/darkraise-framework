namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.IO.Compression;
using System.Text;
using Darkraise.Games.DontStarve.Lua;

public sealed class DstScriptSourceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "dst-source-" + Guid.NewGuid().ToString("N"));

    public DstScriptSourceTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string WriteZip(params (string Name, string Text)[] entries)
    {
        string bundles = Path.Combine(_root, "data", "databundles");
        Directory.CreateDirectory(bundles);
        string path = Path.Combine(bundles, "scripts.zip");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var (name, text) in entries)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            writer.Write(text);
        }
        return path;
    }

    [Fact]
    public void Find_PrefersTheZip_AndReadsOnlyScriptsLuaEntries()
    {
        WriteZip(("scripts/prefabs/spear.lua", "return 1"), ("scripts/languages/x.po", "msgid"), ("other/a.lua", "x"));
        Directory.CreateDirectory(Path.Combine(_root, "data", "scripts"));
        var source = DstScriptSource.Find(_root);
        Assert.NotNull(source);
        Assert.True(source.IsZip);
        var file = Assert.Single(source.ReadAll());
        Assert.Equal("prefabs/spear", file.ModulePath);
        Assert.Equal("return 1", file.Text);
        Assert.Equal(0, source.SkippedEntries);
    }

    [Fact]
    public void Find_FallsBackToTheUnpackedFolder()
    {
        string folder = Path.Combine(_root, "data", "scripts", "components");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "health.lua"), "local Health = 1");
        var source = DstScriptSource.Find(_root);
        Assert.NotNull(source);
        Assert.False(source.IsZip);
        Assert.Equal("components/health", Assert.Single(source.ReadAll()).ModulePath);
    }

    [Fact]
    public void Find_IsNullWithoutScripts()
    {
        Assert.Null(DstScriptSource.Find(_root));
        Assert.Null(DstScriptSource.Find(""));
    }

    [Fact]
    public void CacheKey_ChangesWhenTheZipChanges()
    {
        string zip = WriteZip(("scripts/a.lua", "x = 1"));
        string before = DstScriptSource.FromZip(zip).ComputeCacheKey();
        File.SetLastWriteTimeUtc(zip, DateTime.UtcNow.AddMinutes(5));
        Assert.NotEqual(before, DstScriptSource.FromZip(zip).ComputeCacheKey());
    }
}
