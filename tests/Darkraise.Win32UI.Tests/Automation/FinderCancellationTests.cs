using System.Diagnostics;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Ocr;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;
using Darkraise.Win32UI.Automation.Windows;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation;

static class Cancellation
{
    public static CancellationToken Already => new(canceled: true);

    public static void AssertPrompt(Action action, int boundMilliseconds = 5000)
    {
        var watch = Stopwatch.StartNew();
        Assert.ThrowsAny<OperationCanceledException>(action);
        Assert.True(watch.ElapsedMilliseconds < boundMilliseconds, $"took {watch.ElapsedMilliseconds} ms");
    }
}

public class ImageFinderCancellationTests
{
    static readonly AutoRect SmallArea = AutoRect.FromXYWH(0, 0, 16, 16);

    // Every template pixel matches except the last, so each of the ~315,000 positions compares 1,600 pixels:
    // about 17 s uncancelled in a Debug build, far longer than the 100 ms before cancellation.
    static (ImageData Screenshot, ImageData Template) SlowSearch()
    {
        var screenshot = new ImageData(Enumerable.Repeat(0xFF000000u, 600 * 600).ToArray(), 600, 600);
        var templatePixels = Enumerable.Repeat(0xFF000000u, 40 * 40).ToArray();
        templatePixels[^1] = 0xFFFFFFFF;
        return (screenshot, new ImageData(templatePixels, 40, 40));
    }

    static ImageData Oversized() => new(new uint[32 * 32], 32, 32);

    static ImageData Transparent() => new([0x00000000u], 1, 1);

    [Fact]
    public void FindInPixels_CancelledMidSearch_StopsPromptly()
    {
        var (screenshot, template) = SlowSearch();
        using var cancel = new TimedCancellation(100);
        Cancellation.AssertPrompt(() => ImageFinder.FindInPixels(screenshot, template, 0, cancel.Token), 2000);
    }

    [Fact]
    public void FindAllInPixels_CancelledMidSearch_StopsPromptly()
    {
        var (screenshot, template) = SlowSearch();
        using var cancel = new TimedCancellation(100);
        Cancellation.AssertPrompt(() => ImageFinder.FindAllInPixels(screenshot, template, 0, cancel.Token), 2000);
    }

    // A single row of 1,501 positions that each compare 1.5 million pixels.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheToleranceScans_CancelledWithinARow_StopPromptly(bool all)
    {
        var screenshot = TestImages.Solid(3000, 1000, 0xFF000000);
        var template = TestImages.Solid(1500, 1000, 0xFF000000);
        template.Pixels[^1] = 0xFFFFFFFF;
        using var cancel = new TimedCancellation(100);
        Cancellation.AssertPrompt(
            () =>
            {
                if (all)
                    ImageFinder.FindAllInPixels(screenshot, template, 0, cancel.Token);
                else
                    ImageFinder.FindInPixels(screenshot, template, 0, cancel.Token);
            },
            2000
        );
    }

