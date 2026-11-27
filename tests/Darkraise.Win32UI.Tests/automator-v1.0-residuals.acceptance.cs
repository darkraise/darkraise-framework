using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.InteropServices;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Dialogs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Text;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

// Acceptance tests for automator-v1.0-residuals (framework half): A1-A9, A10 (helper half), A11-A13.
[Collection("ThemeManager")]
public sealed class AutomatorV10ResidualsAcceptance : IDisposable
{
    const string Us = "00000409";
    const string Polish = "00000415";

    readonly nint[] _alreadyLoaded = KeyboardLayouts();
    readonly List<nint> _loaded = [];

    public AutomatorV10ResidualsAcceptance() => ThemeManager.Initialize();

    public void Dispose()
    {
        foreach (var layout in _loaded.Where(layout => !_alreadyLoaded.Contains(layout)))
            UnloadKeyboardLayout(layout);
    }

    // ---- A1 ----------------------------------------------------------------------------------------------------

    static float SevenPerChar(string text) => text.Length * 7f;

    [Theory]
    [InlineData("a   bcdef", 3)]
    [InlineData("ab   cdefgh", 3)]
    [InlineData("abc    defghijkl", 4)]
    [InlineData("Quarterly invoice export", 8)]
    public void a1_CutEnd_KeepsAtLeastTheFloorBeforeTheEllipsis(string text, int keep)
    {
        for (var room = 0f; room <= text.Length * 7f + 7f; room += 3.5f)
        {
            var cut = TextFit.CutEnd(text, room, SevenPerChar, keep);

            if (cut == text)
                continue;
            Assert.EndsWith("…", cut);
            var prefix = cut[..^1];
            Assert.StartsWith(prefix, text);
            Assert.True(prefix.Length >= keep, $"room {room}: '{cut}' keeps {prefix.Length} of {keep}");
        }
    }

    [Fact]
    public void a1_CutEnd_NeverSplitsASurrogatePair()
    {
        const string text = "ab😀cdef😀gh";
        for (var keep = 0; keep <= 6; keep++)
        for (var room = 0f; room <= 100f; room += 3.5f)
        {
            var cut = TextFit.CutEnd(text, room, SevenPerChar, keep);

            for (var i = 0; i < cut.Length; i++)
            {
                if (char.IsHighSurrogate(cut[i]))
                    Assert.True(i + 1 < cut.Length && char.IsLowSurrogate(cut[i + 1]), $"keep {keep}, room {room}: '{cut}'");
                if (char.IsLowSurrogate(cut[i]))
                    Assert.True(i > 0 && char.IsHighSurrogate(cut[i - 1]), $"keep {keep}, room {room}: '{cut}'");
            }
        }
    }

    // ---- A2, A3 ------------------------------------------------------------------------------------------------

    sealed class DriveProbe(IReadOnlyList<string> names, Func<string, DriveFacts?> probe) : IDriveProbe
    {
        public IReadOnlyList<string> Names() => names;

        public DriveFacts? Probe(string name) => probe(name);
    }

    sealed class UiQueue
    {
        readonly BlockingCollection<Action> _actions = [];

        public void Post(Action action) => _actions.Add(action);

        public void RunUntil(Func<bool> done)
        {
            var deadline = DateTime.UtcNow.AddSeconds(15);
            while (!done())
            {
                Assert.True(DateTime.UtcNow < deadline, "the condition never held");
                if (_actions.TryTake(out var action, TimeSpan.FromMilliseconds(50)))
                    action();
            }
        }
    }

