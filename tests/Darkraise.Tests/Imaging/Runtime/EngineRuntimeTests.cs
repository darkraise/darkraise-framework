using Darkraise.Imaging;
using Darkraise.Imaging.Gpu;
using Xunit;

namespace Darkraise.Imaging.Tests.Runtime;

// A scratch spill here hits the process-wide fault hook that other classes in this collection arm.
[Collection("VerificationHooks")]
public sealed class EngineRuntimeTests
{
    [Fact]
    public async Task Create_BuildsPoolScratchAndDiagnostics_DisposeTearsDown()
    {
        var scratchDir = Directory.CreateTempSubdirectory("darkraise-imaging-rt-").FullName;
        try
        {
            await using var runtime = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    MemoryBudgetBytes = 512L * 1024 * 1024,
                    ScratchDirectory = scratchDir,
                    WorkerThreads = 2,
                    Gpu = GpuMode.Off,
                }
            );
            Assert.Equal(512L * 1024 * 1024, runtime.Memory.BudgetBytes);
            Assert.NotEmpty(runtime.SessionId);
            string scratchPath = runtime.Scratch.FilePath;
            Assert.True(File.Exists(scratchPath));
            await runtime.DisposeAsync();
            Assert.False(File.Exists(scratchPath)); // FR-HIST-05 hygiene baseline
        }
        finally
        {
            TryDeleteScratchDir(scratchDir);
        }
    }

    // IAsyncDisposable requires idempotence. WorkerPool.Dispose releases its semaphore once per thread
    // and then disposes it, so a second unguarded pass releases a disposed SemaphoreSlim.
    [Fact]
    public async Task DisposeAsync_IsIdempotent()
    {
        var scratchDir = Directory.CreateTempSubdirectory("darkraise-imaging-rt-").FullName;
        try
        {
            await using var runtime = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    ScratchDirectory = scratchDir,
                    WorkerThreads = 2,
                    Gpu = GpuMode.Off,
                }
            );
            await runtime.DisposeAsync();
            await runtime.DisposeAsync();
        }
        finally
        {
            TryDeleteScratchDir(scratchDir);
        }
    }

    [Fact]
    public async Task DefaultBudget_IsSeventyPercentOfPhysicalRam()
    {
        var runtime = global::Darkraise.Imaging.Testing.TestEngines.Create(new EngineOptions { WorkerThreads = 1 });
        long physical = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        Assert.InRange(runtime.Memory.BudgetBytes, (long)(physical * 0.65), (long)(physical * 0.75));
        await runtime.DisposeAsync();
    }

    [Fact]
    public async Task GpuOff_NeverInvokesAcceleratorFactory()
    {
        bool invoked = false;
        var runtime = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions
            {
                WorkerThreads = 1,
                Gpu = GpuMode.Off,
                AcceleratorFactory = () =>
                {
                    invoked = true;
                    return null!;
                },
            }
        );
        Assert.False(invoked);
        Assert.Null(runtime.Accelerator);
        await runtime.DisposeAsync();
    }

    [Fact]
    public async Task Create_CarriesTheUndoStepsAndTheScratchLimit()
    {
        var scratchDir = Directory.CreateTempSubdirectory("darkraise-imaging-rt-").FullName;
        try
        {
            await using var runtime = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    ScratchDirectory = scratchDir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    UndoSteps = 3,
                    ScratchLimitBytes = 128 * 1024,
                }
            );

            Assert.Equal(3, runtime.UndoSteps);
            long first = runtime.Scratch.Spill(new byte[64 * 1024]);
            runtime.Scratch.Spill(new byte[64 * 1024]);
            Assert.Throws<ScratchStorageException>(() => runtime.Scratch.Spill(new byte[64 * 1024]));
            runtime.Scratch.Free(first);
        }
        finally
        {
            TryDeleteScratchDir(scratchDir);
        }
    }

    [Fact]
    public async Task Create_WithNoLimitsGiven_SetsNone()
    {
        await using var runtime = global::Darkraise.Imaging.Testing.TestEngines.Create(
            new EngineOptions { WorkerThreads = 1, Gpu = GpuMode.Off }
        );

        Assert.Null(runtime.UndoSteps);
    }

    // Guarded, like every other scratch delete in the suite: a delete that throws from a finally replaces
    // the assertion that actually failed.
    private static void TryDeleteScratchDir(string dir)
    {
        try
        {
            Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
