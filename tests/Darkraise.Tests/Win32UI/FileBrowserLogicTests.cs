using Darkraise.Win32UI.Dialogs;

namespace Darkraise.Tests.Win32UI;

public class FileBrowserLogicTests
{
    // ── Filters ──

    [Fact]
    public void ParseFilter_SplitsLabelPatternPairs()
    {
        var f = FileBrowserLogic.ParseFilter("Images (*.png)|*.png;*.jpg|All files|*.*");
        Assert.Equal(2, f.Length);
        Assert.Equal("Images (*.png)", f[0].Label);
        Assert.Equal(new[] { "*.png", "*.jpg" }, f[0].Patterns);
        Assert.Equal(new[] { "*.*" }, f[1].Patterns);
    }

    [Fact]
    public void ParseFilter_NullOrEmpty_DefaultsToAllFiles()
    {
        var f = FileBrowserLogic.ParseFilter(null);
        Assert.Single(f);
        Assert.Equal(new[] { "*.*" }, f[0].Patterns);
    }

    [Theory]
    [InlineData("photo.png", new[] { "*.png" }, true)]
    [InlineData("photo.PNG", new[] { "*.png" }, true)]
    [InlineData("photo.jpg", new[] { "*.png" }, false)]
    [InlineData("anything.bin", new[] { "*.*" }, true)]
    [InlineData("Makefile", new[] { "Makefile" }, true)]
    public void MatchesFilter_HonorsPatterns(string name, string[] patterns, bool expected) =>
        Assert.Equal(expected, FileBrowserLogic.MatchesFilter(name, patterns));

    // Zero-break pin: none of these queries contain '*' or '?', so behaviour must stay byte-identical
    // to the pre-wildcard substring-only implementation.
    [Theory]
    [InlineData("Report.txt", "rep", true)]
    [InlineData("Report.txt", "ZZ", false)]
    [InlineData("Report.txt", "", true)]
    [InlineData("Report.txt", "REPORT.TXT", true)]
    [InlineData("x", "", true)]
    public void MatchesSearch_IsCaseInsensitiveContains(string name, string query, bool expected) =>
        Assert.Equal(expected, FileBrowserLogic.MatchesSearch(name, query));

    [Theory]
    [InlineData("readme.md", "*.md", true)]
    [InlineData("readme.md", "*.txt", false)]
    [InlineData("report1.txt", "report?.txt", true)]
    [InlineData("report10.txt", "report?.txt", false)] // '?' is exactly one char; "10" is two
    [InlineData("a2026b", "*2026*", true)]
    [InlineData("README.MD", "*.md", true)] // case-insensitive, matching today's OrdinalIgnoreCase
    [InlineData("readme.md", "**.md", true)] // consecutive stars
    [InlineData("anything.ext", "*", true)] // lone star
    [InlineData("", "*", true)] // lone star against an empty name
    [InlineData("x", "***", true)] // pattern that is only wildcards
    [InlineData("", "***", true)]
    [InlineData("report1.txt", "report*", true)] // trailing star
    [InlineData("report", "report*", true)] // trailing star with nothing left to consume
    [InlineData("ab", "abc*", false)] // name shorter than the pattern's literal prefix
    [InlineData("a", "a?", false)] // name shorter than the pattern: '?' has nothing left to consume
    [InlineData("abc", "*abcd", false)] // star swallows the name, but the literal tail still doesn't fit
    [InlineData("x", "?", true)]
    [InlineData("xy", "?", false)] // name longer than a single '?'
    public void MatchesSearch_SupportsStarAndQuestionMarkWildcards(string name, string query, bool expected) =>
        Assert.Equal(expected, FileBrowserLogic.MatchesSearch(name, query));

    // ── Formatting ──

    [Theory]
    [InlineData(0, "0 B")]
    [InlineData(512, "512 B")]
    [InlineData(4096, "4 KB")]
    [InlineData(1_500_000, "1.4 MB")]
    [InlineData(5_000_000_000, "4.7 GB")]
    public void FormatSize_IsHumanReadable(long bytes, string expected) =>
        Assert.Equal(expected, FileBrowserLogic.FormatSize(bytes));

    [Fact]
    public void FormatModified_IsCompactInvariant() =>
        Assert.Equal("2026-06-20 14:32", FileBrowserLogic.FormatModified(new DateTime(2026, 6, 20, 14, 32, 0)));

    [Theory]
    [InlineData(100L, 25L, 0.75)]
    [InlineData(100L, 100L, 0.0)]
    [InlineData(0L, 0L, 0.0)]
    [InlineData(100L, 150L, 0.0)] // free > total clamps to 0
    public void UsedFraction_ClampsToUnitRange(long total, long free, double expected) =>
        Assert.Equal(expected, FileBrowserLogic.UsedFraction(total, free), 3);

