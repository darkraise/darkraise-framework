namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Acceptance tests for the modal-dialogs spec (UX-1, UX-4, UX-6, UX-7, UX-2), Win32UI half. Written from the
/// spec's acceptance statements alone; each test name starts with the statement it proves.
/// </summary>
[Collection("ThemeManager")]
public class ModalDialogsAcceptanceTests
{
    public ModalDialogsAcceptanceTests() => ThemeManager.Initialize();

    private const int Alt = 0x12;
    private const int F10 = 0x79;

    private sealed class Slot(int desiredWidth, int desiredHeight) : Control
    {
        public Rectangle Arranged { get; private set; }

        public override Size MeasureOverride(Size available) => new(desiredWidth, desiredHeight);

        public override void ArrangeOverride(Rectangle bounds) => Arranged = bounds;

        protected override string GetWindowClassName() => "AcceptanceSlot";
    }

    private sealed class BusyDialog : ModalDialog
    {
        public override bool IsBusy => true;
    }

    private sealed record Docked(Slot Top, Slot Left, Slot Right, Slot Fill)
    {
        public Rectangle[] Rects => [Top.Arranged, Left.Arranged, Right.Arranged, Fill.Arranged];
    }

    private static Docked AddDocked(ContainerControl host, DockLayout dock)
    {
        var docked = new Docked(new Slot(10, 40), new Slot(100, 10), new Slot(120, 10), new Slot(10, 10));
        dock.SetDockPosition(docked.Top, DockPosition.Top);
        dock.SetDockPosition(docked.Left, DockPosition.Left);
        dock.SetDockPosition(docked.Right, DockPosition.Right);
        dock.SetDockPosition(docked.Fill, DockPosition.Fill);
        host.Add(docked.Top);
        host.Add(docked.Left);
        host.Add(docked.Right);
        host.Add(docked.Fill);
        return docked;
    }

    private static (ContainerControl Host, Docked Docked) DockHost(int w = 800, int h = 600)
    {
        var dock = new DockLayout();
        var host = new ContainerControl
        {
            IsVisualNode = true,
            Width = w,
            Height = h,
            Layout = dock,
        };
        var docked = AddDocked(host, dock);
        host.PerformLayout();
        return (host, docked);
    }

    private static ModalDialog OpenDialogIn(ContainerControl host)
    {
        var dialog = new ModalDialog { IsVisualNode = true };
        host.Add(dialog);
        dialog.IsOpen = true;
        return dialog;
    }

    // ── A1 ──

    [Fact]
    public void a1_dialog_in_a_dock_container_fills_the_whole_bounds_and_survives_a_resize()
    {
        var (baselineHost, baseline) = DockHost();
        var baselineRects = baseline.Rects;
        Assert.Equal(new Rectangle(0, 0, 800, 40), baseline.Top.Arranged);
        Assert.NotEqual(Rectangle.Empty, baseline.Fill.Arranged);

        var (host, docked) = DockHost();
        var dialog = OpenDialogIn(host);
        host.PerformLayout();

        Assert.Equal(new Rectangle(0, 0, 800, 600), dialog.Bounds);
        Assert.Equal(baselineRects, docked.Rects);

        host.Width = 1000;
        host.Height = 700;
        host.PerformLayout();
        baselineHost.Width = 1000;
        baselineHost.Height = 700;
        baselineHost.PerformLayout();

        Assert.Equal(new Rectangle(0, 0, 1000, 700), dialog.Bounds);
        Assert.Equal(baseline.Rects, docked.Rects);
    }

    // ── A2 ──

    [Fact]
    public void a2_dialog_in_a_stack_container_fills_the_whole_bounds()
    {
        ContainerControl Build(out Slot first, out Slot second)
        {
            var host = new ContainerControl
            {
                IsVisualNode = true,
                Width = 800,
                Height = 600,
                Layout = new StackLayout(Orientation.Vertical, 4),
            };
            first = new Slot(100, 30);
            second = new Slot(100, 50);
            host.Add(first);
            host.Add(second);
            host.PerformLayout();
            return host;
        }

        Build(out var baseFirst, out var baseSecond);
        var host = Build(out var first, out var second);
        var dialog = OpenDialogIn(host);
        host.PerformLayout();

        Assert.Equal(new Rectangle(0, 0, 800, 600), dialog.Bounds);
        Assert.Equal(baseFirst.Arranged, first.Arranged);
        Assert.Equal(baseSecond.Arranged, second.Arranged);

        host.Width = 640;
        host.Height = 480;
        host.PerformLayout();
        Assert.Equal(new Rectangle(0, 0, 640, 480), dialog.Bounds);
    }

