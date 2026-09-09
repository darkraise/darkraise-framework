using Darkraise.Win32UI.Graphics.Direct2D;
using Xunit;

namespace Darkraise.Tests.Win32UI;

[CollectionDefinition("GraphicsFactoryLifecycle", DisableParallelization = true)]
public sealed class GraphicsFactoryLifecycleCollection;

[Collection("GraphicsFactoryLifecycle")]
public sealed class GraphicsFactoryStartupTests
{
    [Fact]
    public void ConcurrentFirstUseAlwaysPublishesBothFactories()
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            D2DFactoryManager.Shutdown();
            using var start = new ManualResetEventSlim();
            var workers = Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(() =>
            {
                start.Wait();
                Assert.NotNull(D2DFactoryManager.DWriteFactory);
                Assert.NotNull(D2DFactoryManager.D2DFactory);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
            start.Set();
            Assert.True(Task.WaitAll(workers, TimeSpan.FromSeconds(5)));
        }
    }
}
