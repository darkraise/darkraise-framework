using Darkraise.Imaging;
using Darkraise.Imaging.Diagnostics;
using Xunit;

namespace Darkraise.Imaging.Tests.Diagnostics;

[Collection("VerificationHooks")]
public sealed class DiagnosticsTests
{
    [Fact]
    public void EngineDiagnostics_CountersIncrementAtomically()
    {
        var diag = new EngineDiagnostics();
        Parallel.For(0, 1000, _ => diag.AddTilesRecomposited(1));
        Assert.Equal(1000, diag.TilesRecomposited);
        diag.ResetForTests();
        Assert.Equal(0, diag.TilesRecomposited);
    }

    [Fact]
    public void FaultPoint_FiresOnNthHitOnly()
    {
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                ["DARKFOTO_FAULT"] = "scratch.write=112:2", // 112 = ERROR_DISK_FULL
            }
        );
        Assert.False(VerificationHooks.FaultPoint("scratch.write", out _));
        Assert.True(VerificationHooks.FaultPoint("scratch.write", out var error));
        Assert.Equal(112, error);
        Assert.False(VerificationHooks.FaultPoint("other.point", out _));
        VerificationHooks.ResetForTests(new Dictionary<string, string?>());
    }

    [Fact]
    public void ExceptionTaxonomy_DerivesFromEngineBase()
    {
        Assert.IsAssignableFrom<ImagingException>(new ScratchStorageException("scratch full"));
        Assert.IsAssignableFrom<ImagingException>(new GpuUnavailableException("no adapter"));
    }

    [Fact]
    public void Mark_ConcurrentCalls_WriteAllLinesWithoutThrowing()
    {
        var tempPath = Path.Combine(Path.GetTempPath(), $"darkfoto-marks-{Guid.NewGuid():N}.log");
        try
        {
            VerificationHooks.ResetForTests(
                new Dictionary<string, string?> { ["DARKFOTO_MARKS"] = tempPath }
            );
            Parallel.For(0, 500, i => VerificationHooks.Mark($"m{i}"));

            var lines = File.ReadAllLines(tempPath);
            var nonEmpty = lines.Count(l => !string.IsNullOrWhiteSpace(l));
            Assert.Equal(500, nonEmpty);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            try
            {
                File.Delete(tempPath);
            }
            catch (IOException) { }
        }
    }
}