    // ── Breadcrumb ──

    [Fact]
    public void BuildBreadcrumb_RootedPath_StartsWithThisPcThenDrive()
    {
        var crumbs = FileBrowserLogic.BuildBreadcrumb(@"C:\Users\me\Docs");
        Assert.Equal(5, crumbs.Count);
        Assert.Equal(("This PC", ""), crumbs[0]);
        Assert.Equal("C:", crumbs[1].Label);
        Assert.Equal("Docs", crumbs[4].Label);
        Assert.EndsWith(@"Users\me\Docs", crumbs[4].Path);
    }

    [Fact]
    public void BuildBreadcrumb_Null_IsJustThisPc()
    {
        var crumbs = FileBrowserLogic.BuildBreadcrumb(null);
        Assert.Single(crumbs);
        Assert.Equal(("This PC", ""), crumbs[0]);
    }

    // ── Breadcrumb collapse ──

    [Fact]
    public void CollapseBreadcrumb_TwoOrFewer_ReturnsAllUnchanged()
    {
        Assert.Equal(new[] { 0 }, FileBrowserLogic.CollapseBreadcrumb([10f], 5f, 8f, 3f));
        Assert.Equal(new[] { 0, 1 }, FileBrowserLogic.CollapseBreadcrumb([10f, 20f], 5f, 8f, 1f));
    }

    [Fact]
    public void CollapseBreadcrumb_FullSetFits_ReturnsEveryIndex()
    {
        // 3 chips of 10 + 2 separators of 5 = 40 <= 100.
        Assert.Equal(new[] { 0, 1, 2 }, FileBrowserLogic.CollapseBreadcrumb([10f, 10f, 10f], 5f, 8f, 100f));
    }

    [Fact]
    public void CollapseBreadcrumb_TightWidth_KeepsRootEllipsisLast()
    {
        // 4 chips of 10, sep 5, ellipsis 8. minimal "root > ... > last" = 10+5+8+5+10 = 38.
        var r = FileBrowserLogic.CollapseBreadcrumb([10f, 10f, 10f, 10f], 5f, 8f, 38f);
        Assert.Equal(new[] { 0, -1, 3 }, r);
    }

    [Fact]
    public void CollapseBreadcrumb_BelowMinimal_KeepsRootEllipsisAndClippedLast()
    {
        // Even "root › … › last" (38) does not fit in 30, but the current folder is kept (hard-clipped), not dropped.
        var r = FileBrowserLogic.CollapseBreadcrumb([10f, 10f, 10f, 10f], 5f, 8f, 30f);
        Assert.Equal(new[] { 0, -1, 3 }, r);
    }

    [Fact]
    public void CollapseBreadcrumb_GrowsTailFromTheEndInward()
    {
        // 5 chips of 10. minimal=38; adding one middle nearest last costs sep+chip = 15 -> 53.
        var r = FileBrowserLogic.CollapseBreadcrumb([10f, 10f, 10f, 10f, 10f], 5f, 8f, 55f);
        Assert.Equal(new[] { 0, -1, 3, 4 }, r);
    }

    // ── Nav selection ──

