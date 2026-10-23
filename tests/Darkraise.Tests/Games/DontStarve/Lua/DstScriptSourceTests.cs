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

    private static string Oversized() => "--" + new string('x', (int)DstScriptSource.MaxScriptBytes);

    [Fact]
    public void Zip_SkipsAndCountsAnOversizedEntry()
    {
        string zip = WriteZip(("scripts/big.lua", Oversized()), ("scripts/small.lua", "x = 1"));
        var source = DstScriptSource.FromZip(zip);
        Assert.Equal("small", Assert.Single(source.ReadAll()).ModulePath);
        Assert.Equal(1, source.SkippedEntries);
    }

    [Fact]
    public void Zip_SkipsAndCountsAnEntryItCannotDecompress()
    {
        string bundles = Path.Combine(_root, "data", "databundles");
        Directory.CreateDirectory(bundles);
        string zip = Path.Combine(bundles, "scripts.zip");
        using (var archive = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            foreach (string name in new[] { "scripts/odd.lua", "scripts/fine.lua" })
            {
                using var writer = new StreamWriter(
                    archive.CreateEntry(name, CompressionLevel.NoCompression).Open(),
                    new UTF8Encoding(false)
                );
                writer.Write("x = 1");
            }
        }
        // Rewrite the first entry's compression method (local and central headers) to one no reader knows.
        byte[] bytes = File.ReadAllBytes(zip);
        PatchMethod(bytes, [0x50, 0x4B, 0x03, 0x04], methodOffset: 8);
        PatchMethod(bytes, [0x50, 0x4B, 0x01, 0x02], methodOffset: 10);
        File.WriteAllBytes(zip, bytes);

        var source = DstScriptSource.FromZip(zip);
        Assert.Equal("fine", Assert.Single(source.ReadAll()).ModulePath);
        Assert.Equal(1, source.SkippedEntries);
    }

    private static void PatchMethod(byte[] bytes, byte[] signature, int methodOffset)
    {
        int at = bytes.AsSpan().IndexOf(signature);
        Assert.True(at >= 0);
        bytes[at + methodOffset] = 99;
        bytes[at + methodOffset + 1] = 0;
    }

    [Fact]
    public void Folder_SkipsAndCountsALockedOrOversizedFile()
    {
        string folder = Path.Combine(_root, "data", "scripts");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "locked.lua"), "x = 1");
        File.WriteAllText(Path.Combine(folder, "big.lua"), Oversized());
        File.WriteAllText(Path.Combine(folder, "fine.lua"), "x = 1");
        var source = DstScriptSource.FromFolder(folder);
        List<DstScriptFile> files;
        using (new FileStream(Path.Combine(folder, "locked.lua"), FileMode.Open, FileAccess.Read, FileShare.None))
            files = source.ReadAll().ToList();
        Assert.Equal("fine", Assert.Single(files).ModulePath);
        Assert.Equal(2, source.SkippedEntries);
    }

    [Fact]
    public void CacheKey_ChangesWhenTheZipChanges()
    {
        string zip = WriteZip(("scripts/a.lua", "x = 1"));
        string before = DstScriptSource.FromZip(zip).ComputeCacheKey();
        File.SetLastWriteTimeUtc(zip, DateTime.UtcNow.AddMinutes(5));
        Assert.NotEqual(before, DstScriptSource.FromZip(zip).ComputeCacheKey());
    }

    [Fact]
    public void ZipPathAndFolderPath_AreWhereFindLooks()
    {
        string zip = WriteZip(("scripts/a.lua", "x"));
        Assert.Equal(zip, DstScriptSource.ZipPath(_root));
        Assert.Equal(zip, DstScriptSource.Find(_root)!.Path);
        File.Delete(zip);
        string folder = Path.Combine(_root, "data", "scripts");
        Directory.CreateDirectory(folder);
        Assert.Equal(folder, DstScriptSource.FolderPath(_root));
        Assert.Equal(folder, DstScriptSource.Find(_root)!.Path);
    }
}