    [Fact]
    public void a2_dialog_in_a_bordered_padded_panel_fills_the_border_inset_bounds()
    {
        Panel Build(out Docked docked)
        {
            var dock = new DockLayout();
            var panel = new Panel
            {
                IsVisualNode = true,
                Width = 800,
                Height = 600,
                Layout = dock,
                ShowBorder = true,
                BorderThickness = new BorderThickness(3, 5, 7, 9),
                Padding = new Padding(11, 13, 17, 19),
            };
            docked = AddDocked(panel, dock);
            panel.PerformLayout();
            return panel;
        }

        Build(out var baseline);
        var panel = Build(out var docked);
        var dialog = new ModalDialog { IsVisualNode = true };
        panel.Add(dialog);
        dialog.IsOpen = true;
        panel.PerformLayout();

        Assert.Equal(new Rectangle(3, 5, 800 - 3 - 7, 600 - 5 - 9), dialog.Bounds);
        Assert.Equal(baseline.Rects, docked.Rects);

        panel.Width = 900;
        panel.Height = 650;
        panel.PerformLayout();
        Assert.Equal(new Rectangle(3, 5, 900 - 3 - 7, 650 - 5 - 9), dialog.Bounds);
    }

    [Fact]
    public void a2_drawer_in_a_dock_container_fills_the_whole_bounds()
    {
        var (baselineHost, baseline) = DockHost();
        var (host, docked) = DockHost();
        var drawer = new Drawer { IsVisualNode = true };
        host.Add(drawer);
        drawer.IsOpen = true;
        host.PerformLayout();

        Assert.Equal(new Rectangle(0, 0, 800, 600), drawer.Bounds);
        Assert.Equal(baseline.Rects, docked.Rects);

        host.Width = 900;
        host.Height = 700;
        host.PerformLayout();
        Assert.Equal(new Rectangle(0, 0, 900, 700), drawer.Bounds);
        Assert.NotNull(baselineHost);
    }

    [Fact]
    public void a2_toast_in_a_window_with_a_dock_layout_fills_the_whole_bounds()
    {
        var dock = new DockLayout();
        var window = new Window
        {
            IsVisualNode = true,
            Width = 800,
            Height = 600,
            Layout = dock,
        };
        var docked = AddDocked(window, dock);
        window.PerformLayout();
        var baseline = docked.Rects;

        var toast = Toast.Show(window, "hello", duration: TimeSpan.Zero);
        Assert.NotNull(toast);
        try
        {
            window.PerformLayout();

            Assert.Equal(new Rectangle(0, 0, 800, 600), toast!.Bounds);
            Assert.Equal(baseline, docked.Rects);
        }
        finally
        {
            toast!.Dismiss();
        }
    }

    // ── A3 ──

    [Fact]
    public void a3_measured_size_is_the_same_with_and_without_a_visible_overlay()
    {
        static ContainerControl Build(bool withDialog, bool panel)
        {
            ContainerControl host = panel
                ? new Panel
                {
                    IsVisualNode = true,
                    Layout = new StackLayout(Orientation.Vertical, 3),
                    Padding = new Padding(4),
                }
                : new ContainerControl { IsVisualNode = true, Layout = new StackLayout(Orientation.Vertical, 3) };
            host.Add(new Slot(120, 30));
            host.Add(new Slot(90, 45));
            if (withDialog)
                OpenDialogIn(host);
            return host;
        }

        foreach (var panel in new[] { false, true })
        {
            var available = new Size(800, 600);
            var without = Build(withDialog: false, panel).MeasureOverride(available);
            var withOverlay = Build(withDialog: true, panel).MeasureOverride(available);

            Assert.True(without.Width >= 120 && without.Height >= 75);
            Assert.Equal(without, withOverlay);
        }

        var dockWithout = DockHost().Host.MeasureOverride(new Size(800, 600));
        var (dockHost, _) = DockHost();
        OpenDialogIn(dockHost);
        Assert.Equal(dockWithout, dockHost.MeasureOverride(new Size(800, 600)));
    }

    // ── Menu bar fixtures ──

    private static (Window Window, Menu Menu, InputRouter Router) WireWindow()
    {
        var window = new Window { Width = 800, Height = 600 };
        window.OwnerWindow = window;
        var menu = new Menu { Width = 400, Height = 32 };
        foreach (var title in new[] { "File", "Edit" })
        {
            var top = new MenuItem { Text = title };
            top.Children.Add(new MenuItem { Text = "Item" });
            menu.Items.Add(top);
        }
        window.Add(menu);
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        return (window, menu, router);
    }

