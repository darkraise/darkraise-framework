using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Extensions;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class DatFileExtensionsTests : IDisposable
{
    private readonly string _tempDir;

    public DatFileExtensionsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"sr_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    [Fact]
    public void Flatten_DelegatesToRootFlatten()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Level = -1,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "A",
                    Value = "1",
                },
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "B",
                    Value = "2",
                },
            ],
        };
        var datFile = new DatFile(root, SupportedFormats.HDMain);

        var flat = datFile.Flatten();
        Assert.Equal(2, flat.Count);
    }

    [Fact]
    public void SaveToTextFile_CreatesFile()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Level = -1,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "Key",
                    Value = "Value",
                    Level = 0,
                },
            ],
        };
        var datFile = new DatFile(root, SupportedFormats.HDMain);
        var filePath = Path.Combine(_tempDir, "test.txt");

        datFile.SaveToTextFile(filePath);

        Assert.True(File.Exists(filePath));
        var content = File.ReadAllText(filePath);
        Assert.Contains("Key=Value", content);
    }

    [Fact]
    public void SaveToDatFile_CreatesEncryptedFile()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Level = -1,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "Test",
                    Value = "Data",
                    Level = 0,
                },
            ],
        };
        var datFile = new DatFile(root, SupportedFormats.HDMain);
        var filePath = Path.Combine(_tempDir, "test.dat");

        datFile.SaveToDatFile(filePath);

        Assert.True(File.Exists(filePath));
        var bytes = File.ReadAllBytes(filePath);
        Assert.True(bytes.Length > 0);
    }

    [Fact]
    public void SaveToDatFile_WithSign_CreatesSignedFile()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Level = -1,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "X",
                    Value = "Y",
                    Level = 0,
                },
            ],
        };
        var datFile = new DatFile(root, SupportedFormats.HDMain);

        var unsignedPath = Path.Combine(_tempDir, "unsigned.dat");
        var signedPath = Path.Combine(_tempDir, "signed.dat");

        datFile.SaveToDatFile(unsignedPath, sign: false);
        datFile.SaveToDatFile(signedPath, sign: true);

        var unsignedBytes = File.ReadAllBytes(unsignedPath);
        var signedBytes = File.ReadAllBytes(signedPath);

        // Signed should be 8 bytes larger
        Assert.Equal(unsignedBytes.Length + 8, signedBytes.Length);
    }

    [Fact]
    public void ToDatBytes_LoadsBackAsTheSameTree()
    {
        var datFile = DatFileLoader.FromText("Script ^{\n    MyMod ^{\n        1=Hello\n    }\n}\n", SupportedFormats.HDMain);
        var filePath = Path.Combine(_tempDir, "bytes.dat");

        File.WriteAllBytes(filePath, datFile.ToDatBytes());

        var reloaded = DatFileLoader.FromDatFile(filePath);
        Assert.NotNull(reloaded);
        Assert.Equal(SupportedFormats.HDMain, reloaded.Format);
        Assert.Equal(datFile.ToString(), reloaded.ToString());
    }

    [Fact]
    public void SaveToDatFile_WritesWhatToDatBytesReturns()
    {
        var datFile = DatFileLoader.FromText("Data ^{\n    Key=Value\n}\n", SupportedFormats.HDMain);
        var filePath = Path.Combine(_tempDir, "same.dat");

        datFile.SaveToDatFile(filePath);

        Assert.Equal(datFile.ToDatBytes(), File.ReadAllBytes(filePath));
    }
}
