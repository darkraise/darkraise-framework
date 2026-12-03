using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ModelsTests
{
    // =========== 1. DatItem ===========

    [Fact]
    public void DatItem_Pair_ToStringShowsKeyValue()
    {
        var item = new DatItem
        {
            Type = DatItemType.Pair,
            Name = "Key",
            Value = "Value",
            Level = 0,
        };

        Assert.Equal("Key=Value", item.ToString());
    }

    [Fact]
    public void DatItem_Pair_IndentedByLevel()
    {
        var item = new DatItem
        {
            Type = DatItemType.Pair,
            Name = "Key",
            Value = "Val",
            Level = 2,
        };

        Assert.StartsWith("        Key=Val", item.ToString());
    }

    [Fact]
    public void DatItem_Block_ToStringShowsBraces()
    {
        var item = new DatItem
        {
            Type = DatItemType.Block,
            Name = "Section",
            Level = 0,
            Sorted = false,
        };

        var text = item.ToString();
        Assert.Contains("Section ~{", text);
        Assert.Contains("}", text);
    }

    [Fact]
    public void DatItem_Block_Sorted_ShowsCaret()
    {
        var item = new DatItem
        {
            Type = DatItemType.Block,
            Name = "Data",
            Level = 0,
            Sorted = true,
        };

        Assert.Contains("Data ^{", item.ToString());
    }

    [Fact]
    public void DatItem_Block_Robots_NoBracketPrefix()
    {
        var item = new DatItem
        {
            Type = DatItemType.Block,
            Name = "Robot",
            Level = 0,
            IsRobots = true,
        };

        var text = item.ToString();
        Assert.Contains("Robot {", text);
        Assert.DoesNotContain("~", text);
        Assert.DoesNotContain("^", text);
    }

    [Fact]
    public void DatItem_Block_WithChildren_RendersChildren()
    {
        var block = new DatItem
        {
            Type = DatItemType.Block,
            Name = "Parent",
            Level = 0,
            Sorted = false,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "a",
                    Value = "1",
                    Level = 1,
                },
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "b",
                    Value = "2",
                    Level = 1,
                },
            ],
        };

        var text = block.ToString();
        Assert.Contains("a=1", text);
        Assert.Contains("b=2", text);
    }

    [Fact]
    public void DatItem_RootLevel_NoIndentation()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Name = "",
            Level = -1,
            Children =
            [
                new DatItem
                {
                    Type = DatItemType.Pair,
                    Name = "x",
                    Value = "y",
                    Level = 0,
                },
            ],
        };

        var text = root.ToString();
        Assert.Contains("x=y", text);
        // Root level (-1) should not render braces
        Assert.DoesNotContain("{", text.Split('\n')[0]);
    }

    [Fact]
    public void DatItem_DefaultValues()
    {
        var item = new DatItem();
        Assert.Equal(string.Empty, item.Name);
        Assert.Equal(string.Empty, item.Value);
        Assert.Equal(string.Empty, item.Path);
        Assert.Empty(item.Children);
        Assert.Null(item.Parent);
        Assert.False(item.Sorted);
        Assert.False(item.IsRobots);
    }

    // =========== 2. DatFile ===========

    [Fact]
    public void DatFile_StoresFormatAndRoot()
    {
        var root = new DatItem
        {
            Type = DatItemType.Block,
            Name = "Root",
            Level = -1,
        };
        var datFile = new DatFile(root, SupportedFormats.HDMain);

        Assert.Equal(SupportedFormats.HDMain, datFile.Format);
        Assert.Same(root, datFile.Root);
    }

    [Fact]
    public void DatFile_ToString_DelegatesToRoot()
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
                    Name = "k",
                    Value = "v",
                    Level = 0,
                },
            ],
        };
        var datFile = new DatFile(root, SupportedFormats.HDMain);

        Assert.Equal(root.ToString(), datFile.ToString());
    }

    // =========== 3. Mod ===========

    [Fact]
    public void Mod_Constructor_SetsRootPath()
    {
        var mod = new Mod("/mods/testmod");
        Assert.Equal("/mods/testmod", mod.RootPath);
    }

    [Fact]
    public void Mod_DefaultValues()
    {
        var mod = new Mod("/test");
        Assert.Null(mod.ModuleInfo);
        Assert.Empty(mod.Files);
    }

    // =========== 4. ModFile ===========

    [Fact]
    public void ModFile_FullPath_CombinesModRootAndRelative()
    {
        var mod = new Mod("/mods/mymod");
        var file = new ModFile(ModFileType.RusLangDat, mod, "rus/lang.dat");

        var expected = Path.Combine("/mods/mymod", "rus/lang.dat");
        Assert.Equal(expected, file.FullPath);
    }

    [Fact]
    public void ModFile_StoresProperties()
    {
        var mod = new Mod("/test");
        var file = new ModFile(ModFileType.Scripts, mod, "scripts/test.scr");

        Assert.Equal(ModFileType.Scripts, file.FileType);
        Assert.Equal("scripts/test.scr", file.RelativePath);
        Assert.Same(mod, file.Mod);
    }

    // =========== 5. ModuleInfo ===========

    [Fact]
    public void ModuleInfo_Constructor_SetsFilePath()
    {
        var info = new ModuleInfo("/mods/test/moduleinfo.txt");
        Assert.Equal("/mods/test/moduleinfo.txt", info.FilePath);
    }

    [Fact]
    public void ModuleInfo_DefaultValues()
    {
        var info = new ModuleInfo("test.txt");
        Assert.Equal(string.Empty, info.Name);
        Assert.Equal(string.Empty, info.Author);
        Assert.Equal(string.Empty, info.Conflict);
        Assert.Equal(string.Empty, info.Dependence);
        Assert.Equal(0, info.Priority);
        Assert.Empty(info.FullDescription);
        Assert.Empty(info.FullDescriptionEng);
        Assert.Null(info.NoNormalResources);
        Assert.Empty(info.AdditionalData);
    }

    [Fact]
    public void ModuleInfo_ToString_ContainsAllFields()
    {
        var info = new ModuleInfo("test.txt")
        {
            Name = "TestMod",
            Author = "TestAuthor",
            Section = "Ships",
            Languages = "Rus,Eng",
            SmallDescription = "A test mod",
            Priority = 5,
        };

        var text = info.ToString();
        Assert.Contains("Name=TestMod", text);
        Assert.Contains("Author=TestAuthor", text);
        Assert.Contains("Section=Ships", text);
        Assert.Contains("Languages=Rus,Eng", text);
        Assert.Contains("SmallDescription=A test mod", text);
        Assert.Contains("Priority=5", text);
    }

    [Fact]
    public void ModuleInfo_ToString_OmitsSectionEngWhenEmpty()
    {
        var info = new ModuleInfo("test.txt") { Name = "Test" };
        var text = info.ToString();
        Assert.DoesNotContain("SectionEng=", text);
    }

    [Fact]
    public void ModuleInfo_ToString_IncludesSectionEngWhenSet()
    {
        var info = new ModuleInfo("test.txt") { SectionEng = "Ships" };
        var text = info.ToString();
        Assert.Contains("SectionEng=Ships", text);
    }

    [Fact]
    public void ModuleInfo_ToString_IncludesMultipleFullDescriptions()
    {
        var info = new ModuleInfo("test.txt") { FullDescription = ["Line 1", "Line 2", "Line 3"] };

        var text = info.ToString();
        Assert.Contains("FullDescription=Line 1", text);
        Assert.Contains("FullDescription=Line 2", text);
        Assert.Contains("FullDescription=Line 3", text);
    }

    [Fact]
    public void ModuleInfo_ToString_PriorityNegativeOne_ShowsEmpty()
    {
        var info = new ModuleInfo("test.txt") { Priority = -1 };
        var text = info.ToString();
        Assert.Contains("Priority=", text);
    }

    [Fact]
    public void ModuleInfo_ToString_IncludesNoNormalResourcesWhenSet()
    {
        var info = new ModuleInfo("test.txt") { NoNormalResources = 1 };
        var text = info.ToString();
        Assert.Contains("NoNormalResources=1", text);
    }

    [Fact]
    public void ModuleInfo_ToString_IncludesAdditionalData()
    {
        var info = new ModuleInfo("test.txt")
        {
            AdditionalData = new Dictionary<string, string> { ["CustomKey"] = "CustomValue" },
        };

        var text = info.ToString();
        Assert.Contains("CustomKey=CustomValue", text);
    }

    [Fact]
    public void ModuleInfo_Constants_HaveExpectedValues()
    {
        Assert.Equal("Name", ModuleInfo.KeyName);
        Assert.Equal("Author", ModuleInfo.KeyAuthor);
        Assert.Equal("Conflict", ModuleInfo.KeyConflict);
        Assert.Equal("Dependence", ModuleInfo.KeyDependence);
        Assert.Equal("Priority", ModuleInfo.KeyPriority);
        Assert.Equal("Section", ModuleInfo.KeySection);
        Assert.Equal("SectionEng", ModuleInfo.KeySectionEng);
        Assert.Equal("Languages", ModuleInfo.KeyLanguages);
        Assert.Equal("SmallDescription", ModuleInfo.KeySmallDescription);
        Assert.Equal("SmallDescriptionEng", ModuleInfo.KeySmallDescriptionEng);
        Assert.Equal("FullDescription", ModuleInfo.KeyFullDescription);
        Assert.Equal("FullDescriptionEng", ModuleInfo.KeyFullDescriptionEng);
        Assert.Equal("NoNormalResources", ModuleInfo.KeyNoNormalResources);
    }
}
