using Darkraise.Games.SpaceRanger.Models;

namespace Darkraise.Tests.Games.SpaceRanger;

public class ModuleInfoCultureTests
{
    [Fact]
    public void ToString_UnderGermanCulture_WritesInvariantNumbers()
    {
        var info = new ModuleInfo("ModuleInfo.txt") { Priority = -5, NoNormalResources = -1 };
        string text = "";

        TestCulture.RunUnderGerman(() => text = info.ToString());

        Assert.Contains("Priority=-5", text);
        Assert.Contains("NoNormalResources=-1", text);
    }
}
