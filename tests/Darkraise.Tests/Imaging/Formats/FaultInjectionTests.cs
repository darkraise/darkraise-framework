using Darkraise.Imaging;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Formats;

// NFR-08 / FR-FILE-02 (doc 01/10): a read-only, locked, or full destination on the save and export paths
// must fail with a TYPED exception, leave any previously-saved file byte-identical, and never leak a temp
// file. Read-only and file-in-use are proven with REAL OS-level injection (doc 14 §Crash- & fault-
// injection: "Read-only and file-in-use cases use real injections [...] attribute set / exclusive open
// handle held by the runner") rather than through VerificationHooks — `file.readonly`/`file.in-use` are
// fault-registry entries with no production call site, by design. Disk-full has no realistic
// in-process real injection, so it goes through the `save.temp-write` fault point AtomicFile.WriteTemp
// already wires up.
[Collection("VerificationHooks")]
public sealed class FaultInjectionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task SaveAsync_OnFileInUseDestination_ThrowsTyped_LeavesOriginalIntact()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a Unix rename ignores the advisory lock on its destination");
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(256, 256),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        await engine.Documents.SaveAsync(doc, path, ct: Ct);
        byte[] original = await File.ReadAllBytesAsync(path, Ct);
        Assert.NotEmpty(original);
        try
        {
            var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            try
            {
                await Assert.ThrowsAsync<FileInUseException>(() => engine.Documents.SaveAsync(doc, path, ct: Ct));
            }
            finally
            {
                locked.Dispose();
            }
            byte[] after = await File.ReadAllBytesAsync(path, Ct);
            Assert.Equal(original.Length, after.Length);
            Assert.Equal(original, after);
            Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"{Path.GetFileName(path)}.tmp-*"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ExportAsync_OnReadOnlyDestination_ThrowsTyped_LeavesOriginalIntact()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a Unix rename replaces a read-only destination");
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        try
        {
            var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
            string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
            var settings = new ExportSettings(
                FileFormat.Png,
                new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
                Resize: null,
                MetadataPolicy.StripAll,
                ExportColorMode.KeepWorkingProfile
            );
            await svc.ExportAsync(revision, path, settings, null, Ct);
            byte[] original = await File.ReadAllBytesAsync(path, Ct);
            Assert.NotEmpty(original);
            try
            {
                File.SetAttributes(path, FileAttributes.ReadOnly);
                await Assert.ThrowsAsync<ReadOnlyDestinationException>(() => svc.ExportAsync(revision, path, settings, null, Ct));
                File.SetAttributes(path, FileAttributes.Normal);
                byte[] after = await File.ReadAllBytesAsync(path, Ct);
                Assert.Equal(original.Length, after.Length);
                Assert.Equal(original, after);
                Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"{Path.GetFileName(path)}.tmp-*"));
            }
            finally
            {
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
            }
        }
        finally
        {
            revision.Release();
        }
    }

    [Fact]
    public async Task ExportAsync_OnFileInUseDestination_ThrowsTyped_LeavesOriginalIntact()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "a Unix rename ignores the advisory lock on its destination");
        var (_, revision) = TestDocs.TwoLayerRgb8(px: 64);
        var svc = new ExportService(TestEngines.Registry, new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.png");
        var settings = new ExportSettings(
            FileFormat.Png,
            new PngOptions(PixelDepthOption.Bpc8, Alpha: true),
            Resize: null,
            MetadataPolicy.StripAll,
            ExportColorMode.KeepWorkingProfile
        );
        try
        {
            await svc.ExportAsync(revision, path, settings, null, Ct);
            byte[] original = await File.ReadAllBytesAsync(path, Ct);
            Assert.NotEmpty(original);
            var locked = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            try
            {
                await Assert.ThrowsAsync<FileInUseException>(() => svc.ExportAsync(revision, path, settings, null, Ct));
            }
            finally
            {
                locked.Dispose();
            }
            byte[] after = await File.ReadAllBytesAsync(path, Ct);
            Assert.Equal(original.Length, after.Length);
            Assert.Equal(original, after);
            Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"{Path.GetFileName(path)}.tmp-*"));
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    // Complements AtomicSaveTests.Save_OnInjectedWriteFault_ThrowsDiskFull_AndCleansUpTemp, which fails on
    // a path with no prior save and so cannot exercise the byte-identical assertion. Here the destination
    // already holds a real prior save when the fault fires, proving the failed write never touches it —
    // the fault trips inside WriteTemp, entirely before AtomicFile.Replace's rename step.
    [Fact]
    public async Task SaveAsync_OnDiskFullFault_ThrowsTyped_LeavesPreviouslySavedFileIntact()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        await engine.Documents.SaveAsync(doc, path, ct: Ct);
        byte[] original = await File.ReadAllBytesAsync(path, Ct);
        Assert.NotEmpty(original);
        VerificationHooks.ResetForTests(
            new Dictionary<string, string?>
            {
                // Scoped to THIS engine: unscoped, any parallel save consumed the injection.
                ["DARKRAISE_IMAGING_FAULT"] = $"save.temp-write@{engine.SessionId}={IoErrors.DiskFullError}:1",
            }
        );
        try
        {
            await Assert.ThrowsAsync<DiskFullException>(() => engine.Documents.SaveAsync(doc, path, ct: Ct));
            byte[] after = await File.ReadAllBytesAsync(path, Ct);
            Assert.Equal(original.Length, after.Length);
            Assert.Equal(original, after);
            Assert.Empty(Directory.GetFiles(Path.GetTempPath(), $"{Path.GetFileName(path)}.tmp-*"));
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            File.Delete(path);
        }
    }

    // Fault-id isolation (regression guard for the cross-subsystem collision). The document-save temp
    // write and doc-01's ScratchFile spill once shared the fault id "scratch.write" over one global hit
    // counter, so a scratch-aimed injection armed by one test was consumed by a concurrent real save on
    // another thread: the save faulted with a phantom disk-full while the injecting test silently lost
    // its own hit. Arming the SCRATCH id and requiring the save to SUCCEED fails on the shared-id code
    // and passes once the save path owns "save.temp-write".
    [Fact]
    public async Task ScratchSpillFault_DoesNotFireDocumentSavePath()
    {
        await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );
        var doc = await engine.Documents.CreateAsync(
            new SizeI(128, 128),
            72,
            ColorDepth.Bpc8,
            ColorProfileId.SRgb,
            BackgroundFill.White,
            Ct
        );
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-{Guid.NewGuid():N}.dfp");
        VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_FAULT"] = "scratch.write=112:1" });
        try
        {
            var result = await engine.Documents.SaveAsync(doc, path, ct: Ct);
            Assert.True(File.Exists(path)); // the scratch-path fault must not reach the save path
            Assert.True(result.BytesWritten > 0);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>());
            File.Delete(path);
        }
    }
}
