using System.Runtime.InteropServices;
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
    public async Task Get_WhileAnotherFileDecodes_DoesNotWaitForIt()
    {
        var slow = Save("slow.png", TestImages.Noise(5, 4, seed: 1));
        var quick = Save("quick.png", TestImages.Noise(5, 4, seed: 2));
        var five = TimeSpan.FromSeconds(5);
        using var decoding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var store = new TemplateStore(
            file =>
            {
                if (file.EndsWith("slow.png", StringComparison.OrdinalIgnoreCase))
                {
                    decoding.Set();
                    release.Wait(five);
                }
                return ImageLoader.LoadFromFile(file);
            },
            TemplateCache.Capacity
        );
        var slowGet = Task.Run(() => store.Get(slow));
        try
        {
            Assert.True(decoding.Wait(five));
            var quickGet = Task.Run(() => store.Get(quick));
            Assert.True(
                quickGet == await Task.WhenAny(quickGet, Task.Delay(TimeSpan.FromSeconds(2))),
                "the other file waited for the slow decode"
            );
            Assert.NotNull(await quickGet);
        }
        finally
        {
            release.Set();
            await slowGet.WaitAsync(five);
        }
    }

    [Fact]
    public void Get_WhileAnotherThreadDecodesTheSameFile_WaitsForItsImage()
    {
        var path = Save("a.png", TestImages.Noise(5, 4, seed: 1));
        var five = TimeSpan.FromSeconds(5);
        using var decoding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var waiting = new ManualResetEventSlim();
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
        store.WaitingForAnotherDecode = waiting.Set;
        ImageData? first = null;
        ImageData? second = null;
        Exception? failure = null;
        var firstThread = new Thread(() => Capture(() => first = store.Get(path)));
        var secondThread = new Thread(() =>
        {
            Capture(() => second = store.Get(path));
        });
        firstThread.Start();
        try
        {
            Assert.True(decoding.Wait(five));
            secondThread.Start();
            Assert.True(waiting.Wait(five), "the second caller did not wait for the first decode");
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
    public void Get_AfterAFailedDecode_DecodesAgainOnTheNextCall()
    {
        var path = Save("a.png", TestImages.Noise(5, 4, seed: 1));
        var loads = 0;
        var store = new TemplateStore(
            file => ++loads == 1 ? throw new InvalidOperationException("The first decode fails.") : ImageLoader.LoadFromFile(file),
            TemplateCache.Capacity
        );

        Assert.Throws<InvalidOperationException>(() => store.Get(path));
        var image = store.Get(path);

        Assert.Same(image, store.Get(path));
        Assert.Equal(2, loads);
        Assert.Equal(1, store.CountForTest);
    }

    [Fact]
    public async Task Clear_DuringADecode_KeepsItsImageOutOfTheCache()
    {
        var path = Save("a.png", TestImages.Noise(5, 4, seed: 1));
        var five = TimeSpan.FromSeconds(5);
        using var decoding = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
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
        var during = Task.Run(() => store.Get(path));
        try
        {
            Assert.True(decoding.Wait(five));
            store.Clear();
        }
        finally
        {
            release.Set();
        }
        var image = await during.WaitAsync(five);

        Assert.NotNull(image);
        Assert.Equal(0, store.CountForTest);
        Assert.NotSame(image, store.Get(path));
        Assert.Equal(2, Volatile.Read(ref loads));
    }

    [Fact]
    public async Task Get_OfAFileReplacedDuringItsDecode_CachesTheNewerVersion()
    {
        var path = Save("a.png", TestImages.Noise(5, 4, seed: 1), Earlier);
        var five = TimeSpan.FromSeconds(5);
        using var olderDecoding = new ManualResetEventSlim();
        using var releaseOlder = new ManualResetEventSlim();
        using var newerDecoding = new ManualResetEventSlim();
        using var releaseNewer = new ManualResetEventSlim();
        var loads = 0;
        var store = new TemplateStore(
            file =>
            {
                var load = Interlocked.Increment(ref loads);
                if (load == 1)
                {
                    olderDecoding.Set();
                    releaseOlder.Wait(five);
                }
                else if (load == 2)
                {
                    newerDecoding.Set();
                    releaseNewer.Wait(five);
                }
                return ImageLoader.LoadFromFile(file);
            },
            TemplateCache.Capacity
        );
        var older = Task.Run(() => store.Get(path));
        Task<ImageData> newer;
        try
        {
            Assert.True(olderDecoding.Wait(five));
            Save("a.png", TestImages.Noise(5, 4, seed: 2), Earlier.AddMinutes(1));
            newer = Task.Run(() => store.Get(path));
            Assert.True(newerDecoding.Wait(five), "the newer version waited for the older version's decode");
            // The older decode ends first, while the newer one is still pending: it must not take the newer one's place.
            releaseOlder.Set();
            await older.WaitAsync(five);
        }
        finally
        {
            releaseOlder.Set();
            releaseNewer.Set();
        }
        var newest = await newer.WaitAsync(five);

        Assert.Same(newest, store.Get(path));
        Assert.Equal(2, Volatile.Read(ref loads));
        Assert.Equal(1, store.CountForTest);
    }

    [Fact]
    public void Get_ThroughASymbolicLink_KeysTheTargetAndSeesItChange()
    {
        var target = Save("target.png", TestImages.Noise(5, 4, seed: 1), Earlier);
        var link = Path.Combine(_folder, "link.png");
        try
        {
            File.CreateSymbolicLink(link, target);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Assert.Skip("Making a symbolic link needs Developer Mode or elevation: " + exception.Message);
        }
        var viaTarget = TemplateCache.Get(target);
        Assert.Same(viaTarget, TemplateCache.Get(link));
        Assert.Equal(1, TemplateCache.CountForTest);
        var replacement = TestImages.Noise(5, 4, seed: 2);
        Save("target.png", replacement, Earlier.AddMinutes(1));
        Assert.Equal(replacement.Pixels, TemplateCache.Get(link).Pixels);
    }

    [Fact]
    public void Get_ThroughAShortName_KeysTheLongName()
    {
        var path = Save("a-long-template-name.png", TestImages.Noise(5, 4, seed: 1));
        var shortPath = ShortPath(path);
        Assert.SkipWhen(
            shortPath is null || string.Equals(shortPath, path, StringComparison.OrdinalIgnoreCase),
            "The volume makes no 8.3 names."
        );
        Assert.Same(TemplateCache.Get(path), TemplateCache.Get(shortPath!));
        Assert.Equal(1, TemplateCache.CountForTest);
    }

    static string? ShortPath(string path)
    {
        var buffer = new char[1024];
        var length = GetShortPathNameW(path, buffer, (uint)buffer.Length);
        return length == 0 || length >= buffer.Length ? null : new string(buffer, 0, (int)length);
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern uint GetShortPathNameW(string longPath, char[] shortPath, uint length);

    [Fact]
    public void Get_ThroughAJunction_KeysTheTarget()
    {
        var target = Path.Combine(_folder, "target");
        Directory.CreateDirectory(target);
        var file = Path.Combine(target, "t.png");
        TestImages.Noise(5, 4, seed: 1).SaveAsPng(file);
        var junction = Path.Combine(_folder, "junction");
        var failure = MakeJunction(junction, target);
        Assert.SkipWhen(failure is not null, "Making a directory junction failed: " + failure);
        try
        {
            Assert.Same(TemplateCache.Get(file), TemplateCache.Get(Path.Combine(junction, "t.png")));
            Assert.Equal(1, TemplateCache.CountForTest);
        }
        finally
        {
            Directory.Delete(junction);
        }
    }

    // A junction, unlike a symbolic link, needs neither Developer Mode nor elevation. Null on success, else the reason.
    static string? MakeJunction(string junction, string target)
    {
        var start = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{target}\"")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        using var process = System.Diagnostics.Process.Start(start);
        if (process is null)
            return "cmd.exe did not start";
        if (!process.WaitForExit(10_000))
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit(5_000);
            return "mklink timed out";
        }
        return process.ExitCode == 0 && Directory.Exists(junction) ? null : $"mklink exited with {process.ExitCode}";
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
