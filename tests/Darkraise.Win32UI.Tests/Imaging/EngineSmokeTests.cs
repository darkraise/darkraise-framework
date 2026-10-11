using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Xunit;

namespace Darkraise.Imaging.Tests;

public sealed class EngineSmokeTests
{
    [Fact]
    public void EngineInfo_Version_IsStage0()
    {
        Assert.Equal("0.0.0-stage0", EngineInfo.Version);
    }

    [Fact]
    public void Mark_WhenMarksEnvUnset_IsNoOp()
    {
        VerificationHooks.Mark("stage0.smoke"); // must not throw when DARKRAISE_IMAGING_MARKS is unset
    }
}