    [Fact]
    public void TheToleranceScans_PreCancelled_ThrowEvenForATemplateLargerThanTheScreenshot()
    {
        var screenshot = new ImageData(new uint[4], 2, 2);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.FindInPixels(screenshot, Oversized(), 0, Cancellation.Already)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.FindAllInPixels(screenshot, Oversized(), 0, Cancellation.Already)
        );
    }

    [Fact]
    public void PublicSearches_PreCancelled_ThrowBeforeCapturing()
    {
        var template = Transparent();
        var token = Cancellation.Already;
        Assert.ThrowsAny<OperationCanceledException>(() => ImageFinder.Find(SmallArea, template, cancellationToken: token));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.Find(WindowHandle.Desktop, template, SmallArea, cancellationToken: token)
        );
        Assert.ThrowsAny<OperationCanceledException>(() => ImageFinder.FindAll(SmallArea, template, cancellationToken: token));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.FindAll(WindowHandle.Desktop, template, SmallArea, cancellationToken: token)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            ImageFinder.FindColor(SmallArea, 0xFF000000, cancellationToken: token)
        );
    }

    [Fact]
    public void WaitInArea_Cancelled_ThrowsPromptly()
    {
        using var cancel = new TimedCancellation(200);
        Cancellation.AssertPrompt(() => ImageFinder.Wait(10, SmallArea, Oversized(), cancellationToken: cancel.Token));
    }

    [Fact]
    public void WaitInWindow_Cancelled_ThrowsPromptly()
    {
        using var cancel = new TimedCancellation(200);
        Cancellation.AssertPrompt(() =>
            ImageFinder.Wait(10, WindowHandle.Desktop, Oversized(), SmallArea, cancellationToken: cancel.Token)
        );
    }

    [Fact]
    public void WaitDisappear_Cancelled_ThrowsPromptly()
    {
        // A fully transparent template matches everywhere, so it never disappears.
        using var cancel = new TimedCancellation(200);
        Cancellation.AssertPrompt(() => ImageFinder.WaitDisappear(10, SmallArea, Transparent(), cancellationToken: cancel.Token));
    }

    [Fact]
    public void WaitDisappearInWindow_Cancelled_ThrowsPromptly()
    {
        using var cancel = new TimedCancellation(200);
        Cancellation.AssertPrompt(() =>
            ImageFinder.WaitDisappear(10, WindowHandle.Desktop, Transparent(), SmallArea, cancellationToken: cancel.Token)
        );
    }
}

public class OcrFinderCancellationTests
{
    static readonly AutoRect SmallArea = AutoRect.FromXYWH(0, 0, 16, 16);

    sealed class FakeOcrEngine(OcrWord[] words, Action? onRecognize = null) : IOcrEngine
    {
        public int Calls { get; private set; }

        public OcrWord[] Recognize(ImageData image, double scale, CancellationToken cancellationToken)
        {
            Calls++;
            onRecognize?.Invoke();
            return words;
        }
    }

    static OcrWord[] Hello() => [new OcrWord("", "hello", AutoRect.FromXYWH(0, 0, 5, 5), 1)];

    [Fact]
    public void Find_WithoutCancellation_ReturnsTheMatch()
    {
        var engine = new FakeOcrEngine(Hello());
        Assert.NotNull(OcrFinder.Find(SmallArea, "hello", engine));
        Assert.NotNull(OcrFinder.Find(WindowHandle.Desktop, "hello", engine, SmallArea));
    }

    [Fact]
    public void Searches_PreCancelled_NeverRunTheEngine()
    {
        var engine = new FakeOcrEngine(Hello());
        var token = Cancellation.Already;
        Assert.ThrowsAny<OperationCanceledException>(() => OcrFinder.Find(SmallArea, "hello", engine, cancellationToken: token));
        Assert.ThrowsAny<OperationCanceledException>(() =>
            OcrFinder.Find(WindowHandle.Desktop, "hello", engine, SmallArea, cancellationToken: token)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            OcrFinder.FindAll(SmallArea, "hello", engine, cancellationToken: token)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            OcrFinder.FindAll(WindowHandle.Desktop, "hello", engine, SmallArea, cancellationToken: token)
        );
        Assert.Equal(0, engine.Calls);
    }

    [Fact]
    public void Searches_CancelledDuringRecognition_DiscardTheMatch()
    {
        using var cts = new CancellationTokenSource();
        var engine = new FakeOcrEngine(Hello(), cts.Cancel);
        var token = cts.Token;

        Assert.ThrowsAny<OperationCanceledException>(() => OcrFinder.Find(SmallArea, "hello", engine, cancellationToken: token));
        Assert.Equal(1, engine.Calls);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            OcrFinder.Find(WindowHandle.Desktop, "hello", engine, SmallArea, cancellationToken: token)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            OcrFinder.FindAll(SmallArea, "hello", engine, cancellationToken: token)
        );
        Assert.ThrowsAny<OperationCanceledException>(() =>
            OcrFinder.FindAll(WindowHandle.Desktop, "hello", engine, SmallArea, cancellationToken: token)
        );
        Assert.Equal(1, engine.Calls);
    }

    [Fact]
    public void WaitInArea_Cancelled_ThrowsPromptly()
    {
        var engine = new FakeOcrEngine([]);
        using var cancel = new TimedCancellation(200);
        Cancellation.AssertPrompt(() => OcrFinder.Wait(SmallArea, "hello", engine, 10, cancellationToken: cancel.Token));
        Assert.True(engine.Calls > 0);
    }

    [Fact]
    public void WaitInWindow_Cancelled_ThrowsPromptly()
    {
        var engine = new FakeOcrEngine([]);
        using var cancel = new TimedCancellation(200);
        Cancellation.AssertPrompt(() =>
            OcrFinder.Wait(WindowHandle.Desktop, "hello", engine, 10, SmallArea, cancellationToken: cancel.Token)
        );
        Assert.True(engine.Calls > 0);
    }
}

