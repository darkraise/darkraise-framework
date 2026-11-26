using Darkraise.Imaging.Gpu;
using Darkraise.Win32UI.Imaging;
using Xunit;

namespace Darkraise.Imaging.Tests.Windows;

public sealed class WindowsImagingTests
{
    [Fact]
    public async Task UseWindowsImaging_FillsText_AndTheRuntimeReportsIt()
    {
        Assert.Same(WindowsImaging.Text, new EngineOptions().UseWindowsImaging().Text);

        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        Assert.Null(bare.Text);
        Assert.False(bare.SupportsText);

        await using var windows = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }.UseWindowsImaging()
        );
        Assert.Same(WindowsImaging.Text, windows.Text);
        Assert.True(windows.SupportsText);
    }

    [Fact]
    public async Task UseWindowsImaging_FillsFonts_AndTheRuntimeExposesThem()
    {
        Assert.Same(WindowsImaging.Fonts, new EngineOptions().UseWindowsImaging().Fonts);
        await using var bare = EngineRuntime.Create(new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off });
        Assert.Null(bare.Fonts);
        await using var windows = EngineRuntime.Create(
            new EngineOptions { WorkerThreads = 2, Gpu = GpuMode.Off }.UseWindowsImaging()
        );
        Assert.Same(WindowsImaging.Fonts, windows.Fonts);
        Assert.NotEmpty(await windows.Fonts!.GetFamiliesAsync(TestContext.Current.CancellationToken));
    }

    [Fact]
    public void UseWindowsImaging_KeepsAHostsTextBackend()
    {
        var own = new DirectWriteTextBackend();

        Assert.Same(
            own,
            new EngineOptions { Text = own }
                .UseWindowsImaging()
                .Text
        );
    }
}
