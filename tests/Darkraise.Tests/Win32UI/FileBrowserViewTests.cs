using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Scrolling;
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

    private static void WithTempDir(Action<string> body)
    {
        var dir = Path.Combine(Path.GetTempPath(), "drui_fbv_nf_" + Guid.NewGuid().ToString("N"));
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

    private const int ViewW = 900;
    private const int ViewH = 600;

    private static FileBrowserView ArrangedView(string dir, FileBrowserMode mode = FileBrowserMode.Open)
    {
        var view = new FileBrowserView(mode, null, dir, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, ViewW, ViewH));
        return view;
    }

    /// <summary>The offset of <paramref name="child"/> within <paramref name="root"/>'s coordinates.</summary>
    private static (int X, int Y) OriginWithin(Control root, Control child)
    {
        int x = 0,
            y = 0;
        for (Control? c = child; c is not null && c != root; c = c.Parent)
        {
            x += c.X;
            y += c.Y;
        }
        return (x, y);
    }

    private static bool SameRgb(Color a, Color b) => a.R == b.R && a.G == b.G && a.B == b.B;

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
    public void TopBar_BreadcrumbHasBreathingRoomFromUpButtonAndSearchBox()
    {
        // DockLayout has no inter-child gap and ignores child margins, so without a padded
        // wrapper around the BreadcrumbBar it butts flush against both dock neighbours.
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        view.ArrangeOverride(new Rectangle(0, 0, 900, 600));

        var upBtn = Descendants(view).OfType<Button>().Single(b => b.Icon == IconKind.ArrowUp);
        var breadcrumb = Descendants(view).OfType<BreadcrumbBar>().Single();
        var searchBox = Descendants(view).OfType<TextBox>().Single(t => t.Placeholder == "Search");

        var (upX, _) = OriginWithin(view, upBtn);
        var (bcX, _) = OriginWithin(view, breadcrumb);
        var (sbX, _) = OriginWithin(view, searchBox);

        int leftGap = bcX - (upX + upBtn.Width);
        int rightGap = sbX - (bcX + breadcrumb.Width);

        Assert.True(leftGap > 0, $"expected a gap after the Up button, got {leftGap}");
        Assert.True(rightGap > 0, $"expected a gap before the search box, got {rightGap}");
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

    // T-6.23: pins FileDialogs.ShowOverlay's parity claim at the real geometry ModalDialog will
    // apply, not a hand-picked width. ShowOverlay pre-sets view.Width = 560 only so
    // ContainerControl.MeasureOverride's fixed-size branch activates for the height measurement
    // (Width and Height must both be > 0) -- that pre-set is NOT what determines the arranged
    // width the preview-pane check reads: ModalDialog.PerformLayout force-arranges Content to
    // card.Width - Pad - BodyPadR regardless. This is a regression pin, not a bug-driven RED: it
    // already passes against both the pre- and post-T-6.23 ModalDialog (CardWidth's bypass
    // already put the arranged width at ~954 in a window this size before the retro-clamp
    // existed). The two-configuration comparison below is what gives it teeth — it fails if
    // either ModalDialog stops force-arranging Content or FileBrowserView's 640 threshold moves.
    [Fact]
    public void PreviewPane_TracksModalDialogsArrangedWidth_NotTheViewsOwnWidthPreset()
    {
        static FileBrowserView MakePresetView()
        {
            var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
            view.Width = 560; // the exact FileDialogs.ShowOverlay pre-set
            view.Height = 600;
            return view;
        }

        // Default (null) CardWidth clamps to MaxCardW=560 -> inner width 534, below the preview
        // threshold: the view's own 560 pre-set does not rescue it once ModalDialog re-arranges it.
        var narrowView = MakePresetView();
        var narrowDialog = new ModalDialog { Title = "Open file", Content = narrowView };
        narrowDialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(narrowDialog);
        narrowDialog.ArrangeOverride(new Rectangle(0, 0, 1200, 900));
        Assert.False(narrowView.PreviewPaneForTest!.Visible, "default CardWidth should still clamp below the preview threshold");

        // ShowOverlay's real CardWidth = 980 -> inner width 954, well past 640, regardless of the
        // view's own pre-set 560.
        var wideView = MakePresetView();
        var wideDialog = new ModalDialog
        {
            Title = "Open file",
            Content = wideView,
            CardWidth = 980,
        };
        wideDialog.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(wideDialog);
        wideDialog.ArrangeOverride(new Rectangle(0, 0, 1200, 900));
        Assert.True(wideView.PreviewPaneForTest!.Visible, "ShowOverlay's CardWidth=980 should reveal the preview pane");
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
    public void EmptyStateIcon_ColorTracksLiveThemeSwitch_NotSnapshotAtConstruction()
    {
        // (Previously also covered the docked new-folder strip's FolderPlus Icon control; T-6.19
        // replaced that strip with an in-list placeholder row, so the only Icon left to pin is the
        // empty-state one. The New folder button paints its own icon from live tokens per frame.)
        var view = new FileBrowserView(FileBrowserMode.Open, null, null, null);
        var emptyIcon = Descendants(view).OfType<Icon>().Single(i => i.Kind == IconKind.Inbox);

        try
        {
            // Swapping the theme moves ForegroundSubtle — a raw ColorOverride snapshotted at
            // construction (the Dark default) would keep the old value.
            ThemeManager.SetTheme(AppTheme.Light);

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

    // ── Inline new-folder row (FileDialogs-2 / T-6.19) ──

    [Fact]
    public void ListRowRect_IsThePaintedRowBounds_AndNotIndexTimesItemHeight()
    {
        // The inline new-folder editor is positioned from ListBox.RowContentRect — the same function
        // the row hit-test reads. ItemTemplate paints inset from that row by the density-tracked hosted
        // padding, so its Bounds is HostedContentRect (RowContentRect inset), not RowContentRect itself.
        // This pins ItemTemplate's Bounds against the ACTUAL painted row rectangle so a hosted template
        // cannot drift from where it is drawn, and records why neither an overlay nor a template must
        // re-derive the maths: the real stride is ItemHeight + 2, plus a border, a 2px top pad, a 2px
        // fill inset, and a scrollbar reserve when overflowing. The expected rect below is written out
        // longhand from RowContentRect + the raw density tokens rather than by calling HostedContentRect
        // (the code under test) — otherwise this would compare the function against itself and could not
        // catch a broken inset, across ShowBorder false/true, two scroll offsets, and an overflowing list
        // with the scrollbar reserve active.
        foreach (bool showBorder in new[] { false, true })
        {
            var painted = new Dictionary<int, Rectangle>();
            var list = new ListBox
            {
                Width = 200,
                Height = 160,
                ItemHeight = 24,
                ShowBorder = showBorder,
            };
            for (int i = 0; i < 12; i++)
                list.Items.Add($"Item {i}");
            list.ItemTemplate = (_, ictx) => painted[ictx.Index] = ictx.Bounds;
            list.IsVisualNode = true;
            list.ArrangeOverride(new Rectangle(0, 0, 200, 160));

            foreach (int offset in new[] { 0, 37 })
            {
                painted.Clear();
                list.SnapScrollForTest(offset);
                VisualTreeRenderer.Render(list, new RecordingDrawingContext(), 200, 160);

                Assert.NotEmpty(painted);
                foreach (var (index, bounds) in painted)
                {
                    var row = list.RowContentRect(index);
                    int insetX = ThemeManager.Current.SpacingSm;
                    int insetY = ThemeManager.Current.SpacingXs;
                    var expected = new Rectangle(
                        row.X + insetX,
                        row.Y + insetY,
                        Math.Max(0, row.Width - insetX * 2),
                        Math.Max(0, row.Height - insetY * 2)
                    );
                    Assert.Equal(expected, bounds);
                }

                int probe = painted.Keys.Max();
                Assert.NotEqual(probe * list.ItemHeight - offset, list.RowContentRect(probe).Y);
            }
        }
    }

    // Absolute geometry of the new-folder row editor in a 900x600 Open-mode view, hand-derived from
    // the tokens and the dock order rather than read back from the value under test. Docking: top bar
    // 46, status bar CellSm 24, nav pane 170, preview pane 240, button row 56, name row 40 — so the
    // list host fills (170, 46, 490, 434) and the list, arranged by a Layout-less Panel, fills it. The
    // placeholder is row 1 (below ".."), and RowContentRect(1) on a borderless, non-overflowing list is
    // x = 2 (fill inset), y = 2 (top pad) + 1 * (Cell 32 + 2 stride), width = 490 - 2 * 2, height = Cell.
    private const int ListOriginX = 170;
    private const int ListOriginY = 46;
    private static readonly Rectangle NewFolderRowRect = new(2, 36, 486, 32);

    [Fact]
    public void NewFolder_EditorOpensOverTheListsOwnRowRect_AndRendersTheBuiltInTextBoxsOwnRoundedBoxThere()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            view.BeginNewFolderForTest();

            int row = view.NewFolderRowForTest;
            Assert.Equal(1, row); // directly below the ".." parent row
            var host = view.NewFolderHostForTest;
            Assert.True(host.IsOpen);
            Assert.Equal(view.ListForTest.RowContentRect(row), host.CellRect);
            Assert.Equal(NewFolderRowRect, host.EditorRect); // the rect verbatim — no inset, no chrome
            Assert.Equal((ListOriginX, ListOriginY), OriginWithin(view, view.ListForTest));

            // The editor is rendered BY THE LIST from that same rect through the painted path, and
            // every visible pixel is the built-in TextBox's own box style: a RadiusMd border ring with
            // the SurfaceSunken field inset 1px inside it. The host contributes no chrome of its own.
            var ctx = new RecordingDrawingContext();
            VisualTreeRenderer.Render(view, ctx, ViewW, ViewH);
            var tokens = ThemeManager.Current;
            Assert.Contains(
                ctx.Rects,
                r =>
                    r.Op == "FillRoundedRect"
                    && SameRgb(r.Color, tokens.Border)
                    && r is { X: 172f, Y: 82f, W: 486f, H: 32f }
                    && r.Radius == tokens.RadiusMd
            );
            Assert.Contains(
                ctx.Rects,
                r =>
                    r.Op == "FillRoundedRect"
                    && SameRgb(r.Color, tokens.SurfaceSunken)
                    && r is { X: 173f, Y: 83f, W: 484f, H: 30f }
                    && r.Radius == tokens.RadiusMd - 1
            );

            // ... and the seed name is drawn vAlign-centred across the field's FULL content height,
            // which is where the vertical centring of the built-in control comes from.
            Assert.Contains(ctx.Texts, t => t.Text == "New folder" && t is { Y: 83f, H: 30f, VAlign: 1 });
        });
    }

    /// <summary>
    /// The view inside a window with a live <see cref="InputRouter"/>. Presses have to go through the
    /// router: it applies its click focus AFTER the dispatch, and that step is where the editor-blur
    /// commit lives — a direct <c>OnMouseDown</c> call would pass vacuously.
    /// </summary>
    private static (FileBrowserView View, InputRouter Router) RoutedView(string dir, FileBrowserMode mode = FileBrowserMode.Open)
    {
        var window = new Window { Width = ViewW, Height = ViewH };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var view = new FileBrowserView(mode, null, dir, null);
        view.IsVisualNode = true;
        ContainerControl.PropagateVisualMode(view);
        window.Add(view);
        view.ArrangeOverride(new Rectangle(0, 0, ViewW, ViewH));
        return (view, router);
    }

    /// <summary>Window-coordinate centre of the open new-folder editor (the view sits at the window origin).</summary>
    private static (int X, int Y) NewFolderEditorCentre() =>
        (
            ListOriginX + NewFolderRowRect.X + NewFolderRowRect.Width / 2,
            ListOriginY + NewFolderRowRect.Y + NewFolderRowRect.Height / 2
        );

    [Fact]
    public void NewFolder_EditorRendersTheFocusedFieldsAccentRing_AtTheSameAbsoluteGeometry()
    {
        // The pin above renders through ArrangedView, which attaches no window — so FocusTextEditor
        // early-returns and the ring resolves to the UNFOCUSED Tokens.Border. Live, the host focuses the
        // field on open, which is the state a user actually sees. Same absolute geometry, accent ring:
        // the box is state-independent in size and radius, and only its border colour moves.
        WithTempDir(dir =>
        {
            var (view, router) = RoutedView(dir);
            view.BeginNewFolderForTest();
            Assert.Same(view.NewFolderEditorForTest, router.FocusedControl); // precondition: focused on open

            var ctx = new RecordingDrawingContext();
            VisualTreeRenderer.Render(view, ctx, ViewW, ViewH);
            var tokens = ThemeManager.Current;
            Assert.Contains(
                ctx.Rects,
                r =>
                    r.Op == "FillRoundedRect"
                    && SameRgb(r.Color, tokens.Primary.Base)
                    && r is { X: 172f, Y: 82f, W: 486f, H: 32f }
                    && r.Radius == tokens.RadiusMd
            );
            Assert.Contains(
                ctx.Rects,
                r =>
                    r.Op == "FillRoundedRect"
                    && SameRgb(r.Color, tokens.SurfaceSunken)
                    && r is { X: 173f, Y: 83f, W: 484f, H: 30f }
                    && r.Radius == tokens.RadiusMd - 1
            );
        });
    }

    [Fact]
    public void NewFolder_PressInsideTheEditor_RoutedThroughTheRouter_KeepsTheSessionAndTheFieldsFocus()
    {
        WithTempDir(dir =>
        {
            var (view, router) = RoutedView(dir);
            view.BeginNewFolderForTest();
            var editor = view.NewFolderEditorForTest;
            Assert.NotNull(editor);
            Assert.Same(editor, router.FocusedControl); // precondition: the field owns keyboard focus

            var (cx, cy) = NewFolderEditorCentre();
            router.HandleMouseDown(MouseButton.Left, cx, cy);

            // The press placed a caret; it did not blur the field into OnNewFolderBlur → CommitNewFolder.
            Assert.True(view.NewFolderHostForTest.IsOpen);
            Assert.Equal(1, view.NewFolderRowForTest);
            Assert.Same(editor, router.FocusedControl);
            Assert.False(Directory.Exists(Path.Combine(dir, "New folder")));
        });
    }

    [Fact]
    public void NewFolder_RightPressInsideTheEditor_RoutedThroughTheRouter_KeepsTheSessionAndTheFieldsFocus()
    {
        // The field's own cut/copy/paste menu is the whole point of a right-click in a text editor, and
        // the list's press path returns early on anything but Left — so the forwarding branch has to sit
        // above that early return, or a right-click commits the folder instead of opening the menu.
        WithTempDir(dir =>
        {
            var (view, router) = RoutedView(dir);
            view.BeginNewFolderForTest();
            var editor = view.NewFolderEditorForTest;

            var (cx, cy) = NewFolderEditorCentre();
            router.HandleMouseDown(MouseButton.Right, cx, cy);

            Assert.True(view.NewFolderHostForTest.IsOpen);
            Assert.Same(editor, router.FocusedControl);
            Assert.False(Directory.Exists(Path.Combine(dir, "New folder")));
        });
    }

    [Fact]
    public void NewFolder_PressOutsideTheEditor_RoutedThroughTheRouter_StillCommitsExplorerStyle()
    {
        // The forwarding is rect-scoped: a click away is still the Explorer commit gesture.
        WithTempDir(dir =>
        {
            var (view, router) = RoutedView(dir);
            view.BeginNewFolderForTest();

            var (cx, _) = NewFolderEditorCentre();
            router.HandleMouseDown(MouseButton.Left, cx, ListOriginY + 8); // row 0 — the ".." row

            Assert.False(view.NewFolderHostForTest.IsOpen);
            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.True(Directory.Exists(Path.Combine(dir, "New folder")));
        });
    }

    [Fact]
    public void NewFolder_InsertsAPlaceholderRowBelowTheParentRow_KeepingItemsInLockStep()
    {
        WithTempDir(dir =>
        {
            Directory.CreateDirectory(Path.Combine(dir, "alpha"));
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            var view = ArrangedView(dir);
            int before = view.EntriesForTest.Count;

            view.BeginNewFolderForTest();

            var entries = view.EntriesForTest;
            Assert.Equal(before + 1, entries.Count);
            Assert.True(entries[0].IsParent);
            Assert.True(entries[1].IsPlaceholder);
            Assert.Single(entries, e => e.IsPlaceholder);
            // The item template indexes _entries by row, so the two must stay in lock-step.
            Assert.Equal(entries.Count, view.ListForTest.Items.Count);
            Assert.Equal(entries[1].Name, view.ListForTest.Items[1]);

            // The editor is hosted over the row, not docked into the view tree (the old strip's shape).
            Assert.NotNull(view.NewFolderEditorForTest);
            Assert.DoesNotContain(Descendants(view), c => ReferenceEquals(c, view.NewFolderEditorForTest));
        });
    }

    [Fact]
    public void NewFolder_PlaceholderRowIsNeverAResult_NorCountedInTheStatusLine()
    {
        WithTempDir(dir =>
        {
            Directory.CreateDirectory(Path.Combine(dir, "alpha"));
            var view = ArrangedView(dir, FileBrowserMode.Folder);
            string status = view.StatusTextForTest;
            Assert.Equal("1 item", status); // precondition: the pending row must not change this

            view.BeginNewFolderForTest();

            // The placeholder row IS the selected row (it is the one being typed into) ...
            Assert.Equal(view.NewFolderRowForTest, view.ListForTest.SelectedIndex);
            // ... but it resolves as "no selection", so Folder mode yields the current directory
            // instead of the not-yet-existing placeholder path.
            Assert.Equal(dir, view.ResolveResultForTest());
            Assert.Equal(status, view.StatusTextForTest);
        });
    }

    [Fact]
    public void NewFolder_PlaceholderRowIsNotNavigable()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            view.BeginNewFolderForTest();

            view.ActivateForTest(view.NewFolderRowForTest); // double-click on the row edge
            Assert.Equal(dir, view.CurrentDirForTest);
            Assert.True(view.NewFolderHostForTest.IsOpen);
        });
    }

    [Fact]
    public void NewFolder_PendingRowSuppressesTheEmptyOverlay_AndCancelRestoresIt()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir); // empty folder → the empty-state overlay shows
            Assert.True(view.EmptyOverlayForTest.Visible);

            view.BeginNewFolderForTest();
            Assert.False(view.EmptyOverlayForTest.Visible);

            Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Escape));
            Assert.True(view.EmptyOverlayForTest.Visible);
        });
    }

    [Fact]
    public void NewFolder_EnterClaimsTheKey_CreatesTheDirectoryAndSelectsIt()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            view.BeginNewFolderForTest();
            view.NewFolderEditorForTest!.Text = "Reports";

            Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));

            Assert.True(Directory.Exists(Path.Combine(dir, "Reports")));
            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.False(view.NewFolderHostForTest.IsOpen);
            Assert.DoesNotContain(view.EntriesForTest, e => e.IsPlaceholder);

            int selected = view.ListForTest.SelectedIndex;
            Assert.True(selected >= 0, "the freshly created folder should be selected");
            Assert.Equal("Reports", view.EntriesForTest[selected].Name);
        });
    }

    [Fact]
    public void NewFolder_CommittedInMultiSelectMode_HighlightsTheCreatedRow()
    {
        // Regression: CommitNewFolder only ever does `_list.SelectedIndex = idx`. SelectedIndex's
        // setter reconciles SelectedIndices from that assignment only in Single mode, so in Multiple
        // mode the created row was focused but never highlighted — paint reads SelectedIndices, not
        // SelectedIndex. BeginNewFolder already works around exactly this (SelectedIndices.Add); the
        // commit path lacked the mirror.
        WithTempDir(dir =>
        {
            var view = new FileBrowserView(FileBrowserMode.Open, null, dir, null, multiSelect: true);
            view.IsVisualNode = true;
            ContainerControl.PropagateVisualMode(view);
            view.ArrangeOverride(new Rectangle(0, 0, ViewW, ViewH));

            view.BeginNewFolderForTest();
            view.NewFolderEditorForTest!.Text = "Reports";
            Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));

            int selected = view.ListForTest.SelectedIndex;
            Assert.True(selected >= 0, "the freshly created folder should be focused");
            Assert.Contains(selected, view.ListForTest.SelectedIndices);
        });
    }

    [Fact]
    public void NewFolder_EmptyBox_CommitsTheDefaultName()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            view.BeginNewFolderForTest();
            view.NewFolderEditorForTest!.Text = "";

            Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));

            Assert.True(Directory.Exists(Path.Combine(dir, "New folder")));
        });
    }

    [Fact]
    public void NewFolder_InvalidName_StillClaimsEnter_AndKeepsTheEditorOpen()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            view.BeginNewFolderForTest();
            view.NewFolderEditorForTest!.Text = "bad/name";

            // Claimed even though the commit is refused: the dialog must never confirm behind an
            // open editor just because the typed name is unusable.
            Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));
            Assert.True(view.NewFolderHostForTest.IsOpen);
            Assert.True(view.NewFolderRowForTest >= 0);
            Assert.Empty(Directory.GetDirectories(dir));
        });
    }

    [Fact]
    public void NewFolder_EscapeCancelsTheEdit_AndTheModalPumpDoesNotCloseTheDialog()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            int before = view.EntriesForTest.Count;
            view.BeginNewFolderForTest();
            Assert.True(view.NewFolderHostForTest.IsOpen); // precondition

            // The pump's decision function, given the claim FileBrowserDialog wires: Esc is Claimed,
            // so DialogModalHost.Run never reaches dialog.Close() and the file dialog stays open.
            Assert.Equal(
                ModalKeyDisposition.Claimed,
                DialogModalHost.ClassifyKeyDown(VirtualKeys.Escape, hasDefaultAction: true, view.TryClaimInlineEditorKey)
            );

            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.False(view.NewFolderHostForTest.IsOpen);
            Assert.Equal(before, view.EntriesForTest.Count);
            Assert.DoesNotContain(view.EntriesForTest, e => e.IsPlaceholder);
            Assert.Empty(Directory.GetDirectories(dir));
        });
    }

    [Fact]
    public void NoNewFolderEditor_ModalPumpStillClosesOnEscape_AndRunsTheDefaultActionOnEnter()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            Assert.False(view.TryClaimInlineEditorKey(VirtualKeys.Escape));
            Assert.False(view.TryClaimInlineEditorKey(VirtualKeys.Return));

            Assert.Equal(
                ModalKeyDisposition.Close,
                DialogModalHost.ClassifyKeyDown(VirtualKeys.Escape, hasDefaultAction: true, view.TryClaimInlineEditorKey)
            );
            Assert.Equal(
                ModalKeyDisposition.DefaultAction,
                DialogModalHost.ClassifyKeyDown(VirtualKeys.Return, hasDefaultAction: true, view.TryClaimInlineEditorKey)
            );
        });
    }

    [Fact]
    public void ClassifyKeyDown_WithoutAClaim_KeepsTheOriginalPumpPolicy()
    {
        Assert.Equal(ModalKeyDisposition.Close, DialogModalHost.ClassifyKeyDown(VirtualKeys.Escape, true, null));
        Assert.Equal(ModalKeyDisposition.Close, DialogModalHost.ClassifyKeyDown(VirtualKeys.Escape, false, null));
        Assert.Equal(ModalKeyDisposition.DefaultAction, DialogModalHost.ClassifyKeyDown(VirtualKeys.Return, true, null));
        Assert.Equal(ModalKeyDisposition.Dispatch, DialogModalHost.ClassifyKeyDown(VirtualKeys.Return, false, null));
        Assert.Equal(ModalKeyDisposition.Dispatch, DialogModalHost.ClassifyKeyDown(VirtualKeys.Tab, true, null));

        // A claim is consulted for Enter/Esc only, so a claiming dialog cannot change how the pump
        // treats the rest of the keyboard.
        var seen = new List<int>();
        bool Claim(int vk)
        {
            seen.Add(vk);
            return true;
        }

        Assert.Equal(ModalKeyDisposition.Dispatch, DialogModalHost.ClassifyKeyDown(VirtualKeys.Tab, true, Claim));
        Assert.Equal(ModalKeyDisposition.Dispatch, DialogModalHost.ClassifyKeyDown(0x41, true, Claim)); // 'A'
        Assert.Empty(seen);
        Assert.Equal(ModalKeyDisposition.Claimed, DialogModalHost.ClassifyKeyDown(VirtualKeys.Return, true, Claim));
        Assert.Equal([VirtualKeys.Return], seen);
    }

    [Fact]
    public void NewFolder_ResizingTheHostDismissesTheEdit()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            var list = view.ListForTest;
            view.BeginNewFolderForTest();

            int row = view.NewFolderRowForTest;
            var chromeCell = view.NewFolderHostForTest.CellRect;
            Assert.Equal(list.RowContentRect(row), chromeCell); // precondition: opened on the row
            int widthBefore = list.Width;

            // Both hosts are user-resizable (WindowDialog.Resizable, ModalHostWindow.CanResize), and the
            // editor rect — plus, live, the native EDIT arranged once — is captured at Open.
            view.ArrangeOverride(new Rectangle(0, 0, ViewW + 300, ViewH));

            Assert.True(list.Width > widthBefore, "precondition: the list must actually have grown");
            Assert.NotEqual(chromeCell.Width, list.RowContentRect(row).Width); // the painted row moved
            Assert.False(view.NewFolderHostForTest.IsOpen, "a resize must dismiss the inline editor");
            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.DoesNotContain(view.EntriesForTest, e => e.IsPlaceholder);
            Assert.Empty(Directory.GetDirectories(dir)); // dismissing discards, it never creates
        });
    }

    [Fact]
    public void NewFolder_DisposingTheViewTearsDownAnOpenEdit()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            view.BeginNewFolderForTest();
            var editor = view.NewFolderEditorForTest!;
            Assert.False(editor.IsDisposed); // precondition

            view.Dispose(); // the dialog closing (title-bar X / Alt+F4) disposes its content

            // The editor is deliberately detached from the control tree, so the tree's own disposal
            // never reaches it: with no explicit teardown its native EDIT stays registered in
            // TextBox's static hwnd map, rooting the box and — through Submitted — this whole view.
            Assert.True(editor.IsDisposed);
            Assert.Null(view.NewFolderEditorForTest);
            Assert.False(view.NewFolderHostForTest.IsOpen);
            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.Empty(Directory.GetDirectories(dir)); // teardown writes nothing to disk
        });
    }

    [Fact]
    public void DisposingTheView_WithNoPendingEdit_IsAnIdempotentNoOp()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            Assert.Equal(-1, view.NewFolderRowForTest); // precondition: no edit open
            Assert.Null(view.NewFolderEditorForTest);

            view.Dispose();
            view.Dispose();

            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.False(view.NewFolderHostForTest.IsOpen);
        });
    }

    [Fact]
    public void NewFolder_ListingRebuildDiscardsThePendingEdit()
    {
        WithTempDir(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            var view = ArrangedView(dir);
            view.BeginNewFolderForTest();
            Assert.True(view.NewFolderHostForTest.IsOpen); // precondition

            view.SetSearchForTest("a"); // the search box rebuilds the listing under the editor

            Assert.False(view.NewFolderHostForTest.IsOpen);
            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.DoesNotContain(view.EntriesForTest, e => e.IsPlaceholder);
        });
    }

    [Fact]
    public void NewFolder_EveryScrollEntryPointDismissesTheEdit()
    {
        WithTempDir(dir =>
        {
            for (int i = 0; i < 60; i++)
                Directory.CreateDirectory(Path.Combine(dir, $"dir{i:00}"));
            var view = ArrangedView(dir);
            var list = view.ListForTest;
            VisualTreeRenderer.Render(view, new RecordingDrawingContext(), ViewW, ViewH); // realizes the scrollbar track

            int stride = list.ItemHeight + 2;
            Assert.True(list.Items.Count * stride > list.Height, "the listing must overflow, or nothing can scroll");

            void Reopen()
            {
                view.BeginNewFolderForTest();
                Assert.True(view.NewFolderHostForTest.IsOpen);
            }

            void AssertDismissed(string entryPoint)
            {
                Assert.False(view.NewFolderHostForTest.IsOpen, $"{entryPoint} must dismiss the inline editor");
                Assert.Equal(-1, view.NewFolderRowForTest);
                Assert.DoesNotContain(view.EntriesForTest, e => e.IsPlaceholder);
            }

            // 1) Wheel.
            Reopen();
            Assert.True(((IScrollable)list).HandleScroll(-NativeConstants.WHEEL_DELTA, horizontal: false));
            AssertDismissed("a wheel scroll");

            // 2) Keyboard: Down scrolls once the selection walks past the bottom of the view.
            list.SnapScrollForTest(0);
            Reopen();
            for (int i = 0; i < 200 && list.ScrollOffsetForTest == 0; i++)
                list.OnKeyDown(0x28); // VK_DOWN
            Assert.True(list.ScrollOffsetForTest > 0, "keyboard navigation must have scrolled");
            AssertDismissed("keyboard navigation");

            // 3) Scrollbar: a click on the strip's increment stepper.
            list.SnapScrollForTest(0);
            Reopen();
            int before = list.ScrollOffsetForTest;
            list.OnMouseDown(MouseButton.Left, list.Width - ScrollbarPainter.StripWidth / 2, list.Height - 3);
            Assert.NotEqual(before, list.ScrollOffsetForTest);
            AssertDismissed("a scrollbar click");

            // 4) ScrollToTop (the listing-reset path).
            Reopen();
            Assert.True(list.ScrollOffsetForTest > 0, "precondition: scrolled away from the top");
            list.ScrollToTop();
            AssertDismissed("ScrollToTop");

            // 5) The programmatic snap the test seam and the scrollbar drag share.
            Reopen();
            int snapped = list.ScrollOffsetForTest + 40;
            list.SnapScrollForTest(snapped);
            Assert.Equal(snapped, list.ScrollOffsetForTest);
            AssertDismissed("a programmatic scroll");
        });
    }

    // ── Click-to-edit path (address bar) ──

    /// <summary>
    /// Clicks the breadcrumb's reserved tail through the real control, so the test exercises the
    /// EditRequested wiring rather than a private entry point. Every laid-out chip is clamped to
    /// Width - EditAffordanceWidth, so the last pixel of the bar can never be a chip.
    /// </summary>
    private static void ClickBreadcrumbTail(FileBrowserView view)
    {
        var bar = view.BreadcrumbForTest;
        Assert.True(bar.Width > 0, "precondition: the breadcrumb must be arranged");
        bar.OnMouseDown(MouseButton.Left, bar.Width - 1, bar.Height / 2);
    }

    [Fact]
    public void BreadcrumbTailClick_SwapsTheBreadcrumbForAPathEditor()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            var bar = view.BreadcrumbForTest;
            Assert.True(bar.Visible); // precondition: the breadcrumb is the visible address widget
            Assert.Null(view.PathEditorForTest);

            ClickBreadcrumbTail(view);

            var box = view.PathEditorForTest;
            Assert.NotNull(box);
            Assert.Equal(dir, box!.Text); // pre-filled with the current directory
            Assert.True(box.SubmitOnEnter);
            Assert.Contains(box, Descendants(view)); // it really is in the top bar's breadcrumb slot
            Assert.Equal(bar.Parent, box.Parent); // same slot, so it inherits the breadcrumb's rect
            Assert.False(bar.Visible, "the breadcrumb must yield the slot while editing");
            // Yielding the slot means hidden, not removed: a control outside the tree is never reached
            // by window teardown, and Remove would have disposed it outright.
            Assert.False(bar.IsDisposed);
            Assert.Contains(bar, Descendants(view));
            Assert.True(view.IsEditingPathForTest);
        });
    }

    [Fact]
    public void PathEdit_EscapeRestoresALiveBreadcrumb()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            var bar = view.BreadcrumbForTest;
            var segmentsBefore = bar.VisibleItemsForTest(bar.Width);

            ClickBreadcrumbTail(view);
            var box = view.PathEditorForTest!;
            Assert.False(bar.Visible); // precondition: the swap actually happened
            Assert.True(view.IsEditingPathForTest);

            // Esc through the TextBox's own handler — the path the async WindowDialog/ModalDialog
            // hosts take, where a local Cancelled handler wins before InputRouter.HandleEscape.
            Assert.True(box.HandleEscapeKey());

            // The edit was cancelled, and the breadcrumb — not a fresh replacement — is back.
            Assert.False(view.IsEditingPathForTest);
            Assert.Null(view.PathEditorForTest);
            Assert.True(box.IsDisposed);
            Assert.DoesNotContain(box, Descendants(view));
            Assert.Same(bar, view.BreadcrumbForTest);
            Assert.True(bar.Visible);

            // Alive, not merely reference-identical. IsDisposed is asserted explicitly because a
            // BreadcrumbBar keeps answering VisibleItemsForTest and keeps firing SegmentClicked after
            // Dispose() — swapping it out with ContainerControl.Remove (which DisposeTree's the subtree)
            // would leave every behavioural assertion below still passing.
            Assert.False(bar.IsDisposed, "the breadcrumb must be hidden for the edit, never disposed");
            Assert.Contains(bar, Descendants(view)); // and never detached from the tree that disposes it
            Assert.Equal(segmentsBefore, bar.VisibleItemsForTest(bar.Width));
            var root = bar.ItemGeometryForTest(bar.Width).First(i => i.SegIndex == 0);
            bar.OnMouseDown(MouseButton.Left, (int)(root.X + root.Width / 2f), bar.Height / 2);
            Assert.Null(view.CurrentDirForTest); // "This PC" — the click navigated
        });
    }

    [Fact]
    public void PathEdit_FocusLossRestoresTheBreadcrumbWithoutNavigating()
    {
        WithTempDir(dir =>
        {
            var sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            var view = ArrangedView(dir);

            ClickBreadcrumbTail(view);
            view.PathEditorForTest!.Text = sub;
            Assert.False(view.BreadcrumbForTest.Visible); // precondition

            view.PathEditBlurForTest();

            Assert.False(view.IsEditingPathForTest);
            Assert.True(view.BreadcrumbForTest.Visible);
            Assert.Equal(dir, view.CurrentDirForTest); // click-away reverts; it never navigates
        });
    }

    [Fact]
    public void PathEdit_SubmittingAnExistingDirectoryNavigates_QuotesAndAll()
    {
        WithTempDir(dir =>
        {
            var sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            var view = ArrangedView(dir);

            ClickBreadcrumbTail(view);
            view.PathEditorForTest!.Text = $"  \"{sub}\"  ";
            view.PathEditorForTest.RaiseSubmittedForTest();

            Assert.Equal(sub, view.CurrentDirForTest);
            Assert.False(view.IsEditingPathForTest);
            Assert.True(view.BreadcrumbForTest.Visible);
            Assert.Null(view.PathEditorForTest);
        });
    }

    [Fact]
    public void PathEdit_SubmittingAnUnresolvablePathKeepsTheEditorOpen()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            ClickBreadcrumbTail(view);
            var box = view.PathEditorForTest!;
            box.Text = Path.Combine(dir, "no-such-folder");

            box.RaiseSubmittedForTest();

            Assert.True(view.IsEditingPathForTest, "an unresolvable path must not silently discard what was typed");
            Assert.Same(box, view.PathEditorForTest);
            Assert.False(view.BreadcrumbForTest.Visible);
            Assert.Equal(dir, view.CurrentDirForTest); // and it navigated nowhere
        });
    }

    [Fact]
    public void PathEdit_SubmittingAnExistingFile_ConfirmsAndSetsResultInOpenMode()
    {
        WithTempDir(dir =>
        {
            var file = Path.Combine(dir, "a.txt");
            File.WriteAllText(file, "x");
            var view = ArrangedView(dir);
            string? confirmed = null;
            string? resultAtRaise = null;
            view.Confirmed += p =>
            {
                confirmed = p;
                resultAtRaise = view.Result; // Result must already be set when subscribers run
            };

            ClickBreadcrumbTail(view);
            view.PathEditorForTest!.Text = file;
            view.PathEditorForTest.RaiseSubmittedForTest();

            Assert.Equal(file, confirmed);
            Assert.Equal(file, resultAtRaise);
            Assert.Equal(file, view.Result);
            Assert.False(view.IsEditingPathForTest);
        });
    }

    [Fact]
    public void PathEdit_SubmittingAFileInSaveMode_NavigatesAndSeedsTheNameBox()
    {
        WithTempDir(dir =>
        {
            var sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            var view = ArrangedView(dir, FileBrowserMode.Save);
            bool confirmed = false;
            view.Confirmed += _ => confirmed = true;

            ClickBreadcrumbTail(view);
            view.PathEditorForTest!.Text = Path.Combine(sub, "report.txt"); // does not exist yet
            view.PathEditorForTest.RaiseSubmittedForTest();

            Assert.Equal(sub, view.CurrentDirForTest);
            Assert.Equal("report.txt", view.NameBoxTextForTest);
            Assert.False(confirmed, "Save must never confirm straight off the address bar");
            Assert.False(view.IsEditingPathForTest);
        });
    }

    [Fact]
    public void PathEdit_EmptyInputRestoresWithoutNavigating()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            ClickBreadcrumbTail(view);
            view.PathEditorForTest!.Text = "   ";

            view.PathEditorForTest.RaiseSubmittedForTest();

            Assert.False(view.IsEditingPathForTest);
            Assert.True(view.BreadcrumbForTest.Visible);
            Assert.Equal(dir, view.CurrentDirForTest);
        });
    }

    [Fact]
    public void PathEdit_AtTheDrivesView_OpensAnEmptyBox()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            view.SeedForTest(null, -1, ""); // the "This PC" drives listing
            Assert.Null(view.CurrentDirForTest); // precondition

            ClickBreadcrumbTail(view);

            Assert.Equal("", view.PathEditorForTest!.Text);
            Assert.Equal("This PC", view.PathEditorForTest.Placeholder);
        });
    }

    [Fact]
    public void PathEdit_ClaimsEnterAndEscapeForTheSynchronousPump()
    {
        WithTempDir(dir =>
        {
            var sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            var view = ArrangedView(dir);
            ClickBreadcrumbTail(view);
            Assert.True(view.IsEditingPathForTest); // precondition

            // The pump swallows Esc before TranslateMessage, so without a claim it would close the
            // whole file dialog instead of cancelling the edit.
            Assert.Equal(
                ModalKeyDisposition.Claimed,
                DialogModalHost.ClassifyKeyDown(VirtualKeys.Escape, hasDefaultAction: true, view.TryClaimInlineEditorKey)
            );
            Assert.False(view.IsEditingPathForTest);
            Assert.True(view.BreadcrumbForTest.Visible);
            Assert.Equal(dir, view.CurrentDirForTest);

            // Enter, likewise, would otherwise run DefaultAction and confirm the dialog.
            ClickBreadcrumbTail(view);
            view.PathEditorForTest!.Text = sub;
            Assert.Equal(
                ModalKeyDisposition.Claimed,
                DialogModalHost.ClassifyKeyDown(VirtualKeys.Return, hasDefaultAction: true, view.TryClaimInlineEditorKey)
            );
            Assert.Equal(sub, view.CurrentDirForTest);
            Assert.False(view.IsEditingPathForTest);

            // Everything else stays with the editor.
            ClickBreadcrumbTail(view);
            Assert.False(view.TryClaimInlineEditorKey(VirtualKeys.Tab));
            Assert.False(view.TryClaimInlineEditorKey(0x41)); // 'A'
        });
    }

    [Fact]
    public void PathEdit_AnUnresolvableEnterStaysClaimed_SoTheDialogNeverConfirmsBehindIt()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            bool confirmed = false;
            view.Confirmed += _ => confirmed = true;
            ClickBreadcrumbTail(view);
            view.PathEditorForTest!.Text = Path.Combine(dir, "no-such-folder");

            Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Return));

            Assert.True(view.IsEditingPathForTest);
            Assert.False(confirmed);
        });
    }

    [Fact]
    public void PathEdit_TriggerConfirmRoutesToTheOpenEditor()
    {
        WithTempDir(dir =>
        {
            var sub = Path.Combine(dir, "sub");
            Directory.CreateDirectory(sub);
            var view = ArrangedView(dir);
            bool confirmed = false;
            view.Confirmed += _ => confirmed = true;

            ClickBreadcrumbTail(view);
            view.PathEditorForTest!.Text = sub;
            view.TriggerConfirm(); // the primary button / an Enter the pump did not claim

            Assert.Equal(sub, view.CurrentDirForTest);
            Assert.False(confirmed, "the open address editor owns the confirm gesture");
        });
    }

    [Fact]
    public void PathEdit_AndTheNewFolderEditorAreMutuallyExclusive()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);

            // Opening the address editor discards a pending new-folder row.
            view.BeginNewFolderForTest();
            Assert.True(view.NewFolderHostForTest.IsOpen); // precondition
            ClickBreadcrumbTail(view);
            Assert.True(view.IsEditingPathForTest);
            Assert.False(view.NewFolderHostForTest.IsOpen);
            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.DoesNotContain(view.EntriesForTest, e => e.IsPlaceholder);

            // And New folder is a no-op while the address editor holds the gesture.
            view.BeginNewFolderForTest();
            Assert.Equal(-1, view.NewFolderRowForTest);
            Assert.False(view.NewFolderHostForTest.IsOpen);
            Assert.True(view.IsEditingPathForTest);
            Assert.Empty(Directory.GetDirectories(dir));
        });
    }

    [Fact]
    public void PathEdit_ListingRebuildDiscardsTheOpenEditor()
    {
        WithTempDir(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            var view = ArrangedView(dir);
            ClickBreadcrumbTail(view);
            Assert.True(view.IsEditingPathForTest); // precondition

            view.SetSearchForTest("a"); // the search box rebuilds the listing under the editor

            Assert.False(view.IsEditingPathForTest);
            Assert.Null(view.PathEditorForTest);
            Assert.True(view.BreadcrumbForTest.Visible);
        });
    }

    [Fact]
    public void PathEdit_DisposingTheViewTearsDownTheOpenEditor()
    {
        WithTempDir(dir =>
        {
            var view = ArrangedView(dir);
            ClickBreadcrumbTail(view);
            var box = view.PathEditorForTest!;
            Assert.False(box.IsDisposed); // precondition

            view.Dispose(); // the dialog closing (title-bar X / Alt+F4) disposes its content

            Assert.True(box.IsDisposed);
            Assert.Null(view.PathEditorForTest);
            Assert.False(view.IsEditingPathForTest);

            view.Dispose(); // idempotent
        });
    }

    // ── Multi-select (T-6.20) ──

    private static FileBrowserView MultiSelectView(string dir, FileBrowserMode mode = FileBrowserMode.Open) =>
        new(mode, null, dir, null, multiSelect: true);

    [Fact]
    public void Ctor_MultiSelectTrueAndOpenMode_SetsTheListToMultipleSelection()
    {
        var view = MultiSelectView(Path.GetTempPath());
        Assert.Equal(ListSelectionMode.Multiple, view.ListForTest.SelectionMode);
    }

    [Fact]
    public void Ctor_MultiSelectTrue_SaveMode_IsIgnored_ListStaysSingleSelection()
    {
        var view = new FileBrowserView(FileBrowserMode.Save, null, Path.GetTempPath(), null, multiSelect: true);
        Assert.Equal(ListSelectionMode.Single, view.ListForTest.SelectionMode);
    }

    [Fact]
    public void Ctor_MultiSelectTrue_FolderMode_IsIgnored_ListStaysSingleSelection()
    {
        var view = new FileBrowserView(FileBrowserMode.Folder, null, Path.GetTempPath(), null, multiSelect: true);
        Assert.Equal(ListSelectionMode.Single, view.ListForTest.SelectionMode);
    }

    [Fact]
    public void Confirm_MultiSelect_MultipleFilesSelected_FiresConfirmedManyOnly_WithEveryPath()
    {
        WithTempDir(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "b.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "c.txt"), "x");
            var view = MultiSelectView(dir); // entries: [0]="..", [1]=a.txt, [2]=b.txt, [3]=c.txt

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
            view.ListForTest.SelectFromClickForTest(3, ctrl: true, shift: false);

            IReadOnlyList<string>? many = null;
            string? single = null;
            view.ConfirmedMany += p => many = p;
            view.Confirmed += p => single = p;

            view.TriggerConfirm();

            Assert.NotNull(many);
            Assert.Equal(new[] { Path.Combine(dir, "a.txt"), Path.Combine(dir, "c.txt") }, many);
            Assert.Null(single); // the multi-select path never also fires the single-path event
        });
    }

    [Fact]
    public void Confirm_MultiSelect_DirectoryMixedIntoAFileAnchoredSelection_ExcludesTheDirectory()
    {
        WithTempDir(dir =>
        {
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            var view = MultiSelectView(dir); // dirs sort first: [0]="..", [1]="sub", [2]="a.txt"

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false); // the directory first
            view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false); // then Ctrl-add the file — anchor = file

            IReadOnlyList<string>? many = null;
            view.ConfirmedMany += p => many = p;
            view.TriggerConfirm();

            Assert.NotNull(many);
            Assert.Equal(new[] { Path.Combine(dir, "a.txt") }, many);
        });
    }

    [Fact]
    public void Confirm_MultiSelect_AnchorIsADirectory_NavigatesInstead_OfConfirmingTheMixedSelection()
    {
        WithTempDir(dir =>
        {
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            var view = MultiSelectView(dir); // [0]="..", [1]="sub", [2]="a.txt"

            view.ListForTest.SelectFromClickForTest(2, ctrl: false, shift: false); // the file first
            view.ListForTest.SelectFromClickForTest(1, ctrl: true, shift: false); // then Ctrl-add the dir last — anchor = dir

            bool manyFired = false;
            view.ConfirmedMany += _ => manyFired = true;
            view.TriggerConfirm();

            Assert.False(manyFired);
            Assert.Equal(Path.Combine(dir, "sub"), view.CurrentDirForTest); // navigated, not confirmed
        });
    }

    [Fact]
    public void Confirm_MultiSelect_CtrlClickTogglesTheAnchorFolderOff_ConfirmsHighlightedFiles_InsteadOfNavigatingIntoIt()
    {
        // Regression: SelectFromClick moves SelectedIndex/anchor onto the clicked row even when a
        // Ctrl-click REMOVES it from SelectedIndices (toggle-off). Confirm's navigate branch used to
        // read only the anchor (SelectedEntry/SelectedIndex), so it would navigate into a folder the
        // user had just deselected and silently discard the two still-highlighted files.
        WithTempDir(dir =>
        {
            Directory.CreateDirectory(Path.Combine(dir, "sub"));
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "b.txt"), "x");
            var view = MultiSelectView(dir); // dirs first: [0]="..", [1]="sub", [2]="a.txt", [3]="b.txt"

            view.ListForTest.SelectFromClickForTest(2, ctrl: false, shift: false); // plain-click a.txt
            view.ListForTest.SelectFromClickForTest(3, ctrl: true, shift: false); // Ctrl-click b.txt
            view.ListForTest.SelectFromClickForTest(1, ctrl: true, shift: false); // Ctrl-click sub (add)
            view.ListForTest.SelectFromClickForTest(1, ctrl: true, shift: false); // Ctrl-click sub again (remove)

            // Precondition: the two files are still highlighted, but the anchor (SelectedIndex) is
            // left on the now-deselected folder row — exactly the state the probe found.
            Assert.Equal(new HashSet<int> { 2, 3 }, view.ListForTest.SelectedIndices);
            Assert.Equal(1, view.ListForTest.SelectedIndex);

            IReadOnlyList<string>? many = null;
            view.ConfirmedMany += p => many = p;
            view.TriggerConfirm();

            Assert.Equal(dir, view.CurrentDirForTest); // must NOT have navigated into "sub"
            Assert.NotNull(many);
            Assert.Equal(new[] { Path.Combine(dir, "a.txt"), Path.Combine(dir, "b.txt") }, many);
        });
    }

    [Fact]
    public void OnSelect_MultiSelect_MultipleFilesSelected_RendersQuotedNamesInTheNameBox()
    {
        WithTempDir(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "b.txt"), "x");
            var view = MultiSelectView(dir); // [0]="..", [1]=a.txt, [2]=b.txt

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
            view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false);

            Assert.Equal("\"a.txt\" \"b.txt\"", view.NameBoxTextForTest);
        });
    }

    [Fact]
    public void OnSelect_MultiSelect_ASingleFileSelected_RendersThePlainNameUnquoted()
    {
        WithTempDir(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            var view = MultiSelectView(dir);

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);

            Assert.Equal("a.txt", view.NameBoxTextForTest);
        });
    }

    [Fact]
    public void BeginNewFolder_DiscardsAnyPendingMultiSelection_RatherThanReindexingStaleIndices()
    {
        WithTempDir(dir =>
        {
            File.WriteAllText(Path.Combine(dir, "a.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "b.txt"), "x");
            File.WriteAllText(Path.Combine(dir, "c.txt"), "x");
            var view = MultiSelectView(dir); // [0]="..", [1]=a.txt, [2]=b.txt, [3]=c.txt

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
            view.ListForTest.SelectFromClickForTest(3, ctrl: true, shift: false);
            Assert.Equal(new HashSet<int> { 1, 3 }, view.ListForTest.SelectedIndices); // precondition

            view.BeginNewFolderForTest(); // placeholder inserts at row 1, shifting a.txt/b.txt/c.txt down by one

            // The stale {1,3} must not be reindexed to {2,4} or left dangling — it is dropped and
            // replaced by just the new placeholder row.
            Assert.Equal(new HashSet<int> { 1 }, view.ListForTest.SelectedIndices);
        });
    }

    [Fact]
    public void CancelNewFolder_ClearsTheSelectionHoldingTheRemovedPlaceholderRow()
    {
        WithTempDir(dir =>
        {
            var view = MultiSelectView(dir);
            view.BeginNewFolderForTest();
            Assert.NotEmpty(view.ListForTest.SelectedIndices); // precondition: the placeholder row is selected

            Assert.True(view.TryClaimInlineEditorKey(VirtualKeys.Escape));

            Assert.Empty(view.ListForTest.SelectedIndices);
        });
    }

    [Fact]
    public void Refresh_ClearsStaleMultiSelectionIndices_WhenNavigatingToADifferentDirectory()
    {
        WithTempDir(dir1 =>
        {
            WithTempDir(dir2 =>
            {
                File.WriteAllText(Path.Combine(dir1, "a.txt"), "x");
                File.WriteAllText(Path.Combine(dir1, "b.txt"), "x");
                File.WriteAllText(Path.Combine(dir2, "z.txt"), "x");
                var view = MultiSelectView(dir1); // [0]="..", [1]=a.txt, [2]=b.txt

                view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
                view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false);
                Assert.Equal(new HashSet<int> { 1, 2 }, view.ListForTest.SelectedIndices); // precondition

                view.SeedForTest(dir2, selectedIndex: -1, typedName: ""); // navigates + Refresh()s into dir2

                Assert.Empty(view.ListForTest.SelectedIndices);
            });
        });
    }

    // ── Multi-select preview: stacked glyph + count + summed size (T-4.11 / FileDialog-3) ──

    [Fact]
    public void OnSelect_MultiSelect_ThreeFilesSelected_EntersMultiPreviewState_WithCountAndSummedSize()
    {
        WithTempDir(dir =>
        {
            // 10 + 20 + 30 = 60 bytes total — FormatSize renders sub-1024 byte counts as "{n} B",
            // so the expected size string below is a literal, not a value read back from FormatSize.
            File.WriteAllBytes(Path.Combine(dir, "a.txt"), new byte[10]);
            File.WriteAllBytes(Path.Combine(dir, "b.txt"), new byte[20]);
            File.WriteAllBytes(Path.Combine(dir, "c.txt"), new byte[30]);
            var view = MultiSelectView(dir); // [0]="..", [1]=a.txt, [2]=b.txt, [3]=c.txt

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
            view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false);
            view.ListForTest.SelectFromClickForTest(3, ctrl: true, shift: false);

            var state = view.PreviewStateForTest;
            Assert.True(state.IsMulti);
            Assert.Equal("3 files selected", state.Name);
            Assert.Equal("60 B", state.Size);
            Assert.False(state.ImageVisible); // never a leftover single-file image
        });
    }

    [Fact]
    public void OnSelect_MultiSelect_TwoFilesPlusThePlaceholder_ExcludesThePlaceholderFromTheCount()
    {
        // T-6.19's rule: FileEntry.IsPlaceholder is never counted as an item. Forces the placeholder
        // row into the SAME selection as two real files via the existing seams (BeginNewFolderForTest
        // selects only the placeholder; Ctrl-click ADDS to that selection rather than replacing it),
        // so a naive raw SelectedIndices.Count would read 3 — the pin is that it reads 2.
        WithTempDir(dir =>
        {
            File.WriteAllBytes(Path.Combine(dir, "a.txt"), new byte[10]);
            File.WriteAllBytes(Path.Combine(dir, "b.txt"), new byte[20]);
            var view = MultiSelectView(dir); // [0]="..", [1]=a.txt, [2]=b.txt

            view.BeginNewFolderForTest(); // placeholder inserted at row 1: [0]="..", [1]=placeholder, [2]=a.txt, [3]=b.txt
            Assert.Equal(new HashSet<int> { 1 }, view.ListForTest.SelectedIndices); // precondition

            view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false); // add a.txt
            view.ListForTest.SelectFromClickForTest(3, ctrl: true, shift: false); // add b.txt
            Assert.Equal(new HashSet<int> { 1, 2, 3 }, view.ListForTest.SelectedIndices); // precondition: 3 raw rows

            var state = view.PreviewStateForTest;
            Assert.True(state.IsMulti);
            Assert.Equal("2 files selected", state.Name); // not "3 files selected"
            Assert.Equal("30 B", state.Size); // 10 + 20, the placeholder contributes nothing
        });
    }

    [Fact]
    public void OnSelect_MultiSelect_PlaceholderExclusionHoldsEvenWhenTheEntryIsNotADirectory()
    {
        // The ONLY placeholder the real UI ever creates (the new-folder row) is ALSO IsDir: true, so
        // the UI-driven test above cannot tell "excluded because IsPlaceholder" apart from "excluded
        // because IsDir" — a perturbation that deletes the explicit IsPlaceholder guard from
        // IsCountableFile passes that test unnoticed. This constructs a synthetic placeholder with
        // IsDir: false via SetEntriesForTest to remove that confound and isolate the guard.
        WithTempDir(dir =>
        {
            File.WriteAllBytes(Path.Combine(dir, "a.txt"), new byte[10]);
            File.WriteAllBytes(Path.Combine(dir, "b.txt"), new byte[20]);
            var view = MultiSelectView(dir); // [0]="..", [1]=a.txt, [2]=b.txt

            // A 999-byte, non-directory placeholder — if its exclusion regressed to relying on IsDir
            // alone, both the count ("3" instead of "2") and the sum (1029 bytes, "1 KB" not "30 B")
            // would visibly leak it in.
            var fakePlaceholder = new FileEntry(
                "fake.txt",
                Path.Combine(dir, "fake.txt"),
                IsDir: false,
                IsDrive: false,
                IsParent: false
            )
            {
                IsPlaceholder = true,
                Size = 999,
            };
            var originals = view.EntriesForTest;
            view.SetEntriesForTest([originals[0], fakePlaceholder, originals[1], originals[2]]);
            // [0]="..", [1]=fake placeholder (not a directory), [2]=a.txt, [3]=b.txt

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false); // the fake placeholder
            view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false); // add a.txt
            view.ListForTest.SelectFromClickForTest(3, ctrl: true, shift: false); // add b.txt

            var state = view.PreviewStateForTest;
            Assert.True(state.IsMulti);
            Assert.Equal("2 files selected", state.Name);
            Assert.Equal("30 B", state.Size);
        });
    }

    [Fact]
    public void OnSelect_MultiSelect_BackToOneFileAfterMulti_RestoresSinglePreviewStateIncludingImageCapability()
    {
        WithTempDir(dir =>
        {
            File.WriteAllBytes(Path.Combine(dir, "a.txt"), new byte[10]);
            File.WriteAllBytes(Path.Combine(dir, "b.txt"), new byte[20]);
            var view = MultiSelectView(dir); // [0]="..", [1]=a.txt, [2]=b.txt

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);
            view.ListForTest.SelectFromClickForTest(2, ctrl: true, shift: false);
            Assert.True(view.PreviewStateForTest.IsMulti); // precondition: multi entered

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false); // plain click: back to just a.txt

            var state = view.PreviewStateForTest;
            Assert.False(state.IsMulti);
            Assert.Equal("a.txt", state.Name);
            Assert.Equal("10 B", state.Size);
            Assert.True(state.IconVisible);
            Assert.False(state.ImageVisible);

            // The multi state must not leave a latch that blocks the image control from being shown
            // again — the single-entry path (UpdatePreview) is what SetPreviewImageForTest exercises.
            view.SetPreviewImageForTest([0, 0, 0, 255], 1, 1);
            Assert.True(view.PreviewStateForTest.ImageVisible);
        });
    }

    [Fact]
    public void OnSelect_SingleFileSelected_NeverEntersMultiPreviewState()
    {
        // The zero-break guarantee: a single selection (even in a multiSelect-capable view) must take
        // today's UpdatePreview path exactly, never the new multi branch.
        WithTempDir(dir =>
        {
            File.WriteAllBytes(Path.Combine(dir, "a.txt"), new byte[10]);
            var view = MultiSelectView(dir);

            view.ListForTest.SelectFromClickForTest(1, ctrl: false, shift: false);

            var state = view.PreviewStateForTest;
            Assert.False(state.IsMulti);
            Assert.Equal("a.txt", state.Name);
            Assert.Equal("10 B", state.Size);
            Assert.True(state.IconVisible);
            Assert.False(state.ImageVisible);
        });
    }
}