public class UIElementFinderCancellationTests
{
    static FakeAccessible FlatTree(int count, int cancelAt, List<string> visits, CancellationTokenSource cts)
    {
        var root = new FakeAccessible("root") { Visits = visits };
        for (var i = 0; i < count; i++)
            root.Add(new FakeAccessible($"item-{i}") { Visits = visits, OnNameRead = i == cancelAt ? cts.Cancel : null });
        return root;
    }

    static UIElementFinder NeverMatching() => new UIElementFinder(WindowHandle.Null).WithName("no-such-element");

    [Fact]
    public void FindFrom_WithoutCancellation_ReturnsTheMatch()
    {
        var visits = new List<string>();
        using var cts = new CancellationTokenSource();
        var root = FlatTree(100, -1, visits, cts);
        using var found = new UIElementFinder(WindowHandle.Null).WithName("item-50").FindFrom(root.ToElement(), cts.Token);
        Assert.NotNull(found);
        Assert.Equal("item-50", found.Name);
    }

    [Fact]
    public void FindFrom_CancelledMidSearch_StopsAtTheCurrentElement()
    {
        var visits = new List<string>();
        using var cts = new CancellationTokenSource();
        var root = FlatTree(10_000, 5, visits, cts);
        Assert.ThrowsAny<OperationCanceledException>(() => NeverMatching().FindFrom(root.ToElement(), cts.Token));
        Assert.Equal(["root", "item-0", "item-1", "item-2", "item-3", "item-4", "item-5"], visits);
    }

    [Fact]
    public void FindFrom_CancelledInANestedLevel_StopsDescending()
    {
        var visits = new List<string>();
        using var cts = new CancellationTokenSource();
        var root = new FakeAccessible("root") { Visits = visits };
        var parent = root;
        for (var level = 1; level <= 10; level++)
        {
            var node = new FakeAccessible($"level-{level}") { Visits = visits, OnNameRead = level == 3 ? cts.Cancel : null };
            parent.Add(node);
            parent = node;
        }

        Assert.ThrowsAny<OperationCanceledException>(() => NeverMatching().FindFrom(root.ToElement(), cts.Token));
        Assert.Equal(["root", "level-1", "level-2", "level-3"], visits);
    }

    [Fact]
    public void FindAllFrom_CancelledMidSearch_StopsAtTheCurrentElement()
    {
        var visits = new List<string>();
        using var cts = new CancellationTokenSource();
        var root = FlatTree(10_000, 5, visits, cts);
        Assert.ThrowsAny<OperationCanceledException>(() =>
            new UIElementFinder(WindowHandle.Null).WithName("item-*").FindAllFrom(root.ToElement(), cts.Token)
        );
        Assert.Equal(["root", "item-0", "item-1", "item-2", "item-3", "item-4", "item-5"], visits);
    }

    [Fact]
    public void FindAndFindAll_PreCancelled_Throw()
    {
        Assert.ThrowsAny<OperationCanceledException>(() => NeverMatching().Find(Cancellation.Already));
        Assert.ThrowsAny<OperationCanceledException>(() => NeverMatching().FindAll(Cancellation.Already));
    }

    [Fact]
    public void Wait_Cancelled_ThrowsPromptly()
    {
        using var cancel = new TimedCancellation(200);
        Cancellation.AssertPrompt(() => NeverMatching().Wait(10, cancel.Token));
    }
}
