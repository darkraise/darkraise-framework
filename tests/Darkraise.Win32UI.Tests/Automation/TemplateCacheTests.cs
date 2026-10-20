using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

public sealed class TemplateCacheTests : IDisposable
{
    static readonly DateTime Earlier = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    readonly string _folder = Path.Combine(Path.GetTempPath(), "darkraise-templates-" + Guid.NewGuid().ToString("N"));

    public TemplateCacheTests()
    {
        Directory.CreateDirectory(_folder);
        TemplateCache.Clear();
    }

    public void Dispose()
    {
        TemplateCache.Clear();
        Directory.Delete(_folder, recursive: true);
    }

    string Save(string name, ImageData image, DateTime? lastWriteUtc = null)
    {
        var path = Path.Combine(_folder, name);
        image.SaveAsPng(path);
        if (lastWriteUtc is not null)
            File.SetLastWriteTimeUtc(path, lastWriteUtc.Value);
        return path;
    }

    [Fact]
    public void Get_TheSameUnchangedFile_ReturnsTheCachedImage()
    {
        var image = TestImages.Noise(5, 4, seed: 1);
        var path = Save("a.png", image);
        var first = TemplateCache.Get(path);
        var second = TemplateCache.Get(path);
        Assert.Same(first, second);
        Assert.Equal(image.Pixels, first.Pixels);
        Assert.True(TemplateMatcher.IsFrozen(first));
    }

    [Fact]
    public void Get_AfterTheFileChanges_DecodesItAgain()
    {
        var path = Save("a.png", TestImages.Noise(5, 4, seed: 1), Earlier);
        var before = TemplateCache.Get(path);
        var replacement = TestImages.Noise(5, 4, seed: 2);
        Save("a.png", replacement, Earlier.AddMinutes(1));
        var after = TemplateCache.Get(path);
        Assert.NotSame(before, after);
        Assert.Equal(replacement.Pixels, after.Pixels);
        Assert.Equal(1, TemplateCache.CountForTest);
    }

    [Fact]
    public void Get_KeysByLastWriteTime_SoNewContentWithTheOldTimeStaysCached()
    {
        var original = TestImages.Noise(5, 4, seed: 1);
        var path = Save("a.png", original, Earlier);
        var before = TemplateCache.Get(path);
        Save("a.png", TestImages.Noise(5, 4, seed: 2), Earlier);
        Assert.Same(before, TemplateCache.Get(path));
        Assert.Equal(original.Pixels, before.Pixels);
    }

    [Fact]
    public void Get_BeyondTheCapacity_DropsTheLeastRecentlyUsed_NotTheOldest()
    {
        var paths = Enumerable
            .Range(0, TemplateCache.Capacity + 1)
            .Select(i => Save($"t{i}.png", TestImages.Solid(2, 2, TestImages.Argb(255, i, 0, 0))))
            .ToArray();
        var loaded = paths.Take(TemplateCache.Capacity).Select(TemplateCache.Get).ToArray();
        Assert.Same(loaded[0], TemplateCache.Get(paths[0]));
        var newest = TemplateCache.Get(paths[TemplateCache.Capacity]);
        Assert.Same(newest, TemplateCache.Get(paths[TemplateCache.Capacity]));
        Assert.Equal(TemplateCache.Capacity, TemplateCache.CountForTest);
        Assert.Same(loaded[0], TemplateCache.Get(paths[0]));
        Assert.NotSame(loaded[1], TemplateCache.Get(paths[1]));
        Assert.Equal(TemplateCache.Capacity, TemplateCache.CountForTest);
    }

    [Fact]
    public void Get_AMissingFile_ThrowsFileNotFound() =>
        Assert.Throws<FileNotFoundException>(() => TemplateCache.Get(Path.Combine(_folder, "missing.png")));

    [Fact]
    public void Get_AnUndecodableFile_LetsTheLoadersErrorThrough()
    {
        var path = Path.Combine(_folder, "broken.png");
        File.WriteAllBytes(path, [1, 2, 3, 4]);
        Assert.Throws<InvalidOperationException>(() => TemplateCache.Get(path));
        Assert.Equal(0, TemplateCache.CountForTest);
    }

    [Fact]
    public async Task Get_FromManyThreads_HandsOutOneImagePerFile()
    {
        var paths = Enumerable.Range(0, 4).Select(i => Save($"p{i}.png", TestImages.Noise(6, 6, seed: i))).ToArray();
        var token = TestContext.Current.CancellationToken;
        var reads = await Task.WhenAll(
            Enumerable
                .Range(0, 8)
                .Select(worker =>
                    Task.Run(() => Enumerable.Range(0, 50).SelectMany(round => paths.Select(TemplateCache.Get)).ToArray(), token)
                )
        );
        var expected = paths.Select(TemplateCache.Get).ToArray();
        foreach (var read in reads)
        {
            Assert.Equal(4 * 50, read.Length);
            for (var k = 0; k < read.Length; k++)
                Assert.Same(expected[k % 4], read[k]);
        }
    }

    [Fact]
    public void Get_ThePathInAnotherCase_ReturnsTheCachedImage()
    {
        var path = Save("a.png", TestImages.Noise(5, 4, seed: 1));
        Assert.Same(TemplateCache.Get(path), TemplateCache.Get(path.ToUpperInvariant()));
        Assert.Equal(1, TemplateCache.CountForTest);
    }

    [Fact]
    public void Get_ANullPath_ThrowsNamingTheArgument() =>
        Assert.Equal("fullPath", Assert.Throws<ArgumentNullException>(() => TemplateCache.Get(null!)).ParamName);

    [Fact]
    public void Get_WhileAnotherThreadDecodesTheSameFile_WaitsForItsImage()
    {
        var path = Save("a.png", TestImages.Noise(5, 4, seed: 1));
        var five = TimeSpan.FromSeconds(5);
        using var decoding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var secondStarted = new ManualResetEventSlim();
        var loads = 0;
        var store = new TemplateStore(
            file =>
            {
                if (Interlocked.Increment(ref loads) == 1)
                {
                    decoding.Set();
                    release.Wait(five);
                }
                return ImageLoader.LoadFromFile(file);
            },
            TemplateCache.Capacity
        );
        ImageData? first = null;
        ImageData? second = null;
        Exception? failure = null;
        var firstThread = new Thread(() => Capture(() => first = store.Get(path)));
        var secondThread = new Thread(() =>
        {
            secondStarted.Set();
            Capture(() => second = store.Get(path));
        });
        firstThread.Start();
        try
        {
            Assert.True(decoding.Wait(five));
            secondThread.Start();
            Assert.True(secondStarted.Wait(five));
            // Without the lock the second caller decodes at once; with it, it waits for the first decode.
            Thread.Sleep(300);
            Assert.Equal(1, Volatile.Read(ref loads));
        }
        finally
        {
            release.Set();
            firstThread.Join(five);
            if (secondThread.ThreadState != ThreadState.Unstarted)
                secondThread.Join(five);
        }
        Assert.Null(failure);
        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal(1, Volatile.Read(ref loads));

        // A worker that throws would end the test process; its exception is kept for the assertion above instead.
        void Capture(Action get)
        {
            try
            {
                get();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        }
    }

    [Fact]
    public void Clear_EmptiesTheCache()
    {
        var path = Save("a.png", TestImages.Noise(5, 4, seed: 1));
        var before = TemplateCache.Get(path);
        TemplateCache.Clear();
        Assert.Equal(0, TemplateCache.CountForTest);
        Assert.NotSame(before, TemplateCache.Get(path));
    }
}