    private static ModalDialog OpenDialog(Window window, Control content)
    {
        var dialog = new ModalDialog { IsVisualNode = true, Content = content };
        window.Add(dialog);
        dialog.ArrangeOverride(new Rectangle(0, 0, 800, 600));
        dialog.IsOpen = true;
        return dialog;
    }

    private static void TapAlt(InputRouter router)
    {
        router.HandleSystemKeyDown(Alt, isRepeat: false, ctrlHeld: false);
        router.HandleSystemKeyUp(Alt);
    }

    private static void PressF10(InputRouter router) => router.HandleSystemKeyDown(F10, isRepeat: false, ctrlHeld: false);

    private static bool IsInside(Control? control, Control ancestor)
    {
        for (var c = control; c is not null; c = c.Parent)
        {
            if (ReferenceEquals(c, ancestor))
                return true;
        }
        return false;
    }

    // ── A4 ──

    [Fact]
    public void a4_alt_and_f10_do_not_enter_the_menu_bar_under_a_modal_dialog()
    {
        var (window, menu, router) = WireWindow();
        var button = new Button { Text = "In dialog" };
        var dialog = OpenDialog(window, button);
        Assert.True(window.HasModalOverlay);
        Assert.True(IsInside(router.FocusedControl, dialog));

        TapAlt(router);
        Assert.False(router.IsMenuBarActive);
        Assert.NotSame(menu, router.FocusedControl);
        Assert.True(IsInside(router.FocusedControl, dialog));

        PressF10(router);
        Assert.False(router.IsMenuBarActive);
        Assert.True(IsInside(router.FocusedControl, dialog));

        PressF10(router);
        TapAlt(router);
        TapAlt(router);
        Assert.False(router.IsMenuBarActive);
        Assert.True(IsInside(router.FocusedControl, dialog));
    }

    // ── A5 ──

    [Fact]
    public void a5_alt_and_f10_toggle_the_menu_bar_with_no_overlay_on_the_scope_stack()
    {
        var (_, menu, router) = WireWindow();

        TapAlt(router);
        Assert.True(router.IsMenuBarActive);
        Assert.Same(menu, router.FocusedControl);
        TapAlt(router);
        Assert.False(router.IsMenuBarActive);

        PressF10(router);
        Assert.True(router.IsMenuBarActive);
        PressF10(router);
        Assert.False(router.IsMenuBarActive);
    }

    [Fact]
    public void a5_alt_toggles_the_menu_bar_under_a_date_pickers_scope()
    {
        var (window, _, router) = WireWindow();
        var picker = new DatePicker();
        window.Add(picker);
        picker.OwnerWindow = window;
        picker.FieldForTest.OwnerWindow = window;
        picker.SimulatePopoverOpenForTest = true;
        Assert.True(picker.OnKeyDown(VirtualKeys.AltDown));
        Assert.True(picker.IsOpen);
        Assert.Same(picker.GridFocusProxyForTest, router.TopFocusScopeOwner);
        Assert.False(window.HasModalOverlay);

        TapAlt(router);
        Assert.True(router.IsMenuBarActive);
        TapAlt(router);
        Assert.False(router.IsMenuBarActive);

        PressF10(router);
        Assert.True(router.IsMenuBarActive);
    }

    [Fact]
    public void a5_alt_toggles_the_menu_bar_under_a_non_overlay_inline_editor_scope()
    {
        var (window, _, router) = WireWindow();
        var editorScope = new Panel { IsVisualNode = true };
        editorScope.Add(new TextBox());
        window.Add(editorScope);
        router.PushFocusScope(editorScope);
        Assert.False(window.HasModalOverlay);

        TapAlt(router);
        Assert.True(router.IsMenuBarActive);
        TapAlt(router);
        Assert.False(router.IsMenuBarActive);
    }

    // ── A7 (Win32UI half: the modal query and the menu bar through the close fade) ──

    [Fact]
    public void a7_modal_query_and_alt_stay_blocked_through_the_close_fade_and_release_after_it()
    {
        var (window, menu, router) = WireWindow();
        window.SetFrameSchedulerForTest(new FrameScheduler(window));
        var dialog = OpenDialog(window, new Button { Text = "In dialog" });
        ((IFrameTickable)dialog).OnFrameTick(10_000);
        Assert.True(window.HasModalOverlay);

        dialog.IsOpen = false;
        Assert.True(dialog.IsHitTestTransparent);
        ((IFrameTickable)dialog).OnFrameTick(30f);
        Assert.True(dialog.Visible);
        Assert.True(window.HasModalOverlay);
        TapAlt(router);
        PressF10(router);
        Assert.False(router.IsMenuBarActive);

        ((IFrameTickable)dialog).OnFrameTick(10_000);
        Assert.False(dialog.Visible);
        Assert.False(window.HasModalOverlay);
        TapAlt(router);
        Assert.True(router.IsMenuBarActive);
        Assert.Same(menu, router.FocusedControl);
    }

