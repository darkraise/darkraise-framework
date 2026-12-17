using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Darkraise.Git.Conflicts;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// A package-lock.json-shaped merge at scale: nested JSON common text between evenly spaced conflicts, the same for
// the same arguments. Every conflict's three sides are non-empty and share no line, so every tick changes the text.
internal static class MergeScaleFixture
{
    internal const string MostFrequentWord = "version";

    internal static ConflictDocument Build(int lines, int conflicts)
    {
        var common = CommonLines(lines - conflicts);
        var regions = new List<ConflictRegion>((conflicts * 2) + 1);
        int taken = 0;
        for (int i = 0; i < conflicts; i++)
        {
            int end = (int)((long)common.Count * (i + 1) / (conflicts + 1));
            regions.Add(Common(common.GetRange(taken, end - taken)));
            taken = end;
            regions.Add(
                new ConflictRegion(ConflictRegionKind.Conflict, Side("ours", i, 0), Side("base", i, 1), Side("theirs", i, 2))
            );
        }
        regions.Add(Common(common.GetRange(taken, common.Count - taken)));
        return new ConflictDocument("package-lock.json", regions, "\n");
    }

    private static ConflictRegion Common(List<string> lines) => new(ConflictRegionKind.Common, lines, lines, lines);

    private static List<string> Side(string side, int conflict, int offset) =>
        [.. Enumerable.Range(0, 2 + ((conflict + offset) % 3)).Select(line => $"      \"{side}-{conflict}-{line}\": {line},")];

    private static List<string> CommonLines(int count)
    {
        const int PackageLines = 8;
        List<string> lines = ["{", "  \"name\": \"fixture\",", "  \"packages\": {"];
        int package = 0;
        for (; lines.Count + PackageLines + 2 <= count; package++)
            lines.AddRange([
                $"    \"node_modules/{package}\": {{",
                $"      \"version\": \"1.{package}.0\",",
                $"      \"resolved\": \"https://registry.example/{package}.tgz\",",
                $"      \"integrity\": \"sha512-{package:D12}\",",
                "      \"requires\": {",
                "        \"version\": \"^1.2.3\"",
                "      }",
                "    },",
            ]);
        while (lines.Count + 2 < count)
            lines.Add($"    \"{lines.Count}\": {{}},");
        lines.AddRange(["  }", "}"]);
        return lines;
    }
}

[Collection("ThemeManager")]
public class MergeKeystrokeMeasurementTests(ITestOutputHelper output)
{
    private static readonly string[] PassNames =
    [
        "BracketDepths",
        "SearchMatches",
        "MaxCols",
        "FoldTest",
        "VisibleRows",
        "HostLayout",
        "BracketMatch",
        "Occurrences",
    ];

    private static readonly Rectangle Viewport = new(0, 0, 1200, 700);

    // Lays its child out on every request, as a window does for the tree it hosts.
    private sealed class Host : Panel
    {
        public override void PerformLayout()
        {
            foreach (var child in Children)
            {
                child.Measure(new Size(Viewport.Width, Viewport.Height));
                child.ArrangeOverride(Viewport);
            }
        }
    }

