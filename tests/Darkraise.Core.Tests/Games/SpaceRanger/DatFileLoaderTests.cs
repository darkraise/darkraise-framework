using System.Buffers.Binary;
using Darkraise.Games.SpaceRanger.Cryptography;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Res;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class DatFileLoaderTests : IDisposable
{
    private readonly string _tempDir;

    public DatFileLoaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"sr_loader_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    // =========== 1. FromText ===========

    [Fact]
    public void FromText_SimplePair_ParsesCorrectly()
    {
        var datFile = DatFileLoader.FromText("Key=Value");

        Assert.NotNull(datFile);
        Assert.Single(datFile.Root.Children);
        Assert.Equal("Key", datFile.Root.Children[0].Name);
        Assert.Equal("Value", datFile.Root.Children[0].Value);
    }

    [Fact]
    public void FromText_DefaultFormat_IsHDMain()
    {
        var datFile = DatFileLoader.FromText("K=V");
        Assert.Equal(SupportedFormats.HDMain, datFile.Format);
    }

    [Fact]
    public void FromText_CustomFormat_IsStored()
    {
        var datFile = DatFileLoader.FromText("K=V", SupportedFormats.ReloadCache);
        Assert.Equal(SupportedFormats.ReloadCache, datFile.Format);
    }

    [Fact]
    public void FromText_WithBlocks_ParsesHierarchy()
    {
        var text = """
            Section ~{
            A=1
            B=2
            }
            """;

        var datFile = DatFileLoader.FromText(text);
        var section = datFile.Root.Children[0];

        Assert.Equal(DatItemType.Block, section.Type);
        Assert.Equal("Section", section.Name);
        Assert.Equal(2, section.Children.Count);
    }

    [Fact]
    public void FromText_RobotsMode_SetsFlag()
    {
        var datFile = DatFileLoader.FromText("Block {\nK=V\n}", isRobots: true);
        var block = datFile.Root.Children[0];
        Assert.True(block.IsRobots);
    }

    // =========== 2. FromTextFile ===========

    [Fact]
    public void FromTextFile_ReadsFromDisk()
    {
        var filePath = Path.Combine(_tempDir, "test.txt");
        File.WriteAllText(filePath, "FileKey=FileValue");

        var datFile = DatFileLoader.FromTextFile(filePath);

        Assert.Single(datFile.Root.Children);
        Assert.Equal("FileKey", datFile.Root.Children[0].Name);
    }

    // =========== 3. FromDatFile ===========

    [Fact]
    public void FromDatFile_InvalidData_ReturnsNull()
    {
        var filePath = Path.Combine(_tempDir, "invalid.dat");
        File.WriteAllBytes(filePath, [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12]);

        var result = DatFileLoader.FromDatFile(filePath);
        Assert.Null(result);
    }

    [Fact]
    public void FromDatFile_names_the_file_of_a_mismatched_stream()
    {
        var datPath = Path.Combine(_tempDir, "mismatched.dat");
        DatFileLoader.FromText("Player=Hero\nScore=100").SaveToDatFile(datPath);
        Assert.NotNull(DatFileLoader.FromDatFile(datPath));

        var format = DatCryptor.TryDecrypt(File.ReadAllBytes(datPath), out var zl01);
        Assert.NotNull(format);
        var declared = BinaryPrimitives.ReadUInt32LittleEndian(zl01.AsSpan(4));
        BinaryPrimitives.WriteUInt32LittleEndian(zl01.AsSpan(4), declared + 1);
        File.WriteAllBytes(datPath, DatCryptor.Encrypt(zl01, format.Value));

        var failure = Assert.Throws<ResFormatException>(() => DatFileLoader.FromDatFile(datPath));

        Assert.StartsWith(datPath, failure.Message);
        Assert.Equal("zl01", failure.FormatName);
        Assert.IsType<ResFormatException>(failure.InnerException);
    }

    // =========== 4. SaveToDat then FromDatFile Round Trip ===========

    [Fact]
    public void SaveToDatFile_ThenFromDatFile_RoundTrips()
    {
        // Create a DatFile from text
        var original = DatFileLoader.FromText("Player=Hero\nScore=100");
        var datPath = Path.Combine(_tempDir, "roundtrip.dat");

        // Save as encrypted DAT
        original.SaveToDatFile(datPath);

        // Load it back
        var loaded = DatFileLoader.FromDatFile(datPath);

        Assert.NotNull(loaded);
        Assert.Equal(2, loaded.Root.Children.Count);
        Assert.Equal("Player", loaded.Root.Children[0].Name);
        Assert.Equal("Hero", loaded.Root.Children[0].Value);
        Assert.Equal("Score", loaded.Root.Children[1].Name);
        Assert.Equal("100", loaded.Root.Children[1].Value);
    }

    [Fact]
    public void SaveToDatFile_WithBlocks_RoundTrips()
    {
        var text = """
            Settings ~{
            Volume=80
            Difficulty=Hard
            }
            """;

        var original = DatFileLoader.FromText(text);
        var datPath = Path.Combine(_tempDir, "blocks.dat");

        original.SaveToDatFile(datPath);
        var loaded = DatFileLoader.FromDatFile(datPath);

        Assert.NotNull(loaded);
        var section = loaded.Root.Children[0];
        Assert.Equal(DatItemType.Block, section.Type);
        Assert.Equal("Settings", section.Name);
        Assert.Equal(2, section.Children.Count);
        Assert.Equal("Volume", section.Children[0].Name);
        Assert.Equal("80", section.Children[0].Value);
    }

    [Theory]
    [InlineData(SupportedFormats.HDMain)]
    [InlineData(SupportedFormats.HDCache)]
    [InlineData(SupportedFormats.ReloadMain)]
    [InlineData(SupportedFormats.ReloadCache)]
    public void SaveToDatFile_AllFormats_RoundTrip(SupportedFormats format)
    {
        var original = DatFileLoader.FromText("Key=Value", format);
        var datPath = Path.Combine(_tempDir, $"format_{format}.dat");

        original.SaveToDatFile(datPath);
        var loaded = DatFileLoader.FromDatFile(datPath);

        Assert.NotNull(loaded);
        Assert.Equal(format, loaded.Format);
        Assert.Single(loaded.Root.Children);
        Assert.Equal("Key", loaded.Root.Children[0].Name);
        Assert.Equal("Value", loaded.Root.Children[0].Value);
    }
}
