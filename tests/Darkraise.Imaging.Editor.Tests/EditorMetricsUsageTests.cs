using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>
/// Spec §4.2: the editor's view sources take pixel sizes from <see cref="EditorMetrics"/> and durations from the motion
/// tokens. A line opts out with a trailing <c>// metrics-exempt: &lt;reason&gt;</c>. A literal 0 is the absence of a
/// size, not a size, and is never reported.
/// </summary>
public sealed partial class EditorMetricsUsageTests
{
    private static readonly string EditorRoot = Path.Combine(LocateRepoRoot(), "src", "Darkraise.Imaging.Editor");

    [GeneratedRegex(@"\b(?:Min)?(?:Width|Height)\s*=(?!=)\s*-?(?<n>\d+(?:\.\d+)?)[fFdDmM]?\b")]
    private static partial Regex SizeAssignment();

    [GeneratedRegex(@"\bconst\s+int\s+\w+Px\s*=")]
    private static partial Regex PxConstant();

    [GeneratedRegex(@"\bnew\s+(?:Margin|Padding)\((?<args>[^)]*)\)")]
    private static partial Regex InsetConstruction();

    [GeneratedRegex(@"(?<![\w.])(?<n>\d+(?:\.\d+)?)[fFdDmM]?(?![\w.])")]
    private static partial Regex NumericLiteral();

    [GeneratedRegex(@"FromMilliseconds\(\s*\d")]
    private static partial Regex LiteralDuration();

    [GeneratedRegex(@"//\s*metrics-exempt:\s*\S")]
    private static partial Regex OptOut();

    [Fact]
    public void TheMetricsHoldTheSpecValues()
    {
        Assert.Equal(36, EditorMetrics.StripHeight);
        Assert.Equal(40, EditorMetrics.RailWidth);
        Assert.Equal(30, EditorMetrics.ToolSlot);
        Assert.Equal(24, EditorMetrics.IconButton);
        Assert.Equal(20, EditorMetrics.SmallIconButton);
        Assert.Equal(280, EditorMetrics.PanelWidth);
        Assert.Equal(220, EditorMetrics.PanelMinWidth);
        Assert.Equal(30, EditorMetrics.PanelHeaderHeight);
        Assert.Equal(22, EditorMetrics.FieldHeight);
        Assert.Equal(24, EditorMetrics.LayerRowSmall);
        Assert.Equal(30, EditorMetrics.LayerRowMedium);
        Assert.Equal(48, EditorMetrics.LayerRowLarge);
        Assert.Equal((20, 15), (EditorMetrics.ThumbSmallW, EditorMetrics.ThumbSmallH));
        Assert.Equal((28, 21), (EditorMetrics.ThumbMediumW, EditorMetrics.ThumbMediumH));
        Assert.Equal((56, 42), (EditorMetrics.ThumbLargeW, EditorMetrics.ThumbLargeH));
        Assert.Equal(32, EditorMetrics.ThumbRenderSmall);
        Assert.Equal(64, EditorMetrics.ThumbRenderLarge);
        Assert.Equal(24, EditorMetrics.DevelopRowHeight);
        Assert.Equal(16, EditorMetrics.RulerThickness);
        Assert.Equal(22, EditorMetrics.StatusHeight);
        Assert.Equal(16, EditorMetrics.Glyph);
        Assert.Equal(14, EditorMetrics.SmallGlyph);
        Assert.Equal(18, EditorMetrics.RailSeparator);
        Assert.Equal(22, EditorMetrics.TipPreview);
        Assert.Equal(17, EditorMetrics.ChipSize);
        Assert.Equal(280, EditorMetrics.FlyoutWidth);
        Assert.Equal(40, EditorMetrics.IconStripWidth);
        Assert.Equal(560, EditorMetrics.SearchWidth);

        Assert.Equal(new Color(0x00, 0xBC, 0xE6), EditorMetrics.GuideInk);
        Assert.Equal(new Color(0, 0, 0), EditorMetrics.AntsDark);
        Assert.Equal(new Color(255, 255, 255), EditorMetrics.AntsLight);
        Assert.Equal(new Color(0, 0, 0, 217), EditorMetrics.ReadoutPlate); // black at 85%
        Assert.Equal(new Color(255, 255, 255), EditorMetrics.ReadoutText);
    }

    [Fact]
    public void TheScannerFlagsTheRuleShapes_AndNothingElse()
    {
        Assert.NotEmpty(Scan("        Width = 96,"));
        Assert.NotEmpty(Scan("        swatch.MinHeight = 22;"));
        Assert.NotEmpty(Scan("    public const int SlotPx = 30;"));
        Assert.NotEmpty(Scan("        Margin = new Margin(4),"));
        Assert.NotEmpty(
            Scan(
                "        Padding = new Padding(\n            Tokens.SpacingSm,\n            6,\n            0,\n            0\n        ),"
            )
        );
        Assert.NotEmpty(Scan("        var delay = TimeSpan.FromMilliseconds(120);"));
        Assert.NotEmpty(Scan("        Width = 96, // metrics-exempt:")); // an opt-out needs a reason

        Assert.Empty(Scan("        Width = 0,"));
        Assert.Empty(Scan("        Width = EditorMetrics.ToolSlot,"));
        Assert.Empty(Scan("        Padding = new Padding(Tokens.SpacingSm, 0, 0, 0),"));
        Assert.Empty(Scan("        Padding = new Padding(Tokens.Space2),"));
        Assert.Empty(Scan("        CardWidth = 480,"));
        Assert.Empty(Scan("        if (control.Width == 5)"));
        Assert.Empty(
            Scan("    public const int SlotSizePx = EditorMetrics.ToolSlot; // metrics-exempt: public alias read by hosts")
        );
        Assert.Empty(Scan("    // Width = 96 was the old field width"));
        Assert.Empty(Scan("    /// <summary>Width = 96 in the old layout.</summary>"));
    }

