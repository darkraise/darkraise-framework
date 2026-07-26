using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Tests.Win32UI;

[Collection("ThemeManager")]
public class FileBrowserViewTests
{
    public FileBrowserViewTests() => ThemeManager.Initialize();

    private static IEnumerable<Control> Descendants(Control c)
    {
        if (c is not ContainerControl cc)
            yield break;
        foreach (var child in cc.Children)
        {
            yield return child;
            foreach (var g in Descendants(child))
                yield return g;
        }
    }

    [Fact]
    public void Layout_TopBarSpansWidth_NavPaneBelowOnLeft_ListFillsRight()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 720, 560));

        var topBar = view.Children[0]; // top bar is added first
        var navPane = view.Children.First(c => c.Width == 170); // the nav pane is the only 170-wide pane
        var list = Descendants(view).OfType<ListBox>().Single();

        // Top bar: full width, at the very top.
        Assert.Equal(0, topBar.Y);
        Assert.Equal(720, topBar.Width);

        // Nav pane: below the top bar, left column.
        Assert.True(navPane.Y >= topBar.Height, $"navPane.Y={navPane.Y}, topBar.H={topBar.Height}");
        Assert.Equal(0, navPane.X);

        // List: nested in the centre host, to the right of the nav pane.
        Assert.True(list.X + (list.Parent?.X ?? 0) >= navPane.Width, $"list.X={list.X}, navPane.W={navPane.Width}");
    }

    [Fact]
    public void NewFolderButton_DisabledAtDrivesView_EnabledInADirectory()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);

        view.SeedForTest(null, selectedIndex: -1, typedName: ""); // drives ("This PC") view
        Assert.False(view.NewFolderButtonForTest.Enabled);

        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            view.SeedForTest(dir, selectedIndex: -1, typedName: "");
            Assert.True(view.NewFolderButtonForTest.Enabled);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void NavPane_SelectsShortcutForCurrentDirectory_AndClearsAtDrivesView()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        var paths = view.NavPathsForTest;
        if (paths.Count == 0)
            return; // no quick-access folders or ready drives on this machine — nothing to assert

        // Seeding the current dir to a shortcut's own folder selects that shortcut (most-specific match).
        view.SeedForTest(paths[0], selectedIndex: -1, typedName: "");
        Assert.Equal(0, view.SelectedNavIndexForTest());

        // At the drives ("This PC") view there is no current directory, so nothing is selected.
        view.SeedForTest(null, selectedIndex: -1, typedName: "");
        Assert.Equal(-1, view.SelectedNavIndexForTest());
    }

    [Fact]
    public void PreviewPane_HiddenWhenNarrow_VisibleWhenWide()
    {
        var v = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        v.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(v);

        v.ArrangeOverride(new Rectangle(0, 0, 820, 560));
        Assert.True(v.PreviewPaneForTest!.Visible, "preview should show at 820 wide");

        v.ArrangeOverride(new Rectangle(0, 0, 500, 560));
        Assert.False(v.PreviewPaneForTest!.Visible, "preview should hide at 500 wide");
    }

    [Fact]
    public void FolderMode_HasNoPreviewPane()
    {
        var v = new FileBrowserView(FileBrowserMode.Folder, null, null, null);
        Assert.Null(v.PreviewPaneForTest);
    }

    [Fact]
    public void SeedAndResolve_Open_ReturnsTypedExistingFile()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "doc.txt");
            File.WriteAllText(file, "x");

            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            view.SeedForTest(dir, selectedIndex: -1, typedName: "doc.txt");

            Assert.Equal(file, view.ResolveResultForTest());
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Search_FiltersTheListing()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "apple.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "banana.txt"), "x");

            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            view.SeedForTest(dir, selectedIndex: -1, typedName: "");
            // Before search: both files present (plus the ".." entry).
            Assert.Contains(view.EntriesForTest, e => e.Name == "apple.txt");
            Assert.Contains(view.EntriesForTest, e => e.Name == "banana.txt");

            view.SetSearchForTest("app");
            Assert.Contains(view.EntriesForTest, e => e.Name == "apple.txt");
            Assert.DoesNotContain(view.EntriesForTest, e => e.Name == "banana.txt");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void NewFolderAndEmptyIcons_ColorTracksLiveThemeSwitch_NotSnapshotAtConstruction()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        var folderIcon = Descendants(view).OfType<Icon>().Single(i => i.Kind == IconKind.FolderPlus);
        var emptyIcon = Descendants(view).OfType<Icon>().Single(i => i.Kind == IconKind.Inbox);

        try
        {
            // Swapping the theme moves Primary.Base and ForegroundSubtle — a raw ColorOverride
            // snapshotted at construction (the Dark default) would keep the old value.
            ThemeManager.SetTheme(AppTheme.Light);

            Assert.Equal(ThemeManager.Current.Primary.Base, folderIcon.ResolveIconColor());
            Assert.Equal(ThemeManager.Current.ForegroundSubtle, emptyIcon.ResolveIconColor());
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void PreviewIcon_MutedBranch_HasNoRawOverride_AndTracksLiveThemeSwitch()
    {
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        // The constructor's Refresh() already calls UpdatePreview(null) — the muted early-return branch.
        var icon = Descendants(view).OfType<Icon>().Single(i => i.IconSize == 72);

        Assert.Null(icon.ColorOverride);
        Assert.Equal(ThemeColor.Muted, icon.Color);

        try
        {
            ThemeManager.SetTheme(AppTheme.Light);
            Assert.Equal(ThemeManager.Current.ForegroundMuted, icon.ResolveIconColor());
        }
        finally
        {
            ThemeManager.Initialize();
        }
    }

    [Fact]
    public void EmptyOverlay_IsHitTestTransparent_DoesNotBlockClicksOnUnderlyingList()
    {
        // Regression: when a folder is empty, the overlay (showing "This folder is empty") sits on top
        // of the list. Without IsHitTestVisible=false on the overlay Panel itself, clicks on the ".."
        // (parent dir) row are intercepted by the overlay, preventing navigation back up the tree.
        // The overlay's children (_emptyIcon, _emptyLabel) already opt out, but the Panel itself must too.

        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_empty_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            view.IsVisualNode = true;
            ContainerControl.PropagateVisualMode(view);

            // Arrange the view so we can calculate hit-test positions.
            const int width = 600,
                height = 400;
            view.ArrangeOverride(new Rectangle(0, 0, width, height));

            // Seed to the empty directory (no files, only the ".." parent entry).
            view.SeedForTest(dir, selectedIndex: -1, typedName: "");

            // Verify the overlay is visible (the "empty" condition).
            var overlay = view.EmptyOverlayForTest;
            Assert.True(overlay.Visible, "Empty folder overlay should be visible");

            var list = view.ListForTest;
            var entries = view.EntriesForTest;

            // The ".." parent entry should be the first entry when in a subdirectory.
            Assert.NotEmpty(entries);
            Assert.True(entries[0].IsParent, "First entry should be the parent '..' entry");

            // Walk up from the list to the root to convert list-local coords to view-local.
            // Accumulate offsets for all ancestors up to (but not including) the view root.
            int offsetX = list.X;
            int offsetY = list.Y;
            Control? ancestor = list.Parent;
            while (ancestor is not null && ancestor != view)
            {
                offsetX += ancestor.X;
                offsetY += ancestor.Y;
                ancestor = ancestor.Parent;
            }

            // Derive the probe point from the list's actual geometry.
            // Middle of the first row (index 0) in list-local coords: (10, ItemHeight/2).
            // Then add the accumulated offset to convert to view-local.
            int probeX = offsetX + 10;
            int probeY = offsetY + list.ItemHeight / 2;

            // Verify the probe point is inside the list's bounds (fundamental precondition).
            Assert.True(
                probeX >= offsetX && probeX < offsetX + list.Width && probeY >= offsetY && probeY < offsetY + list.Height,
                "Probe point must be inside list bounds to test anything"
            );

            // Verify the probe point is also inside the overlay's bounds.
            // The overlay is ArrangeFill'd, so it should cover the entire list area.
            int overlayOffsetX = overlay.X;
            int overlayOffsetY = overlay.Y;
            Control? overlayAncestor = overlay.Parent;
            while (overlayAncestor is not null && overlayAncestor != view)
            {
                overlayOffsetX += overlayAncestor.X;
                overlayOffsetY += overlayAncestor.Y;
                overlayAncestor = overlayAncestor.Parent;
            }

            Assert.True(
                probeX >= overlayOffsetX
                    && probeX < overlayOffsetX + overlay.Width
                    && probeY >= overlayOffsetY
                    && probeY < overlayOffsetY + overlay.Height,
                "Probe point must be inside overlay bounds for the test to be meaningful"
            );

            // Hit-test at the probe point. Without the fix, this hits the overlay.
            // With the fix (IsHitTestVisible=false on the overlay), the hit passes through to the list.
            var hitTarget = HitTestEngine.HitTest(view, probeX, probeY);

            // Assert the hit lands on the list (or one of its descendants), not the overlay.
            // This assertion must NOT be conditional on hitTarget being non-null — if a future change
            // causes the hit-test to return null when it should return the list, that's a regression.
            Assert.NotNull(hitTarget);

            // Walk up from the hit target to find whether it's the list or an overlay descendant.
            Control? hitAncestor = hitTarget;
            while (hitAncestor is not null && hitAncestor != list && hitAncestor != overlay)
                hitAncestor = hitAncestor.Parent;

            Assert.Same(list, hitAncestor);

            // Pin that the overlay is still rendered (visible), so a future "fix" cannot
            // just hide the overlay to make clicks work.
            Assert.True(overlay.Visible, "Overlay must remain visible to show the empty state");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void PreviewIcon_TypeBranchThenMutedBranch_OverrideStaysConsistent()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            File.WriteAllText(Path.Combine(dir, "doc.txt"), "x");

            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            var icon = Descendants(view).OfType<Icon>().Single(i => i.IconSize == 72);

            // Select the file: the type branch (FileIconMap) sets a raw, sanctioned ColorOverride.
            int idx = view.EntriesForTest.ToList().FindIndex(e => e.Name == "doc.txt");
            view.SeedForTest(dir, selectedIndex: idx, typedName: "");
            Assert.NotNull(icon.ColorOverride);

            // Back to the drives view: the muted branch must null the override so the role wins again.
            view.SeedForTest(null, selectedIndex: -1, typedName: "");
            Assert.Null(icon.ColorOverride);
            Assert.Equal(ThemeColor.Muted, icon.Color);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Folder-mode default directory (cause B: honest nav highlight) ──

    [Fact]
    public void FolderMode_NoInitialDir_DefaultsToANavShortcut_SoHighlightIsExact()
    {
        var v = new FileBrowserView(FileBrowserMode.Folder, null, null, null);
        var navPaths = v.NavPathsForTest;
        if (navPaths.Count == 0)
            return; // no quick-access folders or ready drives on this machine — nothing to assert

        int navSel = v.SelectedNavIndexForTest();
        Assert.NotEqual(-1, navSel);
        // The default directory must itself be a nav shortcut (exact match), not merely some
        // descendant whose nearest-ancestor shortcut gets highlighted while a different, unrelated
        // folder is actually listed.
        Assert.Equal(navPaths[navSel], v.CurrentDirForTest, ignoreCase: true);
    }

    [Fact]
    public void FolderMode_ExplicitInitialDir_WinsOverDefault()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_folderdefault_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var v = new FileBrowserView(FileBrowserMode.Folder, null, dir, null);
            Assert.Equal(dir, v.CurrentDirForTest);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void OpenMode_NoInitialDir_StillDefaultsToCurrentWorkingDirectory()
    {
        // The Folder-mode default (cause B) must not leak into Open/Save mode.
        var v = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        Assert.Equal(Directory.GetCurrentDirectory(), v.CurrentDirForTest, ignoreCase: true);
    }

    // ── Drive-root enumeration survives access-denied (cause A) ──

    [Fact]
    public void Refresh_MixedDirsAndFiles_ListsDirsFirstThenSortedCaseInsensitive()
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_order_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "zeta"));
            Directory.CreateDirectory(Path.Combine(dir, "Alpha"));
            File.WriteAllText(Path.Combine(dir, "banana.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "Apple.txt"), "x");

            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            var names = view.EntriesForTest.Where(e => !e.IsParent).Select(e => e.Name).ToArray();

            Assert.Equal(["Alpha", "zeta", "Apple.txt", "banana.txt"], names);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void Refresh_HiddenFile_StillShown()
    {
        // AttributesToSkip is set explicitly to 0 (matching EnumerationOptions.Compatible, the
        // parameterless overload's implicit default) so hidden/system entries keep showing exactly
        // as they did before IgnoreInaccessible was introduced.
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_hidden_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var hidden = Path.Combine(dir, "secret.txt");
            File.WriteAllText(hidden, "x");
            File.SetAttributes(hidden, File.GetAttributes(hidden) | FileAttributes.Hidden);

            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null);
            Assert.Contains(view.EntriesForTest, e => e.Name == "secret.txt");
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── Preview pane image sizing (FileDialogs-3 / T-6.18) ──

    [Fact]
    public void PreviewPane_SmallImage_RenderAtNativeSize_NotUpscaled()
    {
        // The preview pane's hero box is 170px tall. With SizeMode.Fit (the default), a 16px
        // icon gets upscaled to 170px — filling the box but destroying the icon's detail.
        // SizeMode.ScaleDown (the FileDialogs-3 fix) clamps upscaling so a 16px icon renders
        // at 16px (never enlarged), while large images still fit inside the box.
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 1000, 700));

        // Create synthetic 16x16 BGRA image (red pixels).
        var smallImagePixels = new byte[16 * 16 * 4];
        for (int i = 0; i < smallImagePixels.Length; i += 4)
        {
            smallImagePixels[i] = 0; // B
            smallImagePixels[i + 1] = 0; // G
            smallImagePixels[i + 2] = 255; // R
            smallImagePixels[i + 3] = 255; // A
        }

        view.SetPreviewImageForTest(smallImagePixels, 16, 16);

        var previewPane = view.PreviewPaneForTest;
        Assert.NotNull(previewPane);
        Assert.True(previewPane.Visible);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 1000, 700);

        // The preview image should be drawn at 16x16 (native size), not 170x170 (upscaled).
        var images = ctx.Images.ToList();
        Assert.NotEmpty(images);

        // Small image should render at 16x16, not upscaled to 170x170.
        var previewImages = images.Where(img => Math.Abs(img.DestW - 16f) < 1f && Math.Abs(img.DestH - 16f) < 1f).ToList();
        Assert.NotEmpty(previewImages);

        // Confirm no image is upscaled to 170x170 (the bug).
        var upscaledImages = images.Where(img => Math.Abs(img.DestW - 170f) < 1f && Math.Abs(img.DestH - 170f) < 1f).ToList();
        Assert.Empty(upscaledImages);
    }

    [Fact]
    public void PreviewPane_LargeImage_FitsInsideHeroBox()
    {
        // A large image (300x300) should fit inside the 170px hero box.
        // Both Fit and ScaleDown downscale large images the same way.
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 1000, 700));

        // Create synthetic 300x300 BGRA image (blue pixels).
        var largeImagePixels = new byte[300 * 300 * 4];
        for (int i = 0; i < largeImagePixels.Length; i += 4)
        {
            largeImagePixels[i] = 255; // B
            largeImagePixels[i + 1] = 0; // G
            largeImagePixels[i + 2] = 0; // R
            largeImagePixels[i + 3] = 255; // A
        }

        view.SetPreviewImageForTest(largeImagePixels, 300, 300);

        var previewPane = view.PreviewPaneForTest;
        Assert.NotNull(previewPane);
        Assert.True(previewPane.Visible);

        var ctx = new RecordingDrawingContext();
        VisualTreeRenderer.Render(view, ctx, 1000, 700);

        // Large image should fit inside the 170-pixel hero box (no overflow).
        var images = ctx.Images.ToList();
        Assert.NotEmpty(images);

        // All image dimensions should be <= 170 (within the hero box).
        foreach (var img in images)
        {
            Assert.True(
                img.DestW <= 170.5f && img.DestH <= 170.5f,
                $"Image should fit in 170px box, got {img.DestW}x{img.DestH}"
            );
        }
    }
}