    // ── A11 ──

    [Fact]
    public void a11_alt_and_f10_do_not_enter_the_menu_bar_with_a_popover_scope_above_a_dialog_scope()
    {
        var (window, _, router) = WireWindow();
        var picker = new DatePicker();
        var dialog = OpenDialog(window, picker);
        picker.OwnerWindow = window;
        picker.FieldForTest.OwnerWindow = window;
        picker.SimulatePopoverOpenForTest = true;
        Assert.True(picker.OnKeyDown(VirtualKeys.AltDown));
        Assert.True(picker.IsOpen);
        Assert.Same(picker.GridFocusProxyForTest, router.TopFocusScopeOwner);
        Assert.NotSame(dialog, router.TopFocusScopeOwner);
        Assert.True(window.HasModalOverlay);

        TapAlt(router);
        Assert.False(router.IsMenuBarActive);
        PressF10(router);
        Assert.False(router.IsMenuBarActive);
        PressF10(router);
        TapAlt(router);
        Assert.False(router.IsMenuBarActive);
    }

    // ── A12 ──

    [Fact]
    public void a12_closing_the_top_of_two_dialogs_keeps_the_menu_bar_blocked_and_closing_the_last_releases_it()
    {
        var (window, _, router) = WireWindow();
        var lowerButton = new Button { Text = "Lower" };
        var lower = OpenDialog(window, lowerButton);
        var upper = OpenDialog(window, new Button { Text = "Upper" });
        Assert.True(IsInside(router.FocusedControl, upper));

        upper.IsOpen = false;

        Assert.True(window.HasModalOverlay);
        Assert.True(IsInside(router.FocusedControl, lower));
        TapAlt(router);
        PressF10(router);
        Assert.False(router.IsMenuBarActive);
        Assert.True(IsInside(router.FocusedControl, lower));

        lower.IsOpen = false;

        Assert.False(window.HasModalOverlay);
        TapAlt(router);
        Assert.True(router.IsMenuBarActive);
    }

    // ── A17 ──

    private static (ContainerControl Host, Panel TopBar, ModalDialog Dialog) TopBarHost(ModalDialog dialog)
    {
        var dock = new DockLayout();
        var host = new ContainerControl
        {
            IsVisualNode = true,
            Width = 800,
            Height = 600,
            Layout = dock,
        };
        var topBar = new Panel { IsVisualNode = true, Height = 40 };
        var body = new Panel { IsVisualNode = true };
        dock.SetDockPosition(topBar, DockPosition.Top);
        dock.SetDockPosition(body, DockPosition.Fill);
        host.Add(topBar);
        host.Add(body);
        dialog.IsVisualNode = true;
        host.Add(dialog);
        dialog.IsOpen = true;
        host.PerformLayout();
        return (host, topBar, dialog);
    }

    [Fact]
    public void a17_a_press_over_a_top_docked_sibling_hits_a_non_dismissible_dialog_and_leaves_it_open()
    {
        var (host, topBar, dialog) = TopBarHost(new ModalDialog { Dismissible = false });
        Assert.Equal(new Rectangle(0, 0, 800, 40), topBar.Bounds);

        var hit = HitTestEngine.HitTest(host, 400, 10);

        Assert.True(IsInside(hit, dialog));
        dialog.OnMouseDownForTest(400, 10);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void a17_a_press_over_a_top_docked_sibling_hits_a_busy_dialog_and_leaves_it_open()
    {
        var (host, _, dialog) = TopBarHost(new BusyDialog { Dismissible = true });

        var hit = HitTestEngine.HitTest(host, 400, 10);

        Assert.True(IsInside(hit, dialog));
        dialog.OnMouseDownForTest(400, 10);
        Assert.True(dialog.IsOpen);
    }

    [Fact]
    public void a17_control_a_dismissible_dialog_does_close_on_the_same_press()
    {
        var (host, _, dialog) = TopBarHost(new ModalDialog { Dismissible = true });

        Assert.True(IsInside(HitTestEngine.HitTest(host, 400, 10), dialog));
        dialog.OnMouseDownForTest(400, 10);
        Assert.False(dialog.IsOpen);
    }
}