    [Fact]
    public void TheFileSetIsTheSpecs()
    {
        var files = ScannedFiles().ToList();

        Assert.Contains("ToolRailView.cs", files);
        Assert.Contains("ToolOptionsBarView.cs", files);
        Assert.Contains("EditorMenus.cs", files);
        Assert.Contains("Canvas/CanvasControl.cs", files);
        Assert.Contains("Controls/ValueField.cs", files);
        Assert.Contains("Controls/ValueFormat.cs", files);
        Assert.Contains("Dialogs/ImageSizeDialog.View.cs", files);
        Assert.Contains("Dialogs/TextPromptDialog.cs", files);
        Assert.Contains("Panels/LayersPanelView.cs", files);
        Assert.DoesNotContain("EditorMetrics.cs", files);
        Assert.DoesNotContain("ImageEditorWorkspace.cs", files);
    }

    [Fact]
    public void TheEditorViewSourcesTakeSizesFromEditorMetrics()
    {
        var violations = ScannedFiles()
            .SelectMany(file => Scan(File.ReadAllText(Path.Combine(EditorRoot, file))).Select(v => $"{file}:{v.Line}: {v.Rule}"))
            .ToList();

        Assert.True(
            violations.Count == 0,
            "Take the size from EditorMetrics, or end the line with '// metrics-exempt: <reason>':\n"
                + string.Join('\n', violations)
        );
    }

    internal static IReadOnlyList<(int Line, string Rule)> Scan(string source)
    {
        var lines = source.Split('\n');
        var found = new List<(int Line, string Rule)>();
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (IsSkipped(line))
                continue;
            foreach (Match match in SizeAssignment().Matches(line))
                if (!IsZero(match.Groups["n"].Value))
                    found.Add((i + 1, "a literal size"));
            if (PxConstant().IsMatch(line))
                found.Add((i + 1, "a <name>Px constant"));
            if (LiteralDuration().IsMatch(line))
                found.Add((i + 1, "a literal duration"));
        }

        foreach (Match match in InsetConstruction().Matches(source))
        {
            int line = 1 + source.AsSpan(0, match.Index).Count('\n');
            if (IsSkipped(lines[line - 1]))
                continue;
            if (NumericLiteral().Matches(match.Groups["args"].Value).Any(n => !IsZero(n.Groups["n"].Value)))
                found.Add((line, "a literal Margin/Padding"));
        }

        return found;
    }

    private static bool IsSkipped(string line)
    {
        if (OptOut().IsMatch(line))
            return true;
        var trimmed = line.TrimStart();
        return trimmed.StartsWith("//", StringComparison.Ordinal)
            || trimmed.StartsWith("/*", StringComparison.Ordinal)
            || trimmed.StartsWith('*');
    }

    private static bool IsZero(string literal) => double.Parse(literal, CultureInfo.InvariantCulture) == 0;

    /// <summary>Spec §4.2: <c>*View.cs</c>, <c>*Control.cs</c>, <c>*View.*.cs</c>, <c>*Dialog*.cs</c>, everything under
    /// <c>Controls/</c>, and <c>EditorMenus.cs</c>; never <c>EditorMetrics.cs</c>.</summary>
    internal static IEnumerable<string> ScannedFiles() =>
        Directory
            .EnumerateFiles(EditorRoot, "*.cs", SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(EditorRoot, path).Replace('\\', '/'))
            .Where(path =>
                !path.StartsWith("bin/", StringComparison.Ordinal) && !path.StartsWith("obj/", StringComparison.Ordinal)
            )
            .Where(IsViewSource)
            .Order(StringComparer.Ordinal);

    private static bool IsViewSource(string relative)
    {
        string name = Path.GetFileName(relative);
        if (name == "EditorMetrics.cs")
            return false;
        return name.Contains("View.", StringComparison.Ordinal)
            || name.EndsWith("Control.cs", StringComparison.Ordinal)
            || name.Contains("Dialog", StringComparison.Ordinal)
            || relative.StartsWith("Controls/", StringComparison.Ordinal)
            || name == "EditorMenus.cs";
    }

    private static string LocateRepoRoot([CallerFilePath] string testFilePath = "")
    {
        // The assembly location first: deterministic builds remap [CallerFilePath] to a '/_/...' root that does not exist.
        foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(testFilePath) })
        {
            if (string.IsNullOrEmpty(start))
                continue;
            var dir = new DirectoryInfo(start);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Darkraise Framework.slnx")))
                dir = dir.Parent;
            if (dir is not null)
                return dir.FullName;
        }
        throw new InvalidOperationException($"No repository root above '{AppContext.BaseDirectory}' or '{testFilePath}'.");
    }
}