    [Fact]
    public void SelectedNavIndex_NullOrEmptyCurrent_ReturnsMinusOne()
    {
        Assert.Equal(-1, FileBrowserLogic.SelectedNavIndex(null, new[] { @"C:\", @"C:\Users" }));
        Assert.Equal(-1, FileBrowserLogic.SelectedNavIndex("", new[] { @"C:\" }));
    }

    [Fact]
    public void SelectedNavIndex_ExactMatch_SelectsThatShortcut()
    {
        var paths = new[] { @"C:\", @"C:\Users\me\Documents" };
        Assert.Equal(1, FileBrowserLogic.SelectedNavIndex(@"C:\Users\me\Documents", paths));
    }

    [Fact]
    public void SelectedNavIndex_Descendant_PicksMostSpecificAncestor()
    {
        var paths = new[] { @"C:\", @"C:\Users\me\Documents" };
        Assert.Equal(1, FileBrowserLogic.SelectedNavIndex(@"C:\Users\me\Documents\Projects", paths));
    }

    [Fact]
    public void SelectedNavIndex_OnlyDriveMatches_SelectsDrive()
    {
        var paths = new[] { @"C:\Users\me\Documents", @"C:\" };
        Assert.Equal(1, FileBrowserLogic.SelectedNavIndex(@"C:\Temp", paths));
    }

    [Fact]
    public void SelectedNavIndex_NoMatch_ReturnsMinusOne()
    {
        var paths = new[] { @"C:\", @"C:\Users" };
        Assert.Equal(-1, FileBrowserLogic.SelectedNavIndex(@"D:\Stuff", paths));
    }

    [Fact]
    public void SelectedNavIndex_MatchesOnSegmentBoundary_NotStringPrefix()
    {
        Assert.Equal(-1, FileBrowserLogic.SelectedNavIndex(@"C:\Userme", new[] { @"C:\User" }));
    }

    [Fact]
    public void SelectedNavIndex_IsCaseInsensitive()
    {
        var paths = new[] { @"C:\Users\me\Documents" };
        Assert.Equal(0, FileBrowserLogic.SelectedNavIndex(@"c:\users\ME\documents\sub", paths));
    }

    // ── Nav panes ──

    [Fact]
    public void BuildQuickAccess_OnlyReturnsExistingFolders()
    {
        foreach (var (_, path) in FileBrowserLogic.BuildQuickAccess())
            Assert.True(Directory.Exists(path), $"quick-access path should exist: {path}");
    }

    [Fact]
    public void BuildDrives_ReturnsReadyDrives()
    {
        var drives = FileBrowserLogic.BuildDrives();
        Assert.NotEmpty(drives);
        foreach (var (_, path) in drives)
            Assert.True(Directory.Exists(path), $"drive path should exist: {path}");
    }

    // ── Folder-mode default directory ──

    [Fact]
    public void DefaultFolderModeDirectory_PrefersDocumentsShortcut()
    {
        var quickAccess = new[]
        {
            ("Desktop", @"C:\Users\me\Desktop"),
            ("Documents", @"C:\Users\me\Documents"),
            ("Downloads", @"C:\Users\me\Downloads"),
        };
        Assert.Equal(
            @"C:\Users\me\Documents",
            FileBrowserLogic.DefaultFolderModeDirectory(quickAccess, () => new[] { ("C:", @"C:\") })
        );
    }

    [Fact]
    public void DefaultFolderModeDirectory_NoDocuments_FallsBackToFirstQuickAccessShortcut()
    {
        var quickAccess = new[] { ("Desktop", @"C:\Users\me\Desktop"), ("Downloads", @"C:\Users\me\Downloads") };
        Assert.Equal(
            @"C:\Users\me\Desktop",
            FileBrowserLogic.DefaultFolderModeDirectory(quickAccess, () => new[] { ("C:", @"C:\") })
        );
    }

    [Fact]
    public void DefaultFolderModeDirectory_NoQuickAccess_FallsBackToFirstDrive()
    {
        var quickAccess = Array.Empty<(string, string)>();
        Assert.Equal(
            @"C:\",
            FileBrowserLogic.DefaultFolderModeDirectory(quickAccess, () => new[] { ("C:", @"C:\"), ("D:", @"D:\") })
        );
    }

    [Fact]
    public void DefaultFolderModeDirectory_NothingAvailable_ReturnsNull()
    {
        Assert.Null(FileBrowserLogic.DefaultFolderModeDirectory(Array.Empty<(string, string)>(), Array.Empty<(string, string)>));
    }

    [Fact]
    public void DefaultFolderModeDirectory_QuickAccessNonEmpty_DoesNotEvaluateDrives()
    {
        var quickAccess = new[] { ("Desktop", @"C:\Users\me\Desktop") };
        // If the implementation evaluates `drives` eagerly instead of only when quick access is
        // empty, this factory throws and the test fails — proving the laziness, not just asserting it.
        var result = FileBrowserLogic.DefaultFolderModeDirectory(
            quickAccess,
            () => throw new InvalidOperationException("drives should not be evaluated when quick access is non-empty")
        );
        Assert.Equal(@"C:\Users\me\Desktop", result);
    }

    [Fact]
    public void DefaultFolderModeDirectory_QuickAccessEmpty_EvaluatesDrivesExactlyOnce()
    {
        int callCount = 0;
        IReadOnlyList<(string, string)> Drives()
        {
            callCount++;
            return new[] { ("C:", @"C:\") };
        }

        var result = FileBrowserLogic.DefaultFolderModeDirectory(Array.Empty<(string, string)>(), Drives);

        Assert.Equal(1, callCount);
        Assert.Equal(@"C:\", result);
    }

    // ── New folder ──

    [Theory]
    [InlineData("My Folder", true)]
    [InlineData("report-2026", true)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData(".", false)]
    [InlineData("..", false)]
    [InlineData("a/b", false)]
    [InlineData("a\\b", false)]
    [InlineData("bad:name", false)]
    public void IsValidFolderName_RejectsEmptyAndInvalidChars(string name, bool expected) =>
        Assert.Equal(expected, FileBrowserLogic.IsValidFolderName(name));

    [Fact]
    public void NextNewFolderName_AvoidsCollisions()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fb_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Assert.Equal("New folder", FileBrowserLogic.NextNewFolderName(dir));
            Directory.CreateDirectory(Path.Combine(dir, "New folder"));
            Assert.Equal("New folder (2)", FileBrowserLogic.NextNewFolderName(dir));
            Directory.CreateDirectory(Path.Combine(dir, "New folder (2)"));
            Assert.Equal("New folder (3)", FileBrowserLogic.NextNewFolderName(dir));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Result resolution ──

    [Fact]
    public void ResolveResult_Folder_PrefersSelectedSubfolderElseCurrentDir()
    {
        var sub = new FileEntry("sub", @"C:\root\sub", IsDir: true, IsDrive: false, IsParent: false);
        Assert.Equal(@"C:\root\sub", FileBrowserLogic.ResolveResult(FileBrowserMode.Folder, @"C:\root", sub, ""));
        Assert.Equal(@"C:\root", FileBrowserLogic.ResolveResult(FileBrowserMode.Folder, @"C:\root", null, ""));
    }

    [Fact]
    public void ResolveResult_Open_RequiresExistingFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fb_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");
            Assert.Equal(file, FileBrowserLogic.ResolveResult(FileBrowserMode.Open, dir, null, "a.txt"));
            Assert.Null(FileBrowserLogic.ResolveResult(FileBrowserMode.Open, dir, null, "missing.txt"));
            var sel = new FileEntry("a.txt", file, IsDir: false, IsDrive: false, IsParent: false);
            Assert.Equal(file, FileBrowserLogic.ResolveResult(FileBrowserMode.Open, dir, sel, ""));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ResolveResult_Save_CombinesTypedNameWithCurrentDir()
    {
        Assert.Equal(@"C:\root\out.txt", FileBrowserLogic.ResolveResult(FileBrowserMode.Save, @"C:\root", null, "out.txt"));
        Assert.Equal(@"D:\abs.txt", FileBrowserLogic.ResolveResult(FileBrowserMode.Save, @"C:\root", null, @"D:\abs.txt"));
        Assert.Null(FileBrowserLogic.ResolveResult(FileBrowserMode.Save, @"C:\root", null, "   "));
    }

    // ── Result resolution: multi-select (T-6.20) ──

    private static FileEntry FileRow(string name, string dir) =>
        new(name, Path.Combine(dir, name), IsDir: false, IsDrive: false, IsParent: false);

    private static FileEntry DirRow(string name, string parentDir) =>
        new(name, Path.Combine(parentDir, name), IsDir: true, IsDrive: false, IsParent: false);

    [Fact]
    public void ResolveResults_MultipleFilesSelected_ReturnsEveryPathInOrder()
    {
        var selected = new[] { FileRow("a.txt", @"C:\root"), FileRow("b.txt", @"C:\root") };
        Assert.Equal(new[] { @"C:\root\a.txt", @"C:\root\b.txt" }, FileBrowserLogic.ResolveResults(@"C:\root", selected, ""));
    }

    [Fact]
    public void ResolveResults_DirectoryMixedIntoTheSelection_IsExcluded()
    {
        var selected = new[] { FileRow("a.txt", @"C:\root"), DirRow("sub", @"C:\root") };
        Assert.Equal(new[] { @"C:\root\a.txt" }, FileBrowserLogic.ResolveResults(@"C:\root", selected, ""));
    }

    [Fact]
    public void ResolveResults_EmptySelection_FallsBackToATypedExistingFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fb_rr_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");

            Assert.Equal(new[] { file }, FileBrowserLogic.ResolveResults(dir, [], "a.txt"));
            Assert.Empty(FileBrowserLogic.ResolveResults(dir, [], "missing.txt"));
            Assert.Empty(FileBrowserLogic.ResolveResults(dir, [], ""));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ResolveResults_OnlyThePlaceholderRowSelected_IsTreatedAsAnEmptySelection()
    {
        var placeholder = new FileEntry("New folder", @"C:\root\New folder", IsDir: true, IsDrive: false, IsParent: false)
        {
            IsPlaceholder = true,
        };
        Assert.Empty(FileBrowserLogic.ResolveResults(@"C:\root", [placeholder], ""));
    }

    [Fact]
    public void ResolveResults_AllDirectoriesSelected_ReturnsEmptyRatherThanTheDirectories()
    {
        var selected = new[] { DirRow("sub1", @"C:\root"), DirRow("sub2", @"C:\root") };
        Assert.Empty(FileBrowserLogic.ResolveResults(@"C:\root", selected, ""));
    }

    // ── Address-bar path editing ──

    private static void WithTempDir(Action<string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fb_pe_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            body(dir);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData("  C:\\Users  ", @"C:\Users")]
    [InlineData("\"C:\\Program Files\"", @"C:\Program Files")] // Explorer's "Copy as path" quotes
    [InlineData("  \"C:\\Users\\me\"  ", @"C:\Users\me")]
    [InlineData("\"unbalanced", "\"unbalanced")] // a lone quote is part of the name, not a wrapper
    [InlineData("", "")]
    [InlineData("   ", "")]
    public void NormalizeTypedPath_StripsWhitespaceAndOneMatchedQuotePair(string raw, string expected) =>
        Assert.Equal(expected, FileBrowserLogic.NormalizeTypedPath(raw));

    [Fact]
    public void ResolvePathEdit_EmptyInput_Restores()
    {
        foreach (var raw in new[] { "", "   ", "\"\"" })
        {
            var r = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Open, @"C:\root", raw);
            Assert.Equal(PathEditKind.Restore, r.Kind);
        }
    }

    [Fact]
    public void ResolvePathEdit_ExistingDirectory_Navigates_QuotedAndRelativeAlike()
    {
        WithTempDir(dir =>
        {
            var sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);

            var abs = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Open, null, sub);
            Assert.Equal(PathEditKind.Navigate, abs.Kind);
            Assert.Equal(sub, abs.Path);

            var quoted = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Open, null, $"\"{sub}\"");
            Assert.Equal(PathEditKind.Navigate, quoted.Kind);
            Assert.Equal(sub, quoted.Path);

            var relative = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Open, dir, "sub");
            Assert.Equal(PathEditKind.Navigate, relative.Kind);
            Assert.Equal(sub, relative.Path);

            // A trailing separator still names the same directory.
            var trailing = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Open, null, sub + Path.DirectorySeparatorChar);
            Assert.Equal(PathEditKind.Navigate, trailing.Kind);
        });
    }

    [Fact]
    public void ResolvePathEdit_RelativeInputWithNoCurrentDirectory_IsRejected()
    {
        // The drives view has no directory to resolve "sub" against.
        var r = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Open, null, "sub");
        Assert.Equal(PathEditKind.Reject, r.Kind);
    }

    [Fact]
    public void ResolvePathEdit_ExistingFile_IsModeAware()
    {
        WithTempDir(dir =>
        {
            var file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");

            var open = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Open, null, file);
            Assert.Equal(PathEditKind.Confirm, open.Kind);
            Assert.Equal(file, open.Path);

            // Save never returns a file straight from the address bar — it fills the name box, exactly
            // as activating a file row does, so the overwrite is still a deliberate second gesture.
            var save = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Save, null, file);
            Assert.Equal(PathEditKind.Seed, save.Kind);
            Assert.Equal(dir, save.Path);
            Assert.Equal("a.txt", save.Name);

            // Folder mode lists no files at all, so a file is not a destination.
            var folder = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Folder, null, file);
            Assert.Equal(PathEditKind.Reject, folder.Kind);
        });
    }

    [Fact]
    public void ResolvePathEdit_NewFileUnderAnExistingDirectory_SeedsInSaveModeOnly()
    {
        WithTempDir(dir =>
        {
            var missing = Path.Combine(dir, "new.txt");

            var save = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Save, null, missing);
            Assert.Equal(PathEditKind.Seed, save.Kind);
            Assert.Equal(dir, save.Path);
            Assert.Equal("new.txt", save.Name);

            Assert.Equal(PathEditKind.Reject, FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Open, null, missing).Kind);
            Assert.Equal(PathEditKind.Reject, FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Folder, null, missing).Kind);
        });
    }

    [Fact]
    public void ResolvePathEdit_NonExistentParent_IsRejectedEvenInSaveMode()
    {
        WithTempDir(dir =>
        {
            var deep = Path.Combine(dir, "no-such-folder", "new.txt");
            Assert.Equal(PathEditKind.Reject, FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Save, null, deep).Kind);
        });
    }

    [Fact]
    public void ResolvePathEdit_MalformedInput_IsRejectedRatherThanThrowing()
    {
        var r = FileBrowserLogic.ResolvePathEdit(FileBrowserMode.Save, @"C:\root", "a\0b");
        Assert.Equal(PathEditKind.Reject, r.Kind);
    }
}
