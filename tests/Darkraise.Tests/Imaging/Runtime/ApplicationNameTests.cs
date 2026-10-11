using Darkraise.Imaging.Diagnostics;
using Darkraise.Imaging.Gpu;
using Xunit;

namespace Darkraise.Imaging.Tests.Runtime;

[Collection("VerificationHooks")]
public sealed class ApplicationNameTests
{
    private static readonly string LocalAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    [Fact]
    public void TheFrameworksTests_RunUnderTheDefaultName()
    {
        Assert.Equal("darkraise-imaging", ImagingProcess.DefaultApplicationName);
        Assert.Equal(ImagingProcess.DefaultApplicationName, ImagingProcess.ApplicationName);
    }

    [Fact]
    public void TheDefaultName_DerivesItsOwnStrings()
    {
        const string name = ImagingProcess.DefaultApplicationName;
        Assert.Equal("DARKRAISE_IMAGING_RECOVERY_ROOT", ApplicationPaths.RecoveryRootVariable(name));
        Assert.Equal("DARKRAISE_IMAGING_MARKS", ApplicationPaths.MarksVariable(name));
        Assert.Equal("DARKRAISE_IMAGING_CRASHPOINT", ApplicationPaths.CrashPointVariable(name));
        Assert.Equal("DARKRAISE_IMAGING_FAULT", ApplicationPaths.FaultVariable(name));
        Assert.Equal("darkraise-imaging-scratch-", ApplicationPaths.ScratchFilePrefix(name));
        Assert.Equal("darkraise-imaging-worker-3", ApplicationPaths.WorkerThreadName(name, 3));
        Assert.Equal(Path.Combine(LocalAppData, "darkraise-imaging", "recovery"), ApplicationPaths.DefaultRecoveryRoot(name));
        Assert.Equal(Path.Combine(AppData, "darkraise-imaging", "export-presets.json"), ApplicationPaths.ExportPresetPath(name));
    }

    [Fact]
    public void ANamedApplication_DerivesItsStringsFromItsName()
    {
        Assert.Equal("DARKFOTO_RECOVERY_ROOT", ApplicationPaths.RecoveryRootVariable("darkfoto"));
        Assert.Equal("darkfoto-scratch-", ApplicationPaths.ScratchFilePrefix("darkfoto"));
        Assert.Equal("MY_APP2_FAULT", ApplicationPaths.FaultVariable("my-app2"));
        Assert.Equal("my-app2-worker-0", ApplicationPaths.WorkerThreadName("my-app2", 0));
    }

    [Theory]
    [InlineData("")]
    [InlineData("dark foto")]
    [InlineData("dark_foto")]
    [InlineData("darkföto")]
    [InlineData("a/b")]
    public void AnInvalidName_IsRejectedAndLeavesTheProcessNameAlone(string name)
    {
        Assert.Throws<ArgumentException>(() => ApplicationPaths.Validate(name));
        Assert.Throws<ArgumentException>(() => ApplicationPaths.ScratchFilePrefix(name));
        Assert.Throws<ArgumentException>(() => ImagingProcess.Configure(name));
        Assert.Equal(ImagingProcess.DefaultApplicationName, ImagingProcess.ApplicationName);
    }

