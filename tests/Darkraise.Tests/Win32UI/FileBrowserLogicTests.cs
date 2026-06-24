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

    [Theory]
    [InlineData("Report.txt", "rep", true)]
    [InlineData("Report.txt", "ZZ", false)]
    [InlineData("Report.txt", "", true)]
    public void MatchesSearch_IsCaseInsensitiveContains(string name, string query, bool expected) =>
        Assert.Equal(expected, FileBrowserLogic.MatchesSearch(name, query));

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

    // ── New folder ──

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
}
