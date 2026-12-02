using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Services;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class DatFileServiceTests : IDisposable
{
    private readonly string _tempDir;
    private readonly DatFileService _service;

    public DatFileServiceTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"sr_svc_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _service = new DatFileService();
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void LoadFromText_SimplePair_Parses()
    {
        var datFile = _service.LoadFromText("Hero=Player1");

        Assert.NotNull(datFile);
        Assert.Single(datFile.Root.Children);
        Assert.Equal("Hero", datFile.Root.Children[0].Name);
    }

    [Fact]
    public void LoadFromText_WithFormat_UsesSpecifiedFormat()
    {
        var datFile = _service.LoadFromText("K=V", SupportedFormats.ReloadMain);
        Assert.Equal(SupportedFormats.ReloadMain, datFile.Format);
    }

    [Fact]
    public void LoadFromText_Robots_SetsFlag()
    {
        var datFile = _service.LoadFromText("Block {\nK=V\n}", isRobots: true);
        Assert.True(datFile.Root.Children[0].IsRobots);
    }

    [Fact]
    public void EncryptDatFile_DecryptDatFile_RoundTrip()
    {
        // Create a text file
        var txtPath = Path.Combine(_tempDir, "data.txt");
        File.WriteAllText(txtPath, "Player=Hero\nScore=100");

        // Encrypt to dat
        var datPath = _service.EncryptDatFile(txtPath);

        Assert.True(File.Exists(datPath));
        Assert.EndsWith(".dat", datPath);

        // Decrypt back to text
        var outputTxtPath = _service.DecryptDatFile(datPath);

        Assert.True(File.Exists(outputTxtPath));

        // Verify content
        var content = File.ReadAllText(outputTxtPath);
        Assert.Contains("Player=Hero", content);
        Assert.Contains("Score=100", content);
    }

    [Fact]
    public void EncryptDatFile_CustomOutputPath_UsesProvided()
    {
        var txtPath = Path.Combine(_tempDir, "input.txt");
        var customDatPath = Path.Combine(_tempDir, "custom_output.dat");
        File.WriteAllText(txtPath, "K=V");

        var result = _service.EncryptDatFile(txtPath, customDatPath);

        Assert.Equal(customDatPath, result);
        Assert.True(File.Exists(customDatPath));
    }

    [Fact]
    public void DecryptDatFile_CustomOutputPath_UsesProvided()
    {
        // First create a dat file
        var txtPath = Path.Combine(_tempDir, "source.txt");
        File.WriteAllText(txtPath, "Key=Value");
        var datPath = _service.EncryptDatFile(txtPath);

        // Decrypt with custom output
        var customTxtPath = Path.Combine(_tempDir, "custom_decrypted.txt");
        var result = _service.DecryptDatFile(datPath, customTxtPath);

        Assert.Equal(customTxtPath, result);
        Assert.True(File.Exists(customTxtPath));
    }

    [Fact]
    public void DecryptDatFile_InvalidFile_ReturnsEmpty()
    {
        var invalidPath = Path.Combine(_tempDir, "invalid.dat");
        File.WriteAllBytes(invalidPath, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);

        var result = _service.DecryptDatFile(invalidPath);
        Assert.Equal(string.Empty, result);
    }

    [Fact]
    public void LoadDatFile_InvalidFile_ReturnsNull()
    {
        var invalidPath = Path.Combine(_tempDir, "bad.dat");
        File.WriteAllBytes(invalidPath, [0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);

        var result = _service.LoadDatFile(invalidPath);
        Assert.Null(result);
    }

    [Fact]
    public void SaveDatFile_SaveAsText_CreateFiles()
    {
        var datFile = _service.LoadFromText("Test=Data");
        var datPath = Path.Combine(_tempDir, "saved.dat");
        var txtPath = Path.Combine(_tempDir, "saved.txt");

        _service.SaveDatFile(datFile, datPath);
        _service.SaveAsText(datFile, txtPath);

        Assert.True(File.Exists(datPath));
        Assert.True(File.Exists(txtPath));
    }

    [Fact]
    public void SaveAsText_ThenLoadFromText_Preserves()
    {
        var original = _service.LoadFromText("A=1\nB=2\nC=3");
        var txtPath = Path.Combine(_tempDir, "preserve.txt");

        _service.SaveAsText(original, txtPath);
        var content = File.ReadAllText(txtPath);
        var reloaded = _service.LoadFromText(content);

        Assert.Equal(3, reloaded.Root.Children.Count);
        Assert.Equal("A", reloaded.Root.Children[0].Name);
        Assert.Equal("1", reloaded.Root.Children[0].Value);
    }
}
