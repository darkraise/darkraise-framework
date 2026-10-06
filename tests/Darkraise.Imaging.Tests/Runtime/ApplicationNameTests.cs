using Xunit;

namespace Darkraise.Imaging.Tests.Runtime;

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
}