    private static MergePanes Panes(int lines, int conflicts = 300)
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);
        var panes = new MergePanes { IsVisualNode = true, Language = CodeLanguage.Json };
        ContainerControl.PropagateVisualMode(panes);
        new Host().Add(panes);
        panes.Document = MergeScaleFixture.Build(lines, conflicts);
        panes.ResultPane.IsFocused = true;
        return panes;
    }

    private static void Paint(CodeDisplay pane) => pane.OnPaintContent(new RecordingDrawingContext(), Viewport);

    [Fact]
    public void The_fixture_has_its_shape()
    {
        var panes = Panes(30_000);

        var lines = panes.ResultPane.Code.Split('\n');
        Assert.Equal(30_000, lines.Length);
        Assert.Equal(300, panes.ConflictCount);

        var words = Regex
            .Matches(panes.ResultPane.Code, "[A-Za-z]+")
            .GroupBy(match => match.Value)
            .OrderByDescending(group => group.Count())
            .ToList();
        Assert.Equal(MergeScaleFixture.MostFrequentWord, words[0].Key);
        Assert.True(words[0].Count() > words[1].Count(), $"{words[1].Key} is as frequent");

        foreach (var region in panes.Document!.Regions.Where(region => region.Kind == ConflictRegionKind.Conflict))
        {
            Assert.InRange(region.Ours.Count, 2, 4);
            Assert.InRange(region.Theirs.Count, 2, 4);
            Assert.NotEmpty(region.Base);
            string[] all = [.. region.Ours, .. region.Base, .. region.Theirs];
            Assert.Equal(all.Length, all.Distinct().Count());
        }
    }

    [Fact]
    public void Every_named_pass_reports_calls()
    {
        var pane = Panes(3_000).ResultPane;
        pane.Find("resolved");
        Paint(pane);
        var timings = new CodePassTimings();
        pane.PassTimingsForTest = timings;

        pane.TypeAtForTest(0, 0, '\n');
        Paint(pane);

        foreach (var pass in PassNames)
            Assert.True(timings.Passes.TryGetValue(pass, out var stats) && stats.Calls >= 1, $"{pass} reported no call");
        Assert.True(timings.Passes["BracketDepths"].LinesVisited >= 1);
    }

    // The bound on a keystroke in the result pane: it allocates nothing that grows with the line count, joins no whole
    // text, and each reworked pass visits the edited and painted lines only.
    [Fact]
    public void Typing_in_the_merge_result_stays_bounded()
    {
        double small = BytesPerKeystroke(3_000);
        double large = BytesPerKeystroke(30_000);
        output.WriteLine($"bytes per keystroke: {small:F0} at 3,000 lines, {large:F0} at 30,000");

        Assert.True(large <= small * 1.1, $"{large:F0} bytes a keystroke at 30,000 lines, {small:F0} at 3,000");
    }

    private static double BytesPerKeystroke(int lines)
    {
        const int WarmUp = 20;
        const int Keystrokes = 100;
        var panes = Panes(lines);
        var pane = panes.ResultPane;
        var text = pane.Code.Split('\n');
        int line = Array.FindIndex(text, l => l.Contains(MergeScaleFixture.MostFrequentWord, StringComparison.Ordinal));
        pane.SetCaretForTest(0, 0); // the panes open at the first conflict
        pane.SetCaretForTest(line, text[line].IndexOf(MergeScaleFixture.MostFrequentWord, StringComparison.Ordinal) + 3);
        for (int i = 0; i < WarmUp; i++)
        {
            pane.TypeText("x");
            Paint(pane);
        }
        Assert.Equal(0, pane.ScrollYForTest);
        var frame = new RecordingDrawingContext();
        pane.OnPaintContent(frame, Viewport);
        int painted = frame.Texts.Where(t => t.HAlign == 2 && int.TryParse(t.Text, out _)).Select(t => t.Text).Distinct().Count();
        Assert.InRange(painted, 20, 100);
        var timings = new CodePassTimings();
        pane.PassTimingsForTest = timings;

        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < Keystrokes; i++)
        {
            pane.TypeText("x");
            Paint(pane);
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;

        CodeDisplay[] all = [panes.TheirsPane, pane, panes.OursPane];
        Assert.All(all, code => Assert.Equal(0, code.TextDocument.WholeTextJoinsForTest));
        Assert.InRange(timings.Passes["BracketDepths"].LinesVisited, 1, (1 + painted) * Keystrokes);
        Assert.Equal(0, timings.Passes.GetValueOrDefault("SearchMatches").LinesVisited);
        return allocated / (double)Keystrokes;
    }

    [Fact]
    [Trait("Category", "Timing")]
    public void Measure_every_pass()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("DARKRAISE_MEASURE") == "1", "Set DARKRAISE_MEASURE=1 to measure.");

        List<string> report = [];
        for (int run = 1; run <= 4; run++)
        {
            var small = Measure(3_000, run);
            var large = Measure(30_000, run);
            foreach (var pass in (string[])[.. PassNames, "Keystroke"])
                report.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{pass} {run} {small[pass].Ms:F3} {large[pass].Ms:F3} {small[pass].Bytes:F0} {large[pass].Bytes:F0}"
                    )
                );
        }

        foreach (var line in report)
            output.WriteLine(line);
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Darkraise Framework.slnx")))
            root = root.Parent;
        Assert.True(root?.Parent is not null, "The solution folder was not found above the test output.");
        string folder = Path.Combine(root.Parent.FullName, "sourced", ".dforge", "ep08a");
        Directory.CreateDirectory(folder);
        File.WriteAllLines(Path.Combine(folder, "pass-measurements.txt"), report);

        Assert.All(PassNames, pass => Assert.Contains(report, line => line.StartsWith(pass + " ", StringComparison.Ordinal)));
    }

    // Run 1: the caret in the most frequent word. Run 2: beside the first bracket. Run 3: run 1 under a search.
    // Run 4: run 1 with every conflict resolved, so no marker line at column 0 ends the outer fold regions early.
    private static Dictionary<string, (double Ms, double Bytes)> Measure(int lines, int run)
    {
        const int WarmUp = 20;
        const int Keystrokes = 100;
        var panes = Panes(lines);
        var pane = panes.ResultPane;
        if (run == 4)
            panes.ToggleAllAsync(theirs: true).GetAwaiter().GetResult();
        if (run == 3)
            pane.Find("resolved");
        var text = pane.Code.Split('\n');
        int line =
            run == 2 ? 0 : Array.FindIndex(text, l => l.Contains(MergeScaleFixture.MostFrequentWord, StringComparison.Ordinal));
        int column = run == 2 ? 0 : text[line].IndexOf(MergeScaleFixture.MostFrequentWord, StringComparison.Ordinal) + 3;
        pane.SetCaretForTest(0, 0); // back to the top: a tick or a search leaves the view where it edited
        pane.SetCaretForTest(line, column);
        Assert.Equal(0, pane.ScrollYForTest);

        var timings = new CodePassTimings();
        pane.PassTimingsForTest = timings;
        var ticks = PassNames.Append("Keystroke").ToDictionary(pass => pass, _ => new List<long>());
        var bytes = ticks.Keys.ToDictionary(pass => pass, _ => 0L);
        for (int i = 0; i < WarmUp + Keystrokes; i++)
        {
            timings.Reset();
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long started = Stopwatch.GetTimestamp();
            pane.TypeText("x");
            Paint(pane);
            long elapsed = Stopwatch.GetTimestamp() - started;
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            if (i < WarmUp)
                continue;
            foreach (var pass in PassNames)
            {
                ticks[pass].Add(timings.Passes.GetValueOrDefault(pass).Ticks);
                bytes[pass] += timings.AllocatedBytes(pass);
            }
            ticks["Keystroke"].Add(elapsed);
            bytes["Keystroke"] += allocated;
        }
        return ticks.Keys.ToDictionary(
            pass => pass,
            pass =>
                (ticks[pass].Order().ElementAt(Keystrokes / 2) * 1000.0 / Stopwatch.Frequency, bytes[pass] / (double)Keystrokes)
        );
    }
}
