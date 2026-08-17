using Darkraise.Games.SpaceRanger.Comparers;
using Darkraise.Games.SpaceRanger.Enums;
using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ComparersTests
{
    // =========== 1. ModNameEqualityComparer ===========

    [Fact]
    public void ModNameComparer_SameName_ReturnsTrue()
    {
        var mod1 = new Mod("/a") { ModuleInfo = new ModuleInfo("a") { Name = "TestMod" } };
        var mod2 = new Mod("/b") { ModuleInfo = new ModuleInfo("b") { Name = "TestMod" } };

        Assert.True(ModNameEqualityComparer.Instance.Equals(mod1, mod2));
    }

    [Fact]
    public void ModNameComparer_DifferentName_ReturnsFalse()
    {
        var mod1 = new Mod("/a") { ModuleInfo = new ModuleInfo("a") { Name = "Mod1" } };
        var mod2 = new Mod("/b") { ModuleInfo = new ModuleInfo("b") { Name = "Mod2" } };

        Assert.False(ModNameEqualityComparer.Instance.Equals(mod1, mod2));
    }

    [Fact]
    public void ModNameComparer_NullModuleInfo_ReturnsFalse()
    {
        var mod1 = new Mod("/a");
        var mod2 = new Mod("/b") { ModuleInfo = new ModuleInfo("b") { Name = "Test" } };

        Assert.False(ModNameEqualityComparer.Instance.Equals(mod1, mod2));
    }

    [Fact]
    public void ModNameComparer_BothNullModuleInfo_ReturnsFalse()
    {
        var mod1 = new Mod("/a");
        var mod2 = new Mod("/b");

        Assert.False(ModNameEqualityComparer.Instance.Equals(mod1, mod2));
    }

    [Fact]
    public void ModNameComparer_NullMod_ReturnsFalse()
    {
        var mod = new Mod("/a") { ModuleInfo = new ModuleInfo("a") { Name = "Test" } };
        Assert.False(ModNameEqualityComparer.Instance.Equals(null, mod));
        Assert.False(ModNameEqualityComparer.Instance.Equals(mod, null));
    }

    [Fact]
    public void ModNameComparer_GetHashCode_SameForSameName()
    {
        var mod1 = new Mod("/a") { ModuleInfo = new ModuleInfo("a") { Name = "TestMod" } };
        var mod2 = new Mod("/b") { ModuleInfo = new ModuleInfo("b") { Name = "TestMod" } };

        Assert.Equal(ModNameEqualityComparer.Instance.GetHashCode(mod1), ModNameEqualityComparer.Instance.GetHashCode(mod2));
    }

    [Fact]
    public void ModNameComparer_GetHashCode_NullModuleInfo_UsesRootPath()
    {
        var mod = new Mod("/test");
        var hash = ModNameEqualityComparer.Instance.GetHashCode(mod);
        Assert.Equal("/test".GetHashCode(), hash);
    }

    [Fact]
    public void ModNameComparer_Instance_IsSingleton()
    {
        Assert.Same(ModNameEqualityComparer.Instance, ModNameEqualityComparer.Instance);
    }

    // =========== 2. ModFileRelativePathEqualityComparer ===========

    [Fact]
    public void ModFilePathComparer_SamePath_ReturnsTrue()
    {
        var mod = new Mod("/test");
        var file1 = new ModFile(ModFileType.RusLangDat, mod, "rus/lang.dat");
        var file2 = new ModFile(ModFileType.RusLangDat, mod, "rus/lang.dat");

        Assert.True(ModFileRelativePathEqualityComparer.Instance.Equals(file1, file2));
    }

    [Fact]
    public void ModFilePathComparer_DifferentPath_ReturnsFalse()
    {
        var mod = new Mod("/test");
        var file1 = new ModFile(ModFileType.RusLangDat, mod, "rus/lang.dat");
        var file2 = new ModFile(ModFileType.EngLangDat, mod, "eng/lang.dat");

        Assert.False(ModFileRelativePathEqualityComparer.Instance.Equals(file1, file2));
    }

    [Fact]
    public void ModFilePathComparer_NullFile_ReturnsFalse()
    {
        var mod = new Mod("/test");
        var file = new ModFile(ModFileType.Misc, mod, "file.txt");

        Assert.False(ModFileRelativePathEqualityComparer.Instance.Equals(null, file));
        Assert.False(ModFileRelativePathEqualityComparer.Instance.Equals(file, null));
    }

    [Fact]
    public void ModFilePathComparer_GetHashCode_SameForSamePath()
    {
        var mod = new Mod("/test");
        var file1 = new ModFile(ModFileType.Scripts, mod, "scripts/test.scr");
        var file2 = new ModFile(ModFileType.Scripts, mod, "scripts/test.scr");

        Assert.Equal(
            ModFileRelativePathEqualityComparer.Instance.GetHashCode(file1),
            ModFileRelativePathEqualityComparer.Instance.GetHashCode(file2)
        );
    }

    [Fact]
    public void ModFilePathComparer_Instance_IsSingleton()
    {
        Assert.Same(ModFileRelativePathEqualityComparer.Instance, ModFileRelativePathEqualityComparer.Instance);
    }

    [Fact]
    public void ModFileRelativePath_IgnoresCase()
    {
        var mod = new Mod("/test");

        // Windows and the game treat these as one file; comparing them ordinally made a real
        // collision between two mods report as an unrelated add plus remove.
        var upper = new ModFile(ModFileType.RusLangDat, mod, @"CFG\Rus\Lang.dat");
        var lower = new ModFile(ModFileType.RusLangDat, mod, @"cfg\rus\lang.dat");

        Assert.True(ModFileRelativePathEqualityComparer.Instance.Equals(upper, lower));
        Assert.Equal(
            ModFileRelativePathEqualityComparer.Instance.GetHashCode(upper),
            ModFileRelativePathEqualityComparer.Instance.GetHashCode(lower)
        );
    }

    [Fact]
    public void ModFileRelativePath_IgnoresCase_ForCyrillic()
    {
        var mod = new Mod("/test");

        // Space Rangers mods routinely carry Cyrillic paths under CFG\Rus\; a hash that only
        // agrees with OrdinalIgnoreCase equality on ASCII would silently break Except/Intersect.
        var upper = new ModFile(ModFileType.RusLangDat, mod, @"CFG\Рус\Ланг.dat");
        var lower = new ModFile(ModFileType.RusLangDat, mod, @"cfg\рус\ланг.dat");

        Assert.True(ModFileRelativePathEqualityComparer.Instance.Equals(upper, lower));
        Assert.Equal(
            ModFileRelativePathEqualityComparer.Instance.GetHashCode(upper),
            ModFileRelativePathEqualityComparer.Instance.GetHashCode(lower)
        );
    }

    // =========== 3. DatPairPathEqualityComparer ===========

    [Fact]
    public void DatPairPathComparer_SamePathAndName_ReturnsTrue()
    {
        var item1 = new DatItem { Path = "Block.SubBlock", Name = "Key" };
        var item2 = new DatItem { Path = "Block.SubBlock", Name = "Key" };

        Assert.True(DatPairPathEqualityComparer.Instance.Equals(item1, item2));
    }

    [Fact]
    public void DatPairPathComparer_DifferentPath_ReturnsFalse()
    {
        var item1 = new DatItem { Path = "Block.A", Name = "Key" };
        var item2 = new DatItem { Path = "Block.B", Name = "Key" };

        Assert.False(DatPairPathEqualityComparer.Instance.Equals(item1, item2));
    }

    [Fact]
    public void DatPairPathComparer_DifferentName_ReturnsFalse()
    {
        var item1 = new DatItem { Path = "Block", Name = "Key1" };
        var item2 = new DatItem { Path = "Block", Name = "Key2" };

        Assert.False(DatPairPathEqualityComparer.Instance.Equals(item1, item2));
    }

    [Fact]
    public void DatPairPathComparer_NullItem_ReturnsFalse()
    {
        var item = new DatItem { Path = "Block", Name = "Key" };
        Assert.False(DatPairPathEqualityComparer.Instance.Equals(null, item));
        Assert.False(DatPairPathEqualityComparer.Instance.Equals(item, null));
    }

    [Fact]
    public void DatPairPathComparer_GetHashCode_SameForEqual()
    {
        var item1 = new DatItem { Path = "A.B", Name = "C" };
        var item2 = new DatItem { Path = "A.B", Name = "C" };

        Assert.Equal(
            DatPairPathEqualityComparer.Instance.GetHashCode(item1),
            DatPairPathEqualityComparer.Instance.GetHashCode(item2)
        );
    }

    [Fact]
    public void DatPairPathComparer_Instance_IsSingleton()
    {
        Assert.Same(DatPairPathEqualityComparer.Instance, DatPairPathEqualityComparer.Instance);
    }
}
