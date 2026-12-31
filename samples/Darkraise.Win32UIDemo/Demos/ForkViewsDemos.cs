namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Dialogs;
using Darkraise.Git.Conflicts;
using Darkraise.Git.Diff;
using Darkraise.Git.Log;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Core;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ForkViewsDemos
{
    private const string BodyCode = """
        var dialog = new WindowDialog
        {
            Title = "Create branch",
            HeaderStyle = DialogHeaderStyle.Body,
            HeaderImage = AppIcon.FromKind(IconKind.GitBranch),
            Subtitle = "Create a new branch from the selected commit.",
            Content = grid,                                  // a FormGrid, a span checkbox and a preview line
            Buttons = DialogButtons.OKCancel,
            ButtonOrder = DialogButtonOrder.CancelLast,
        };
        // Refused: say why in the footer and keep Enter from running it.
        dialog.FooterStatus = StatusLine.Create(IconKind.TriangleAlert, ThemeColor.Warning, "A branch named feature/login already exists");
        dialog.DefaultButtonEnabled = false;
        """;

    private const string PaletteCode = """
        var dialog = new WindowDialog
        {
            Title = "Quick Launch",                          // still names the window
            HeaderStyle = DialogHeaderStyle.None,
            ShowTitleBar = false,                            // no caption strip: the content starts at the top edge
            Buttons = null,                                  // Escape closes it
            Content = fieldOverResults,
        };
        await dialog.ShowAsync(owner);
        """;

    private const string FormGridCode = """
        var grid = new FormGrid();
        grid.AddHeading("Remote");
        grid.AddRow("Name", new TextBox { Text = "origin" });
        grid.AddDivider();
        grid.AddRow(longLabel, new TextBox());   // trimmed past FormGrid.LabelColumnCap, full text in a tooltip
        grid.AddSpan(new CheckBox { Text = "Fetch after adding" });
        """;

    private const string TimelineCode = """
        var strip = new TimelineStrip { Items = commitDates };   // oldest first; the newest is selected
        strip.SelectionChanged += (_, _) => Show(commitDates[strip.SelectedIndex]);
        """;

    private const string DiffNavigationCode = """
        previous.Click += () => { diff.GoToPreviousChange(); Refresh(); };
        next.Click += () => { diff.GoToNextChange(); Refresh(); };
        void Refresh() { previous.Enabled = diff.CanGoToPreviousChange; next.Enabled = diff.CanGoToNextChange; }
        """;

    private const string HooksCode = """
        display.LineBackground = line => tinted.Contains(line) ? ThemeTokens.SelectionFillFor(tokens.Success) : null;
        display.GutterMarkers = line => ticks.TryGetValue(line, out var on) ? (on ? GutterMarker.Ticked : GutterMarker.Unticked) : GutterMarker.None;
        display.GutterMarkerClicked += line => { ticks[line] = !ticks[line]; display.Invalidate(); };
        display.ScrollChanged += () => mirror.VerticalScrollOffset = display.VerticalScrollOffset;
        """;

    private const string MergePanesCode = """
        var panes = new MergePanes
        {
            Height = 900,
            Document = document,
            OursCaption = "main",
            TheirsCaption = "feature/login",
            OursDetail = "a1b2c3d Tighten the order limits",
        };
        panes.Choose(0, ConflictChoice.Theirs);    // what ticking theirs on conflict 0 does
        """;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Dialog anatomy",
            IconKind.AppWindow,
            () =>
                Page(
                    "Dialog anatomy",
                    "A dialog with its header in the body: app image, title and subtitle, label-aligned rows, and a "
                        + "footer that says why the action cannot run.",
                    new DialogAnatomyPage()
                )
        );
        yield return new Entry(
            "FormGrid",
            IconKind.LayoutList,
            () =>
                Page(
                    "FormGrid",
                    "Label-aligned rows whose label column fits the longest label up to a cap, trimming longer ones.",
                    Section("Two widths", FormGridCode, SampleGrid(560), SampleGrid(340))
                )
        );
        yield return new Entry(
            "TimelineStrip",
            IconKind.History,
            () =>
                Page(
                    "TimelineStrip",
                    "A strip of commit dates on a time axis; click or use the arrow keys to pick one.",
                    Section("Item counts", TimelineCode, TimelineSamples())
                )
        );
        yield return new Entry(
            "DiffView navigation",
            IconKind.Diff,
            () =>
                Page(
                    "DiffView navigation",
                    "Previous and next change buttons that scroll the diff to each run of changed lines.",
                    DiffNavigation()
                )
        );
        yield return new Entry(
            "CodeDisplay hooks",
            IconKind.Code,
            () =>
                Page(
                    "CodeDisplay hooks",
                    "Line tints, gutter tick boxes and scroll offsets a host can read and set.",
                    CodeHooks()
                )
        );
        yield return new Entry(
            "MergePanes",
            IconKind.GitMerge,
            () =>
                Page(
                    "MergePanes",
                    "Theirs and ours side by side over an editable result, with a tick per side of each conflict.",
                    new MergePanesPage()
                )
        );
    }

    // ── Dialog anatomy ─────────────────────────────────────────────────────

    private static Control BranchForm()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        var grid = new FormGrid();
        grid.AddRow("Branch name", new TextBox { Text = "feature/login" });
        grid.AddRow("Start point", new Label { Text = "a1b2c3d Tighten the order limits", Wrap = false });
        grid.AddSpan(new CheckBox { Text = "Check out after create", IsChecked = true });
        stack.Add(grid);
        stack.Add(
            new Label
            {
                Text = "git branch feature/login a1b2c3d",
                Mono = true,
                TextColor = ThemeColor.Muted,
                Wrap = false,
            }
        );
        return stack;
    }

    private static WindowDialog BodyDialog(bool refused)
    {
        var dialog = new WindowDialog
        {
            Title = "Create branch",
            HeaderStyle = DialogHeaderStyle.Body,
            HeaderImage = AppIcon.FromKind(IconKind.GitBranch),
            Subtitle = "Create a new branch from the selected commit.",
            Content = BranchForm(),
            Buttons = DialogButtons.OKCancel,
            ConfirmText = "Create",
            Size = DialogSize.Large,
            ButtonOrder = DialogButtonOrder.CancelLast,
        };
        if (refused)
        {
            dialog.FooterStatus = StatusLine.Create(
                IconKind.TriangleAlert,
                ThemeColor.Warning,
                "A branch named feature/login already exists"
            );
            dialog.DefaultButtonEnabled = false;
        }
        return dialog;
    }

    private static WindowDialog NoneDialog() =>
        new()
        {
            Title = "Blame",
            HeaderStyle = DialogHeaderStyle.None,
            Message = "A dialog with no header row: the content starts at the top.",
            Buttons = DialogButtons.OK,
        };

    // A field that opens focused, over its results, with the caption strip or without it.
    private static WindowDialog PaletteDialog(bool showTitleBar)
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        stack.Add(new TextBox { Placeholder = "Type a command or a branch", PlaceholderWhileFocused = true });
        foreach (var command in new[] { "Fetch", "Pull", "Create branch", "Stash changes" })
            stack.Add(new Label { Text = command, Wrap = false });
        return new WindowDialog
        {
            Title = "Quick Launch",
            HeaderStyle = DialogHeaderStyle.None,
            ShowTitleBar = showTitleBar,
            Buttons = null,
            Content = stack,
        };
    }

    private static WindowDialog CancelLastDialog(DialogButtons buttons) =>
        new()
        {
            Title = buttons == DialogButtons.OKCancel ? "Fetch" : "Save changes",
            Message =
                buttons == DialogButtons.OKCancel
                    ? "The affirmative button comes first and Cancel last."
                    : "Yes, then No, then Cancel at the end.",
            Buttons = buttons,
            ButtonOrder = DialogButtonOrder.CancelLast,
        };

    private static Task Hop()
    {
        var done = new TaskCompletionSource();
        MessageLoop.BeginInvoke(done.SetResult);
        return done.Task;
    }

    // Each state opens its dialogs beside the demo, copies their pixels onto the page and closes them: a capture
    // takes only the main window's client area, so the page carries the picture.
    private sealed class DialogAnatomyPage : LPC.StackPanel, ICaptureStates
    {
        private readonly LPC.StackPanel _shots = new() { Gap = LPC.StackGap.Md };

        public DialogAnatomyPage()
        {
            Gap = LPC.StackGap.Md;
            Add(Section("Open a dialog", BodyCode, Openers()));
            Add(
                Section(
                    "Without a caption strip (ShowTitleBar)",
                    PaletteCode,
                    Row(
                        Opener("No title bar", () => PaletteDialog(showTitleBar: false)),
                        Opener("The same with it", () => PaletteDialog(showTitleBar: true))
                    )
                )
            );
            Add(_shots);
        }

        private static Control Openers()
        {
            var spacing = ThemeManager.Current.SpacingSm;
            var buttons = new LPC.WrapPanel { HSpacing = spacing, VSpacing = spacing };
            buttons.Add(Opener("Body header", () => BodyDialog(refused: false)));
            buttons.Add(Opener("Refused", () => BodyDialog(refused: true)));
            buttons.Add(Opener("No header", NoneDialog));
            buttons.Add(Opener("Cancel last: OK and Cancel", () => CancelLastDialog(DialogButtons.OKCancel)));
            buttons.Add(Opener("Cancel last: Yes, No and Cancel", () => CancelLastDialog(DialogButtons.YesNoCancel)));
            return buttons;
        }

        private static Button Opener(string text, Func<WindowDialog> build)
        {
            var button = new Button { Text = text };
            button.Click += () =>
            {
                if (Window.MainWindow is { } main)
                    _ = build().ShowAsync(main);
            };
            return button;
        }

        public IReadOnlyList<string> States { get; } = ["body", "refused", "none", "cancel-last", "no-title-bar"];

        public async Task EnterAsync(string state)
        {
            ClearShots();
            WindowDialog[] dialogs = state switch
            {
                "body" => [BodyDialog(refused: false)],
                "refused" => [BodyDialog(refused: true)],
                "none" => [NoneDialog()],
                "no-title-bar" => [PaletteDialog(showTitleBar: false), PaletteDialog(showTitleBar: true)],
                _ => [CancelLastDialog(DialogButtons.OKCancel), CancelLastDialog(DialogButtons.YesNoCancel)],
            };
            foreach (var dialog in dialogs)
                _shots.Add(await SnapshotAsync(dialog));
        }

        public Task LeaveAsync()
        {
            ClearShots();
            return Task.CompletedTask;
        }

        private void ClearShots()
        {
            foreach (var shot in _shots.Children.ToList())
            {
                _shots.Remove(shot);
                shot.Dispose();
            }
        }

        private static async Task<Control> SnapshotAsync(WindowDialog dialog)
        {
            if (Window.MainWindow is not { } main)
                return new Label { Text = "No main window" };
            dialog.IsModal = false;
            dialog.Show(main);
            await Hop();
            await Hop();
            await Task.Delay(300);
            var pixels = dialog.CaptureClient(out int width, out int height);
            dialog.Close();
            if (pixels is null)
                return new Label { Text = "The dialog could not be captured" };
            var image = new ImageView
            {
                Height = height,
                SizeMode = ImageSizeMode.Fit,
                ShowCheckerboard = false,
            };
            image.SetImage(pixels, width, height);
            return image;
        }
    }

    // ── FormGrid ───────────────────────────────────────────────────────────

    private static Control SampleGrid(int width)
    {
        var grid = new FormGrid { Width = width };
        grid.AddHeading("Remote");
        grid.AddRow("Name", new TextBox { Text = "origin" });
        grid.AddRow("URL", new TextBox { Text = "https://example.com/shop.git" });
        grid.AddDivider();
        grid.AddRow(
            "Credential helper to ask for this remote's user name and password when fetching or pushing",
            new TextBox { Text = "manager" }
        );
        grid.AddSpan(new CheckBox { Text = "Fetch after adding", IsChecked = true });
        return grid;
    }

    // ── TimelineStrip ──────────────────────────────────────────────────────

    private static Control TimelineSamples()
    {
        var start = new DateTimeOffset(2024, 11, 3, 9, 0, 0, TimeSpan.Zero);
        var spread = Enumerable.Range(0, 40).Select(i => start.AddDays(i * 18 + i % 3)).ToList();
        var day = Enumerable.Range(0, 4).Select(i => start.AddHours(i * 2)).ToList();
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        foreach (
            var (caption, items) in new (string, IReadOnlyList<DateTimeOffset>)[]
            {
                ("No items", []),
                ("One item", [start]),
                ("40 items over two years", spread),
                ("Four items on one day", day),
            }
        )
        {
            var status = new Label { TextColor = ThemeColor.Muted, Wrap = false };
            var strip = new TimelineStrip { Items = items };
            void Report() =>
                status.Text =
                    strip.SelectedIndex < 0
                        ? $"{caption}: nothing selected"
                        : $"{caption}: {items[strip.SelectedIndex]:d MMM yyyy HH:mm} selected";
            strip.SelectionChanged += (_, _) => Report();
            Report();
            stack.Add(status);
            stack.Add(strip);
        }
        return stack;
    }

    // ── DiffView navigation ────────────────────────────────────────────────

    private static DiffLine Context(int oldLine, int newLine, string text) => new(DiffLineKind.Context, oldLine, newLine, text);

    private static DiffLine Deleted(int oldLine, string text) => new(DiffLineKind.Deleted, oldLine, null, text);

    private static DiffLine Added(int newLine, string text) => new(DiffLineKind.Added, null, newLine, text);

    private static FileDiff TwoHunks() =>
        new(
            "config/shop.ini",
            "config/shop.ini",
            ChangeKind.Modified,
            false,
            "100644",
            "100644",
            null,
            [
                new DiffHunk(
                    1,
                    4,
                    1,
                    4,
                    "@@ -1,4 +1,4 @@",
                    [
                        Context(1, 1, "[orders]"),
                        Deleted(2, "max_items = 20"),
                        Added(2, "max_items = 50"),
                        Context(3, 3, "currency = EUR"),
                        Context(4, 4, ""),
                    ]
                ),
                new DiffHunk(
                    30,
                    3,
                    30,
                    4,
                    "@@ -30,3 +30,4 @@ [shipping]",
                    [
                        Context(30, 30, "carrier = ups"),
                        Added(31, "express = true"),
                        Context(31, 32, "timeout = 30"),
                        Context(32, 33, ""),
                    ]
                ),
            ],
            false
        );

    private static Control DiffNavigation()
    {
        var diff = new DiffView { Height = 240, Diff = TwoHunks() };
        var previous = new Button { Text = "Previous change", Icon = IconKind.ChevronUp };
        var next = new Button { Text = "Next change", Icon = IconKind.ChevronDown };
        var status = new Label { TextColor = ThemeColor.Muted, Wrap = false };
        void Refresh()
        {
            previous.Enabled = diff.CanGoToPreviousChange;
            next.Enabled = diff.CanGoToNextChange;
            status.Text =
                $"Previous {(diff.CanGoToPreviousChange ? "available" : "unavailable")}, "
                + $"next {(diff.CanGoToNextChange ? "available" : "unavailable")}";
        }
        previous.Click += () =>
        {
            diff.GoToPreviousChange();
            Refresh();
        };
        next.Click += () =>
        {
            diff.GoToNextChange();
            Refresh();
        };
        Refresh();
        return Section("Two hunks", DiffNavigationCode, WrapRow(previous, next, status), diff);
    }

    // ── CodeDisplay hooks ──────────────────────────────────────────────────

    private const string HooksSample = """
        [orders]
        currency = EUR
        max_items = 50
        max_notes = 5

        [shipping]
        carrier = fedex
        express = true
        timeout = 30

        [payments]
        provider = stripe
        retries = 3
        capture = manual

        [notifications]
        email = on
        sms = off
        push = on
        """;

    private static Control CodeHooks()
    {
        var tokens = ThemeManager.Current;
        var ticks = new Dictionary<int, bool>
        {
            [6] = false,
            [7] = true,
            [11] = false,
        };
        var display = new CodeDisplay
        {
            Width = 280,
            Height = 200,
            Language = CodeLanguage.PlainText,
            Code = HooksSample,
        };
        display.LineBackground = line =>
            ticks.TryGetValue(line, out var on)
                ? ThemeTokens.SelectionFillFor(on ? ThemeManager.Current.Success : ThemeManager.Current.Warning)
                : null;
        display.GutterMarkers = line =>
            ticks.TryGetValue(line, out var on) ? (on ? GutterMarker.Ticked : GutterMarker.Unticked) : GutterMarker.None;
        display.GutterMarkerClicked += line =>
        {
            ticks[line] = !ticks[line];
            display.Invalidate();
        };

        var mirror = new CodeDisplay
        {
            Width = 280,
            Height = 200,
            Language = CodeLanguage.PlainText,
            Code = HooksSample,
        };
        var offsets = new Label { TextColor = ThemeColor.Muted, Wrap = false };
        bool syncing = false;
        void Follow(CodeDisplay from, CodeDisplay to)
        {
            offsets.Text = $"Top offset {from.VerticalScrollOffset} px";
            if (syncing)
                return;
            syncing = true;
            to.VerticalScrollOffset = from.VerticalScrollOffset;
            to.HorizontalScrollOffset = from.HorizontalScrollOffset;
            syncing = false;
        }
        display.ScrollChanged += () => Follow(display, mirror);
        mirror.ScrollChanged += () => Follow(mirror, display);
        display.VerticalScrollOffset = 2 * Math.Max(1, tokens.Cell);
        offsets.Text = $"Top offset {display.VerticalScrollOffset} px";
        return Section("Tints, ticks and a display kept in step", HooksCode, Row(display, mirror), offsets);
    }

    // ── MergePanes ─────────────────────────────────────────────────────────

    private static ConflictRegion Common(params string[] lines) => new(ConflictRegionKind.Common, lines, lines, lines);

    private static ConflictRegion Conflict(string[] ours, string[] @base, string[] theirs) =>
        new(ConflictRegionKind.Conflict, ours, @base, theirs);

    private static ConflictDocument ThreeConflicts() =>
        new(
            "config/shop.ini",
            [
                Common("[orders]", "currency = EUR"),
                Conflict(["max_items = 50"], ["max_items = 20"], ["max_items = 25", "max_notes = 5"]),
                Common("", "[shipping]"),
                Conflict(["carrier = dhl", "express = true"], ["carrier = ups"], ["carrier = fedex"]),
                Common("timeout = 30", "", "[payments]"),
                Conflict(["provider = stripe"], ["provider = paypal"], ["provider = adyen", "retries = 3"]),
                Common("capture = manual"),
            ],
            "\n"
        );

    private sealed class MergePanesPage : LPC.StackPanel, ICaptureStates
    {
        private readonly MergePanes _panes = new()
        {
            Height = 900,
            Document = ThreeConflicts(),
            Language = CodeLanguage.PlainText,
            OursCaption = "main",
            TheirsCaption = "feature/login",
            OursDetail = "a1b2c3d Tighten the order limits",
            TheirsDetail = "e4f5a6b Add the login flow",
        };

        public MergePanesPage()
        {
            Gap = LPC.StackGap.Md;
            Add(Section("Three conflicts", MergePanesCode, _panes));
        }

        public IReadOnlyList<string> States { get; } = ["unresolved", "one-side", "resolved"];

        public Task EnterAsync(string state)
        {
            for (var c = 0; c < _panes.ConflictCount; c++)
                _panes.ClearChoice(c);
            if (state is "one-side" or "resolved")
                _panes.Choose(0, ConflictChoice.Theirs);
            if (state == "resolved")
            {
                _panes.Choose(1, ConflictChoice.Ours);
                _panes.Choose(2, ConflictChoice.Theirs);
            }
            _panes.CurrentConflict = 0;
            return Task.CompletedTask;
        }
    }
}
