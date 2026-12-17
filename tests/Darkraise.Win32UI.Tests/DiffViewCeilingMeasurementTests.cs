using System.Diagnostics;
using System.Globalization;
using Darkraise.Git.Diff;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UI.Tests.DiffLayoutTests;

namespace Darkraise.Win32UI.Tests;

// The largest diff a host may still offer to show: past these limits it opens the diff outside the view instead.
[Collection("ThemeManager")]
public sealed class DiffViewCeilingMeasurementTests(ITestOutputHelper output)
{
    private const int CeilingLines = 1_000_000;
    private const int CeilingBytes = 50 * 1024 * 1024;
    private const long MaxRise = 400L * 1024 * 1024;

    [Fact]
    [Trait("Category", "Timing")]
    public async Task A_diff_at_the_ceiling_fits_the_memory_target()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("DARKRAISE_MEASURE") == "1", "Set DARKRAISE_MEASURE=1 to measure.");
        ThemeManager.Initialize();
        await ShowAsync(Synthetic(30_000, 30_000 * 50));
        var before = PrivateBytes();

        var diff = Synthetic(CeilingLines, CeilingBytes);
        var view = await ShowAsync(diff);
        var rise = PrivateBytes() - before;

        Assert.Equal(CeilingLines / 2 + 1, view.Rows.Count);
        GC.KeepAlive(view);
        GC.KeepAlive(diff);
        var result = string.Create(
            CultureInfo.InvariantCulture,
            $"{CeilingLines} lines, {CeilingBytes / 1048576} MiB: private memory rose {rise / 1048576.0:F1} MB"
        );
        output.WriteLine(result);
        // A passing test's output is not shown, so the figure is kept beside the test assembly.
        File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "diff-ceiling.txt"), result);
        Assert.True(rise <= MaxRise, result);
    }

    private static async Task<DiffView> ShowAsync(FileDiff diff)
    {
        Action? swap = null;
        var view = new DiffView
        {
            MarshalForTest = action => swap = action,
            Mode = DiffViewMode.SideBySide,
            Diff = diff,
        };
        view.ArrangeOverride(new Rectangle(0, 0, 1920, 1080));
        await view.LayoutBuildForTest;
        swap?.Invoke();
        view.PaintForTest(new RecordingDrawingContext());
        return view;
    }

    private static long PrivateBytes()
    {
        GC.Collect(2, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        using var process = Process.GetCurrentProcess();
        return process.PrivateMemorySize64;
    }

    // Runs of ten deleted and ten added lines, each with a string of its own, as a read gives them.
    private static FileDiff Synthetic(int lines, int bytes)
    {
        var all = new DiffLine[lines];
        var (shorter, longer) = (bytes / lines, bytes % lines);
        var (old, added) = (0, 0);
        for (var i = 0; i < lines; i++)
        {
            var text = i.ToString(CultureInfo.InvariantCulture).PadRight(shorter + (i < longer ? 1 : 0), 'x');
            all[i] = i / 10 % 2 == 0 ? Deleted(++old, text) : Added(++added, text);
        }
        return Diff(new DiffHunk(1, old, 1, added, "@@ ceiling @@", all));
    }
}
