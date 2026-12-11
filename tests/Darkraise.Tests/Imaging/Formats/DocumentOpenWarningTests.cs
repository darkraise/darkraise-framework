using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// A decode that recovers from corrupt data still opens, and the codec's warning reaches the caller.
public sealed class DocumentOpenWarningTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static EngineRuntime NewEngine() => EngineRuntime.Create(new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off });

    private static async Task<string> TruncatedJpegAsync()
    {
        byte[] file = await File.ReadAllBytesAsync(
            VerificationAssets.Path("conformance/jpeg/cases/photo-huff-base-420-q90-rst1-trunc-50.jpg"),
            Ct
        );
        Assert.SkipWhen(
            file.AsSpan().StartsWith("version https://git-lfs.github.com/spec/v1"u8),
            "the conformance/jpeg LFS objects are not fetched"
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-open-warning-{Guid.NewGuid():N}.jpg");
        await File.WriteAllBytesAsync(path, file, Ct);
        return path;
    }

    private static void AssertTruncatedWarning(IEnumerable<ImportWarning> warnings)
    {
        ImportWarning warning = Assert.Single(warnings);
        Assert.Equal(ImportWarningKind.RecoveredCorruptData, warning.Kind);
        Assert.Contains("jpeg.truncated", warning.Message);
    }

    [Fact]
    public async Task Truncated_jpeg_opens_with_warning()
    {
        string path = await TruncatedJpegAsync();
        try
        {
            await using var engine = NewEngine();

            var result = await engine.Documents.OpenAsync(path, ct: Ct);

            AssertTruncatedWarning(result.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task Placed_source_carries_warning()
    {
        string path = await TruncatedJpegAsync();
        try
        {
            await using var engine = NewEngine();

            using var placed = await engine.Documents.PlacedSources.LoadAsync(path, null, Ct);

            AssertTruncatedWarning(placed.Warnings);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