    [Fact]
    public void a2_RemovingADriveRowBeforeAMultiSelectedRow_ClearsTheSelection()
    {
        using var release = new ManualResetEventSlim();
        var probe = new DriveProbe(
            [@"C:\", @"E:\", @"F:\"],
            name =>
                name == @"E:\"
                    ? (release.Wait(60_000) ? new DriveFacts(false, null, null, null) : null)
                    : new DriveFacts(true, name[..2], 1, 1)
        );
        var queue = new UiQueue();
        var view = FileBrowserView.CreateForTest(probe, queue.Post);
        view.SeedForTest(currentDir: null, selectedIndex: -1, typedName: "");
        queue.RunUntil(() =>
            view.EntriesForTest.Count(entry => entry.IsDrive && !entry.Name.Contains("Checking", StringComparison.Ordinal)) == 2
        );
        var list = view.ListForTest;
        list.SelectionMode = ListSelectionMode.Multiple;
        list.SelectedIndex = 0;
        list.SelectedIndices.Add(2);
        Assert.Equal(@"F:\", view.EntriesForTest[2].FullPath);

        release.Set();
        queue.RunUntil(() => view.EntriesForTest.All(entry => entry.FullPath != @"E:\"));

        Assert.Empty(list.SelectedIndices);
        Assert.Equal(-1, list.SelectedIndex);
    }

    [Fact]
    public void a3_ThreeRefreshesWhileADrivesProbeHangs_StartOneProbe()
    {
        using var release = new ManualResetEventSlim();
        using var started = new ManualResetEventSlim();
        var starts = 0;
        var probe = new DriveProbe(
            ["Z:"],
            _ =>
            {
                Interlocked.Increment(ref starts);
                started.Set();
                return release.Wait(60_000) ? new DriveFacts(true, "Net", 1, 1) : null;
            }
        );
        var queue = new UiQueue();
        var view = FileBrowserView.CreateForTest(probe, queue.Post);
        try
        {
            view.SeedForTest(currentDir: null, selectedIndex: -1, typedName: "");
            Assert.True(started.Wait(10_000), "the probe never started");
            view.SeedForTest(currentDir: null, selectedIndex: -1, typedName: "");
            view.SeedForTest(currentDir: null, selectedIndex: -1, typedName: "");
            Thread.Sleep(500);

            Assert.Equal(1, Volatile.Read(ref starts));
        }
        finally
        {
            release.Set();
        }
        queue.RunUntil(() =>
            view.EntriesForTest.Any(entry => entry.IsDrive && entry.Name.Contains("Net", StringComparison.Ordinal))
        );
    }

    // ---- A4 ----------------------------------------------------------------------------------------------------

    [Fact]
    public void a4_DefaultFolderModeDirectory_HasOnlyTheQuickAccessParameter()
    {
        var methods = typeof(FileBrowserLogic)
            .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
            .Where(method => method.Name == "DefaultFolderModeDirectory")
            .ToList();

        var method = Assert.Single(methods);
        var parameter = Assert.Single(method.GetParameters());
        Assert.Equal("quickAccess", parameter.Name);
        Assert.DoesNotContain(method.GetParameters(), p => p.Name == "drives");

        Assert.Equal(
            @"C:\Docs",
            FileBrowserLogic.DefaultFolderModeDirectory([("Desktop", @"C:\Desk"), ("Documents", @"C:\Docs")])
        );
        Assert.Equal(@"C:\Desk", FileBrowserLogic.DefaultFolderModeDirectory([("Desktop", @"C:\Desk"), ("Music", @"C:\Mus")]));
        Assert.Null(FileBrowserLogic.DefaultFolderModeDirectory([]));
    }

    // ---- A5, A6 ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(0x56, true, false)] // Ctrl+V
    [InlineData(0x58, true, false)] // Ctrl+X
    [InlineData(0x08, true, false)] // Ctrl+Backspace
    [InlineData(0x2E, true, false)] // Ctrl+Delete
    [InlineData(0x2E, false, true)] // Shift+Delete
    [InlineData(0x0D, true, false)] // Ctrl+Enter
    [InlineData(0x08, false, false)] // Backspace
    [InlineData(0x2E, false, false)] // Delete
    [InlineData(0x0D, false, false)] // Enter
    public void a5_ReadOnlyCodeDisplay_RaisesEditRefusedOnceForAnEditChord(int key, bool ctrl, bool shift)
    {
        var display = new CodeDisplay
        {
            Code = "return;",
            ReadOnly = true,
            ClipboardGet = () => "pasted",
            ClipboardSet = _ => true,
        };
        var refused = 0;
        display.EditRefused += () => refused++;

        display.HandleKey(key, ctrl, shift);

        Assert.Equal(1, refused);
        Assert.Equal("return;", display.Code);
    }

    // ---- A9 ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(ThemeMode.Light)]
    [InlineData(ThemeMode.Dark)]
    public void a9_CodeDisplay_PaintedBackgroundIsSurfaceSunken(ThemeMode mode)
    {
        var before = ThemeManager.Mode;
        try
        {
            ThemeManager.SetMode(mode);

            Assert.Equal(ThemeManager.Current.SurfaceSunken, new CodeDisplay().GetPaintedBackground());
        }
        finally
        {
            ThemeManager.SetMode(before);
        }
    }

    // ---- A7, A8 ------------------------------------------------------------------------------------------------

    const string LongHeader = "a-very-long-flow-name-that-cannot-fit-in-its-tab-at-all-xxxxxxxx";

    static void Size(TabControl tabs, int width)
    {
        tabs.Measure(new Size(width, 200));
        tabs.ArrangeOverride(new Rectangle(0, 0, width, 200));
    }

    static RecordingDrawingContext Paint(TabControl tabs, int width)
    {
        var context = new RecordingDrawingContext();
        tabs.OnPaintContent(context, new Rectangle(0, 0, width, 200));
        return context;
    }

    [Fact]
    public void a7_ATabScrolledOutOfTheStrip_HidesItsHeaderControl_AndShowsItWhenScrolledBack()
    {
        var tabs = new TabControl { OverflowMode = TabOverflowMode.Scroll };
        var headers = new List<Label>();
        for (var i = 0; i < 12; i++)
            tabs.AddTab(
                new TabItem
                {
                    Header = $"flow-number-{i}",
                    Content = new Panel(),
                    HeaderTemplate = tab =>
                    {
                        var label = new Label { Text = tab.Header };
                        headers.Add(label);
                        return label;
                    },
                }
            );
        Size(tabs, 300);
        Paint(tabs, 300);

        Assert.Equal(12, headers.Count);
        Assert.True(headers[0].Visible);
        Assert.False(headers[11].Visible);

        tabs.ActiveTabIndex = 11;
        Size(tabs, 300);
        Paint(tabs, 300);

        Assert.True(headers[11].Visible);
        Assert.False(headers[0].Visible);

        tabs.ActiveTabIndex = 0;
        Size(tabs, 300);
        Paint(tabs, 300);

        Assert.True(headers[0].Visible);
        Assert.False(headers[11].Visible);
    }

    [Fact]
    public void a8_IsHeaderTrimmed_ReportsACutTabActivatedBeforeTheFirstPaint_AsThePaintDoes()
    {
        var tabs = new TabControl { OverflowMode = TabOverflowMode.Scroll };
        tabs.AddTab(
            new TabItem
            {
                Header = "short",
                IsClosable = true,
                Content = new Panel(),
            }
        );
        tabs.AddTab(
            new TabItem
            {
                Header = LongHeader,
                IsClosable = true,
                Content = new Panel(),
            }
        );
        Size(tabs, 400);
        tabs.ActiveTabIndex = 1;

        var before = (tabs.IsHeaderTrimmed(0), tabs.IsHeaderTrimmed(1));
        var painted = Paint(tabs, 400);
        var after = (tabs.IsHeaderTrimmed(0), tabs.IsHeaderTrimmed(1));

        Assert.Equal((false, true), before);
        Assert.Equal(before, after);
        Assert.Contains(painted.Texts, t => t.Text == "short");
        Assert.DoesNotContain(painted.Texts, t => t.Text == LongHeader);
        Assert.Contains(
            painted.Texts,
            t => t.Text.EndsWith('…') && LongHeader.StartsWith(t.Text[..^1], StringComparison.Ordinal)
        );
    }

    [Fact]
    public void a8_AStripWithNoSize_ReportsNoTabTrimmed()
    {
        var tabs = new TabControl();
        tabs.AddTab(
            new TabItem
            {
                Header = LongHeader,
                IsClosable = true,
                Content = new Panel(),
            }
        );
        tabs.AddTab(new TabItem { Header = LongHeader, Content = new Panel() });

        Assert.False(tabs.IsHeaderTrimmed(0));
        Assert.False(tabs.IsHeaderTrimmed(1));
    }

    // ---- A10 (helper half) -------------------------------------------------------------------------------------

    static readonly string[] Items = ["window", "local", "twenty-characters-xx"];

    [Theory]
    [InlineData(1.0f)]
    [InlineData(1.5f)]
    [InlineData(2.0f)]
    public void a10_FitWidth_PaintsTheLongestItemUntrimmed(float scale)
    {
        var width = ComboBox.FitWidth(Items);
        var window = new Window { Width = 800, Height = 600 };
        window.SetScalesForTest(scale, 1f);
        var box = new ComboBox { Width = width };
        box.Items.AddRange(Items);
        box.SelectedIndex = 2;
        window.Add(box);
        var height = box.Measure(new Size(2000, 100)).Height;
        box.ArrangeOverride(new Rectangle(0, 0, width, height));
        var context = new RecordingDrawingContext { PixelScale = scale };

        box.OnPaintContent(context, new Rectangle(1, 1, width - 2, height - 2));

        var text = Assert.Single(context.Texts, t => t.Text == "twenty-characters-xx");
        var needed = ThemeRenderer.MeasureText("twenty-characters-xx", ThemeManager.Current.FontSizeMd).Width;
        Assert.True(text.W >= needed, $"scale {scale}: the text slot is {text.W} wide, the text needs {needed}");
    }

    [Fact]
    public void a10_AnAutoWidthComboBox_StillMeasuresMinOf200AndAvailable()
    {
        var box = new ComboBox();
        box.Items.AddRange([new string('x', 80)]);

        Assert.Equal(200, box.Measure(new Size(1000, 100)).Width);
        Assert.Equal(120, box.Measure(new Size(120, 100)).Width);
    }

    // ---- A11 ---------------------------------------------------------------------------------------------------

    sealed class NestingPanel : Panel
    {
        public Control? FlipInsideTheFirstPass;
        public int Depth;
        public int MaxDepth;
        public int Passes;

        public override void PerformLayout()
        {
            Depth++;
            Passes++;
            MaxDepth = Math.Max(MaxDepth, Depth);
            try
            {
                if (FlipInsideTheFirstPass is { } child)
                {
                    FlipInsideTheFirstPass = null;
                    child.Visible = false;
                }
                Layout!.Arrange(Children, new Rectangle(0, 0, 300, 300), Padding);
            }
            finally
            {
                Depth--;
            }
        }
    }

    static (NestingPanel Host, Label First, Label Second) StackedHost()
    {
        var host = new NestingPanel { Layout = new StackLayout(Orientation.Vertical) };
        var first = new Label { Text = "first" };
        var second = new Label { Text = "second" };
        host.Add(first);
        host.Add(second);
        return (host, first, second);
    }

    [Fact]
    public void a11_FlippingVisibleInsideThePass_EndsWhereFlippingItBeforeDoes_AndNestsAtMostOnce()
    {
        var (before, beforeFirst, beforeSecond) = StackedHost();
        beforeFirst.Visible = false;
        before.PerformLayout();

        var (inside, insideFirst, insideSecond) = StackedHost();
        inside.FlipInsideTheFirstPass = insideFirst;
        inside.PerformLayout();

        Assert.False(insideFirst.Visible);
        Assert.True(insideSecond.Bounds.Width > 0);
        Assert.Equal(beforeSecond.Bounds, insideSecond.Bounds);
        Assert.True(inside.MaxDepth <= 2, $"nested {inside.MaxDepth - 1} times");
    }

    // ---- A12, A13 ----------------------------------------------------------------------------------------------

    nint LoadLayout(string id)
    {
        var layout = LoadKeyboardLayoutW(id, 0);
        Assert.NotEqual(0, layout);
        _loaded.Add(layout);
        return layout;
    }

    CodeDisplay Editor(string layoutId, List<string>? copied = null)
    {
        var handle = LoadLayout(layoutId);
        return new CodeDisplay
        {
            Code = "abc\ndef",
            ReadOnly = false,
            KeyboardLayout = () => handle,
            ClipboardGet = () => "",
            ClipboardSet = text =>
            {
                copied?.Add(text);
                return true;
            },
        };
    }

    [Theory]
    [InlineData(0x41, false)] // Ctrl+Alt+A
    [InlineData(0x5A, false)] // Ctrl+Alt+Z
    [InlineData(0x41, true)] // Ctrl+Alt+Shift+A
    public void a12_OnPolish_ACtrlAltLetterIsNotClaimed_AndRunsNoCommand(int key, bool shift)
    {
        var copied = new List<string>();
        var display = Editor(Polish, copied);
        display.TypeAtForTest(0, 3, 'x');
        Assert.Equal("abcx\ndef", display.Code);

        var claimed = display.HandleKey(key, ctrl: true, shift: shift, alt: true);

        Assert.False(claimed);
        Assert.Equal("abcx\ndef", display.Code);
        Assert.False(display.HasSelection);
        Assert.Empty(copied);
    }

    [Theory]
    [InlineData(Us)]
    [InlineData(Polish)]
    public void a13_CtrlShortcutsAndCtrlAltUp_StillRunTheirCommands(string layoutId)
    {
        var copied = new List<string>();
        var display = Editor(layoutId, copied);

        Assert.True(display.HandleKey(0x41, ctrl: true, shift: false)); // Ctrl+A
        Assert.True(display.HasSelection);

        Assert.True(display.HandleKey(0x43, ctrl: true, shift: false)); // Ctrl+C
        Assert.Equal(["abc\ndef"], copied);

        Assert.True(display.HandleKey(0x43, ctrl: true, shift: true)); // Ctrl+Shift+C
        Assert.Equal(2, copied.Count);

        display.HandleKey(0x28, ctrl: false, shift: false); // Down: caret to the second line, selection gone
        Assert.True(display.HandleKey(0x26, ctrl: true, shift: false, alt: true)); // Ctrl+Alt+Up: a caret above
        Assert.Equal(2, display.DebugCaretPositions().Count);
    }

    static nint[] KeyboardLayouts()
    {
        var count = GetKeyboardLayoutList(0, null);
        var layouts = new nint[count];
        return layouts[..GetKeyboardLayoutList(count, layouts)];
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern nint LoadKeyboardLayoutW(string id, uint flags);

    [DllImport("user32.dll")]
    static extern bool UnloadKeyboardLayout(nint layout);

    [DllImport("user32.dll")]
    static extern int GetKeyboardLayoutList(int count, nint[]? layouts);
}

// A6 reads the router's focus walk, which reads process-wide key state, so it shares that collection.
[Collection("LiveInputState")]
public sealed class AutomatorV10ResidualsAcceptanceFocus
{
    public AutomatorV10ResidualsAcceptanceFocus() => ThemeManager.Initialize();

    [Fact]
    public void a6_TabInAReadOnlyCodeDisplay_RaisesNoEditRefused_AndMovesFocus()
    {
        var window = new Window { Width = 800, Height = 600 };
        var router = new InputRouter(window);
        window.SetInputRouterForTest(router);
        var before = new Button { Text = "Before" };
        var display = new CodeDisplay
        {
            Code = "return;",
            ReadOnly = true,
            Width = 300,
            Height = 100,
        };
        var after = new Button { Text = "After" };
        var panel = new Panel();
        panel.Add(before);
        panel.Add(display);
        panel.Add(after);
        window.Add(panel);
        window.SimulateHandleCreatedForTest();
        var refused = 0;
        display.EditRefused += () => refused++;
        InputState.KeyDownOverrideForTest = _ => false;
        try
        {
            router.SetFocus(display, focusVisible: true);
            Assert.Same(display, router.FocusedControl);

            Assert.False(display.HandleKey(0x09, ctrl: false, shift: false));
            Assert.True(router.HandleTabKey(ctrl: false, shift: false));
        }
        finally
        {
            InputState.KeyDownOverrideForTest = null;
        }

        Assert.Equal(0, refused);
        Assert.Same(after, router.FocusedControl);
        Assert.Equal("return;", display.Code);
    }
}
