using System.Text;
using Darkraise.Games.SpaceRanger.Loaders;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ModuleInfoLoaderTests : IDisposable
{
    private readonly string _tempDir;

    public ModuleInfoLoaderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"sr_modinfo_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, true);
    }

    private string CreateModuleInfoFile(string content, Encoding? encoding = null)
    {
        var filePath = Path.Combine(_tempDir, $"moduleinfo_{Guid.NewGuid():N}.txt");
        File.WriteAllText(filePath, content, encoding ?? Encoding.UTF8);
        return filePath;
    }

    [Fact]
    public void FromFile_MissingFile_ThrowsFileNotFoundException()
    {
        Assert.Throws<FileNotFoundException>(() => ModuleInfoLoader.FromFile("/nonexistent/path/moduleinfo.txt"));
    }

    [Fact]
    public void FromFile_AllStandardFields_ParsesCorrectly()
    {
        var content = """
            Name=Test Mod
            Author=John Doe
            Conflict=OtherMod
            Dependence=BaseMod
            Priority=5
            Section=Ships
            SectionEng=Ships
            Languages=Rus,Eng
            SmallDescription=A short description
            SmallDescriptionEng=A short description in English
            FullDescription=Line one of the description
            FullDescription=Line two of the description
            FullDescriptionEng=English line one
            """;

        var filePath = CreateModuleInfoFile(content);
        var info = ModuleInfoLoader.FromFile(filePath);

        Assert.Equal("Test Mod", info.Name);
        Assert.Equal("John Doe", info.Author);
        Assert.Equal("OtherMod", info.Conflict);
        Assert.Equal("BaseMod", info.Dependence);
        Assert.Equal(5, info.Priority);
        Assert.Equal("Ships", info.Section);
        Assert.Equal("Ships", info.SectionEng);
        Assert.Equal("Rus,Eng", info.Languages);
        Assert.Equal("A short description", info.SmallDescription);
        Assert.Equal("A short description in English", info.SmallDescriptionEng);
        Assert.Equal(2, info.FullDescription.Count);
        Assert.Equal("Line one of the description", info.FullDescription[0]);
        Assert.Equal("Line two of the description", info.FullDescription[1]);
        Assert.Single(info.FullDescriptionEng);
    }

    [Fact]
    public void FromFile_SetsFilePath()
    {
        var filePath = CreateModuleInfoFile("Name=Test");
        var info = ModuleInfoLoader.FromFile(filePath);
        Assert.Equal(filePath, info.FilePath);
    }

    [Fact]
    public void FromFile_InvalidPriority_SetsPriorityToNegativeOne()
    {
        var filePath = CreateModuleInfoFile("Priority=notanumber");
        var info = ModuleInfoLoader.FromFile(filePath);
        Assert.Equal(-1, info.Priority);
    }

    [Fact]
    public void FromFile_EmptyPriority_SetsPriorityToNegativeOne()
    {
        var filePath = CreateModuleInfoFile("Priority=");
        var info = ModuleInfoLoader.FromFile(filePath);
        Assert.Equal(-1, info.Priority);
    }

    [Fact]
    public void FromFile_NoNormalResources_ParsesValue()
    {
        var filePath = CreateModuleInfoFile("NoNormalResources=1");
        var info = ModuleInfoLoader.FromFile(filePath);
        Assert.Equal(1, info.NoNormalResources);
    }

    [Fact]
    public void FromFile_NoNormalResources_InvalidValue_SetsNull()
    {
        var filePath = CreateModuleInfoFile("NoNormalResources=abc");
        var info = ModuleInfoLoader.FromFile(filePath);
        Assert.Null(info.NoNormalResources);
    }

    [Fact]
    public void FromFile_UnknownKeys_StoredInAdditionalData()
    {
        var filePath = CreateModuleInfoFile("CustomField=CustomValue\nAnotherField=AnotherValue");
        var info = ModuleInfoLoader.FromFile(filePath);

        Assert.Equal(2, info.AdditionalData.Count);
        Assert.Equal("CustomValue", info.AdditionalData["CustomField"]);
        Assert.Equal("AnotherValue", info.AdditionalData["AnotherField"]);
    }

    [Fact]
    public void FromFile_EmptyFile_ReturnsDefaultModuleInfo()
    {
        var filePath = CreateModuleInfoFile("");
        var info = ModuleInfoLoader.FromFile(filePath);

        Assert.Equal(string.Empty, info.Name);
        Assert.Equal(string.Empty, info.Author);
        Assert.Empty(info.FullDescription);
    }

    [Fact]
    public void FromFile_MultipleFullDescriptions_AccumulatesAll()
    {
        var content = """
            FullDescription=Line 1
            FullDescription=Line 2
            FullDescription=Line 3
            FullDescriptionEng=Eng Line 1
            FullDescriptionEng=Eng Line 2
            """;

        var filePath = CreateModuleInfoFile(content);
        var info = ModuleInfoLoader.FromFile(filePath);

        Assert.Equal(3, info.FullDescription.Count);
        Assert.Equal(2, info.FullDescriptionEng.Count);
    }

    [Fact]
    public void FromFile_ValueWithEquals_PreservesFullValue()
    {
        // Values can contain '=' characters after the first one
        var filePath = CreateModuleInfoFile("Name=Mod=With=Equals");
        var info = ModuleInfoLoader.FromFile(filePath);

        Assert.Equal("Mod=With=Equals", info.Name);
    }

    [Fact]
    public void FromFile_UnicodeEncoding_ParsesCorrectly()
    {
        var filePath = Path.Combine(_tempDir, "unicode_modinfo.txt");
        File.WriteAllText(filePath, "Name=Unicode Test", Encoding.Unicode);

        var info = ModuleInfoLoader.FromFile(filePath);
        Assert.Equal("Unicode Test", info.Name);
    }

    [Fact]
    public void Parse_MatchesFromFile()
    {
        var content =
            "Name=Mod\r\nAuthor=A\r\nCustom=one\r\nCustom=two\r\nSectionGer=Abschnitt\r\nFullDescription=a\r\nFullDescription=b\r\n";
        var filePath = CreateModuleInfoFile(content, Encoding.Unicode);

        var fromFile = ModuleInfoLoader.FromFile(filePath);
        var parsed = ModuleInfoLoader.Parse(filePath, content);

        Assert.Equal(fromFile.ToString(), parsed.ToString());
        Assert.Equal(filePath, parsed.FilePath);
        Assert.Equal("two", parsed.AdditionalData["Custom"]);
    }

    [Fact]
    public void Parse_IgnoresALeadingByteOrderMark()
    {
        var info = ModuleInfoLoader.Parse("ModuleInfo.txt", "﻿Name=Mod\nAuthor=A\n");

        Assert.Equal("Mod", info.Name);
        Assert.Equal("A", info.Author);
    }
}
