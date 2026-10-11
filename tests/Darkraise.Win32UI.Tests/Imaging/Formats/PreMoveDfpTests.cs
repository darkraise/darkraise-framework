using Darkraise.Imaging.Gpu;
using Darkraise.Imaging.Tests.Text;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// Spec §3.4: moving the engine must not change a byte darkfoto writes. Each case opens a file the
// pre-move build wrote and saves it; the result must equal what the pre-move build saved from it.
[Corpus]
public sealed class PreMoveDfpTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("raster")]
    [InlineData("psd-layered")]
    [InlineData("raw-linked")]
    public Task SavingAPreMoveFile_WritesWhatThePreMoveBuildWrote(string name) => AssertResaveAsync(name);

    // The kitchen sink holds a text layer drawn through DirectWrite with Windows-shipped fonts, so its
    // preview is pinned to the machine the fixtures were written on.
    [Theory]
    [SystemFontDependent]
    [InlineData("kitchen-sink-8")]
    [InlineData("kitchen-sink-16")]
    public Task SavingAPreMoveFileWithText_WritesWhatThePreMoveBuildWrote(string name) => AssertResaveAsync(name);

    private static async Task AssertResaveAsync(string name)
    {
        string saved = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-premove-{Guid.NewGuid():N}.dfp");
        try
        {
            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }
            );
            await PreMoveDfp.RewriteAsync(engine, PreMoveDfp.Original(name), saved, Ct);
            PreMoveDfp.AssertSamePackage(PreMoveDfp.Rewrite(name), saved);
        }
        finally
        {
            File.Delete(saved);
        }
    }
}
