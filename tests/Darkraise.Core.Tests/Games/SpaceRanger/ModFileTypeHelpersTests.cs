using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Helpers;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ModFileTypeHelpersTests
{
    [Fact]
    public void GetFileType_ModuleInfo_ReturnsModuleInfo()
    {
        Assert.Equal(ModFileType.ModuleInfo, ModFileTypeHelpers.GetFileType("moduleinfo.txt"));
    }

    [Fact]
    public void GetFileType_ModuleInfo_CaseInsensitive()
    {
        Assert.Equal(ModFileType.ModuleInfo, ModFileTypeHelpers.GetFileType("ModuleInfo.txt"));
        Assert.Equal(ModFileType.ModuleInfo, ModFileTypeHelpers.GetFileType("MODULEINFO.TXT"));
    }

    [Theory]
    [InlineData("eng/lang.dat", ModFileType.EngLangDat)]
    [InlineData("rus/lang.dat", ModFileType.RusLangDat)]
    public void GetFileType_LangDat_DetectsLanguage(string path, ModFileType expected)
    {
        Assert.Equal(expected, ModFileTypeHelpers.GetFileType(path));
    }

    [Theory]
    [InlineData("robots/some_robot.txt", ModFileType.Robots)]
    [InlineData("Robots/another.txt", ModFileType.Robots)]
    public void GetFileType_Robots_DetectsRobotsDirectory(string path, ModFileType expected)
    {
        Assert.Equal(expected, ModFileTypeHelpers.GetFileType(path));
    }

    [Theory]
    [InlineData("matrix/data.txt", ModFileType.Matrix)]
    [InlineData("Matrix/file.dat", ModFileType.Matrix)]
    public void GetFileType_Matrix_DetectsMatrixDirectory(string path, ModFileType expected)
    {
        Assert.Equal(expected, ModFileTypeHelpers.GetFileType(path));
    }

    [Theory]
    [InlineData("main.dat", ModFileType.MainDat)]
    [InlineData("main.txt", ModFileType.MainDat)]
    public void GetFileType_Main_DetectsMainFile(string path, ModFileType expected)
    {
        Assert.Equal(expected, ModFileTypeHelpers.GetFileType(path));
    }

    [Theory]
    [InlineData("cachedata.dat", ModFileType.CacheDataDat)]
    [InlineData("cachedata.txt", ModFileType.CacheDataDat)]
    public void GetFileType_CacheData_DetectsCacheDataFile(string path, ModFileType expected)
    {
        Assert.Equal(expected, ModFileTypeHelpers.GetFileType(path));
    }

    [Theory]
    [InlineData("script.scr", ModFileType.Scripts)]
    [InlineData("server.svr", ModFileType.Scripts)]
    public void GetFileType_Scripts_DetectsScriptExtensions(string path, ModFileType expected)
    {
        Assert.Equal(expected, ModFileTypeHelpers.GetFileType(path));
    }

    [Theory]
    [InlineData("image.gai", ModFileType.Assets)]
    [InlineData("icon.gi", ModFileType.Assets)]
    [InlineData("photo.png", ModFileType.Assets)]
    [InlineData("pic.jpg", ModFileType.Assets)]
    [InlineData("bitmap.bmp", ModFileType.Assets)]
    public void GetFileType_Assets_DetectsAssetExtensions(string path, ModFileType expected)
    {
        Assert.Equal(expected, ModFileTypeHelpers.GetFileType(path));
    }

    [Theory]
    [InlineData("readme.md")]
    [InlineData("config.ini")]
    [InlineData("unknown.xyz")]
    public void GetFileType_UnknownFile_ReturnsMisc(string path)
    {
        Assert.Equal(ModFileType.Misc, ModFileTypeHelpers.GetFileType(path));
    }
}
