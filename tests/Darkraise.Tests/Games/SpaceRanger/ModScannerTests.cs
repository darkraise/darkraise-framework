using System.Text;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Services;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ModScannerTests : IDisposable
{
    private readonly string _tempDir;
    private readonly ModScanner _scanner;

    public ModScannerTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"sr_scanner_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _scanner = new ModScanner();
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private string CreateMod(string modName, string? moduleInfoContent = null)
    {
        var modDir = Path.Combine(_tempDir, modName);
        Directory.CreateDirectory(modDir);

        if (moduleInfoContent != null)
        {
            File.WriteAllText(
                Path.Combine(modDir, "ModuleInfo.txt"),
                moduleInfoContent,
                Encoding.UTF8);
        }

        return modDir;
    }

    [Fact]
    public async Task ScanModsAsync_EmptyDirectory_ReturnsEmptyList()
    {
        var result = await _scanner.ScanModsAsync(_tempDir);

        Assert.True(result.IsSuccess);
        Assert.NotNull(result.Data);
        Assert.Empty(result.Data);
    }

    [Fact]
    public async Task ScanModsAsync_ModsWithModuleInfo_FindsMods()
    {
        CreateMod("Mod1", "Name=Test Mod 1\nAuthor=Author1");
        CreateMod("Mod2", "Name=Test Mod 2\nAuthor=Author2");

        var result = await _scanner.ScanModsAsync(_tempDir);

        Assert.True(result.IsSuccess);
        Assert.Equal(2, result.Data!.Count);
    }

    [Fact]
    public async Task ScanModsAsync_ModWithoutModuleInfo_SkipsMod()
    {
        CreateMod("ValidMod", "Name=Valid\nAuthor=Test");
        CreateMod("NoInfoMod"); // No moduleinfo.txt

        var result = await _scanner.ScanModsAsync(_tempDir);

        Assert.True(result.IsSuccess);
        // Only the mod with moduleinfo.txt should be found
        Assert.Single(result.Data!);
        Assert.Equal("Valid", result.Data[0].ModuleInfo!.Name);
    }

    [Fact]
    public async Task ScanModsAsync_ParsesModuleInfo()
    {
        CreateMod("TestMod", "Name=My Mod\nAuthor=Dev\nSection=Ships\nPriority=3");

        var result = await _scanner.ScanModsAsync(_tempDir);

        Assert.True(result.IsSuccess);
        var mod = result.Data![0];
        Assert.Equal("My Mod", mod.ModuleInfo!.Name);
        Assert.Equal("Dev", mod.ModuleInfo.Author);
        Assert.Equal("Ships", mod.ModuleInfo.Section);
        Assert.Equal(3, mod.ModuleInfo.Priority);
    }

    [Fact]
    public async Task ScanModsAsync_WithScanModFiles_PopulatesFiles()
    {
        var modDir = CreateMod("FileMod", "Name=FileMod\nAuthor=Dev");

        // Create some mod files
        var rusDir = Path.Combine(modDir, "rus");
        Directory.CreateDirectory(rusDir);
        File.WriteAllBytes(Path.Combine(rusDir, "lang.dat"), [0]);
        File.WriteAllText(Path.Combine(modDir, "readme.txt"), "readme");

        var result = await _scanner.ScanModsAsync(_tempDir, scanModFiles: true);

        Assert.True(result.IsSuccess);
        var mod = result.Data![0];
        Assert.NotEmpty(mod.Files);
    }

    [Fact]
    public async Task PopulateModDetailsAsync_ValidMod_Parses()
    {
        var modDir = CreateMod("DetailMod", "Name=Detail\nAuthor=Dev");

        var result = await _scanner.PopulateModDetailsAsync(modDir);

        Assert.True(result.IsSuccess);
        Assert.Equal("Detail", result.Data!.ModuleInfo!.Name);
    }

    [Fact]
    public async Task PopulateModDetailsAsync_WithScanFiles_PopulatesFileList()
    {
        var modDir = CreateMod("ScanMod", "Name=Scan\nAuthor=Dev");
        File.WriteAllText(Path.Combine(modDir, "script.scr"), "code");

        var result = await _scanner.PopulateModDetailsAsync(modDir, scanModFiles: true);

        Assert.True(result.IsSuccess);
        Assert.NotEmpty(result.Data!.Files);
        Assert.Contains(result.Data.Files, f => f.FileType == ModFileType.Scripts);
    }
}