    [Fact]
    public async Task AnEnginesOwnName_OverridesTheProcessName()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-appname-").FullName;
        try
        {
            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    ApplicationName = "override-test",
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(dir, "recovery") },
                }
            );
            Assert.Equal("override-test", engine.ApplicationName);
            Assert.StartsWith("override-test-scratch-", Path.GetFileName(engine.Scratch.FilePath), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public async Task AnEngineWithNoName_TakesTheProcessName()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-appname-").FullName;
        try
        {
            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(dir, "recovery") },
                }
            );
            Assert.Equal(ImagingProcess.ApplicationName, engine.ApplicationName);
            Assert.StartsWith("darkraise-imaging-scratch-", Path.GetFileName(engine.Scratch.FilePath), StringComparison.Ordinal);
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public async Task ANamedEngine_ResolvesItsRecoveryRootFromItsOwnVariable()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-appname-").FullName;
        string root = Path.Combine(dir, "named-root");
        Environment.SetEnvironmentVariable("ROOT_NAME_TEST_RECOVERY_ROOT", root);
        try
        {
            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    ApplicationName = "root-name-test",
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                }
            );
            Assert.Equal(root, engine.Recovery.RecoveryRoot);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ROOT_NAME_TEST_RECOVERY_ROOT", null);
            TryDelete(dir);
        }
    }

    [Fact]
    public async Task ANamedEnginesHygiene_CollectsItsOwnScratchAndSparesTheDefaultNames()
    {
        string dir = Directory.CreateTempSubdirectory("darkraise-imaging-appname-").FullName;
        try
        {
            string own = Path.Combine(dir, "override-test-scratch-agedscr00.dat");
            string other = Path.Combine(dir, "darkraise-imaging-scratch-agedscr00.dat");
            var backdated = DateTime.UtcNow - TimeSpan.FromMinutes(30);
            foreach (string path in new[] { own, other })
            {
                File.WriteAllBytes(path, new byte[16]);
                File.SetCreationTimeUtc(path, backdated);
                File.SetLastWriteTimeUtc(path, backdated);
            }

            await using var engine = global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    ApplicationName = "override-test",
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                    Recovery = new RecoveryOptions { RecoveryDirectory = Path.Combine(dir, "recovery") },
                }
            );
            engine.Hygiene.Sweep();

            Assert.False(File.Exists(own), "a named engine's hygiene should collect its own abandoned scratch");
            Assert.True(File.Exists(other), "a named engine's hygiene must not collect another name's scratch");
        }
        finally
        {
            TryDelete(dir);
        }
    }

    [Fact]
    public void AnInvalidEngineName_ThrowsBeforeCreatingScratch()
    {
        string dir = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-rt-{Guid.NewGuid():N}");
        Assert.Throws<ArgumentException>(() =>
            global::Darkraise.Imaging.Testing.TestEngines.Create(
                new EngineOptions
                {
                    ApplicationName = "bad name",
                    ScratchDirectory = dir,
                    WorkerThreads = 1,
                    Gpu = GpuMode.Off,
                }
            )
        );
        Assert.False(Directory.Exists(dir));
    }

    [Fact]
    public void VerificationHooks_ReadTheNamedApplicationsVariablesOnly()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-marks-{Guid.NewGuid():N}.log");
        try
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["OTHER_APP_MARKS"] = path }, "other-app");
            VerificationHooks.Mark("named");
            VerificationHooks.ResetForTests(new Dictionary<string, string?> { ["DARKRAISE_IMAGING_MARKS"] = path }, "other-app");
            VerificationHooks.Mark("ignored");

            var marks = File.ReadAllLines(path).Select(line => line.Split(';')[0]).ToList();
            Assert.Contains("named", marks);
            Assert.DoesNotContain("ignored", marks);
        }
        finally
        {
            VerificationHooks.ResetForTests(new Dictionary<string, string?>(), ImagingProcess.ApplicationName);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    [Fact]
    public void UseApplicationName_ReloadsTheHooksFromTheEnvironment()
    {
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-imaging-marks-{Guid.NewGuid():N}.log");
        Environment.SetEnvironmentVariable("HOOKS_RELOAD_TEST_MARKS", path);
        try
        {
            VerificationHooks.UseApplicationName("hooks-reload-test");
            VerificationHooks.Mark("reloaded");

            Assert.Contains("reloaded", File.ReadAllLines(path).Select(line => line.Split(';')[0]));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HOOKS_RELOAD_TEST_MARKS", null);
            VerificationHooks.ResetForTests(new Dictionary<string, string?>(), ImagingProcess.ApplicationName);
            if (File.Exists(path))
                File.Delete(path);
        }
    }

    private static void TryDelete(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
                Directory.Delete(dir, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
