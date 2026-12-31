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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Create_ThatFails_LeavesNothingBehind(bool failInRecovery)
    {
        string root = Directory.CreateTempSubdirectory("darkraise-imaging-rt-").FullName;
        string scratchDir = Path.Combine(root, "scratch");
        string recoveryDir = Path.Combine(root, "recovery");
        string application = $"t{Guid.NewGuid():N}"[..8];
        if (failInRecovery)
            File.WriteAllText(recoveryDir, "a file where the folder should be");
        try
        {
            Assert.ThrowsAny<Exception>(() =>
                EngineRuntime.Create(
                    new EngineOptions
                    {
                        ApplicationName = application,
                        ScratchDirectory = scratchDir,
                        WorkerThreads = 2,
                        Gpu = failInRecovery ? GpuMode.Off : GpuMode.ForceOn,
                        AcceleratorFactory = () => throw new InvalidOperationException("no device"),
                        Recovery = new RecoveryOptions { RecoveryDirectory = recoveryDir },
                    }
                )
            );

            Assert.Empty(Directory.GetFiles(scratchDir));
            if (!failInRecovery)
            {
                string session = Assert.Single(Directory.GetDirectories(recoveryDir));
                Assert.True(global::Darkraise.Imaging.Recovery.SessionLock.IsDead(Path.Combine(session, "session.lock")));
            }
            // The system lists a thread for a moment after a join of it has returned.
            if (OperatingSystem.IsLinux())
                Assert.True(
                    SpinWait.SpinUntil(
                        () =>
                            !Directory
                                .GetDirectories("/proc/self/task")
                                .Any(task => ThreadName(task).StartsWith(application, StringComparison.Ordinal)),
                        TimeSpan.FromSeconds(10)
                    ),
                    "A thread of the engine is still there."
                );
        }
        finally
        {
            TryDeleteScratchDir(root);
        }
    }

    private static string ThreadName(string task)
    {
        try
        {
            return File.ReadAllText(Path.Combine(task, "comm"));
        }
        catch (IOException)
        {
            return ""; // the thread ended
        }
    }
}
