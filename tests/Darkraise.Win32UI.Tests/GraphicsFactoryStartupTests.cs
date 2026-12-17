using Darkraise.Win32UI.Graphics.Direct2D;
using Xunit;

namespace Darkraise.Win32UI.Tests;

[CollectionDefinition("GraphicsFactoryLifecycle", DisableParallelization = true)]
public sealed class GraphicsFactoryLifecycleGroup;

[Collection("GraphicsFactoryLifecycle")]
public sealed class GraphicsFactoryStartupTests
{
    [Fact]
    public async Task ConcurrentFirstUseAlwaysPublishesBothFactories()
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            D2DFactoryManager.Shutdown();
            using var start = new ManualResetEventSlim();
            var workers = Enumerable
                .Range(0, 8)
                .Select(_ =>
                    Task.Factory.StartNew(
                        () =>
                        {
                            start.Wait();
                            Assert.NotNull(D2DFactoryManager.DWriteFactory);
                            Assert.NotNull(D2DFactoryManager.D2DFactory);
                        },
                        CancellationToken.None,
                        TaskCreationOptions.LongRunning,
                        TaskScheduler.Default
                    )
                )
                .ToArray();
            start.Set();
            await Task.WhenAll(workers).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
        }
    }
}
