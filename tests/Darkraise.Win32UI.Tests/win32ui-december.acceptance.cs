using System.Globalization;
using System.Text.Json;
using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Graphics.Direct2D;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Win32UI.Tests;

[Collection("ThemeManager")]
public sealed class Win32UIDecemberAcceptanceTests : IDisposable
{
    public void Dispose() => ThemeManager.Initialize();

    [Theory]
    [InlineData(ThemeMode.Dark, AppTheme.Light, ThemeMode.Light)]
    [InlineData(ThemeMode.Light, AppTheme.Dark, ThemeMode.Dark)]
    [InlineData(ThemeMode.System, AppTheme.Light, ThemeMode.Light)]
    [InlineData(ThemeMode.System, AppTheme.Dark, ThemeMode.Dark)]
    public void a3_explicit_theme_survives_capture_and_reapplication(ThemeMode previous, AppTheme theme, ThemeMode expected)
    {
        ThemeManager.Apply(new ThemeState { Mode = previous }, notify: false);
        int notifications = 0;
        void OnChanged() => notifications++;
        ThemeManager.TokensChanged += OnChanged;
        try
        {
            ThemeManager.Initialize(theme);
            var saved = ThemeManager.CaptureState();
            Assert.Equal(expected, saved.Mode);
            ThemeManager.Apply(new ThemeState { Mode = previous }, notify: false);
            ThemeManager.Apply(saved, notify: false);
            Assert.Equal(expected, ThemeManager.Mode);
            Assert.Equal(theme, ThemeManager.Theme);
            Assert.Equal(0, notifications);
        }
        finally
        {
            ThemeManager.TokensChanged -= OnChanged;
        }
    }

    [Fact]
    public void a3_saved_system_wins_over_opposing_configuration_without_startup_notification()
    {
        WithSettingsPath(path =>
        {
            var configuration = new ApplicationConfiguration
            {
                Theme = ThemeManager.DetectSystemTheme() == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark,
            };
            var options = new SettingsOptions { FilePath = path };
            var store = new SettingsStore(options);
            var section = store.Section<ThemeState>("theme");
            var explicitMode = configuration.Theme == AppTheme.Dark ? ThemeMode.Dark : ThemeMode.Light;
            int notifications = 0;
            void OnChanged() => notifications++;
            ThemeManager.TokensChanged += OnChanged;
            try
            {
                ThemeBootstrap.InitializeFromConfiguration(configuration);
                Assert.Equal(explicitMode, ThemeManager.CaptureState().Mode);

                ThemeBootstrap.ApplyStartupTheme(store, section, configuration);
                Assert.Equal(explicitMode, ThemeManager.CaptureState().Mode);

                section.Settings.Mode = ThemeMode.System;
                section.Save();
                var reopened = new SettingsStore(options);
                ThemeBootstrap.ApplyStartupTheme(reopened, reopened.Section<ThemeState>("theme"), configuration);
                Assert.Equal(ThemeMode.System, ThemeManager.CaptureState().Mode);
                Assert.Equal(ThemeManager.DetectSystemTheme(), ThemeManager.Theme);
                Assert.Equal(0, notifications);
            }
            finally
            {
                ThemeManager.TokensChanged -= OnChanged;
            }
        });
    }

    [Theory]
    [InlineData(ThemePreset.Default, "Default", 0f)]
    [InlineData(ThemePreset.Flat, "Flat", 2f)]
    public void a4_presets_keep_their_typography_surface_roles_and_settings_shape(
        ThemePreset preset,
        string persistedPreset,
        float sizeIncrease
    )
    {
        ThemeManager.Initialize(AppTheme.Light);
        ThemeManager.Initialize(preset: preset);
        Assert.Equal(ThemeMode.Dark, ThemeManager.CaptureState().Mode);
        Assert.Equal(ThemePreset.Default, new ApplicationConfiguration().Preset);
        Assert.Equal(AppTheme.Dark, new ApplicationConfiguration().Theme);
        Assert.Equal(preset, ThemeManager.Preset);

        var tokens = ThemeManager.Current;
        Assert.Equal(
            new[] { 11f, 12f, 13f, 14f, 16f, 20f, 28f }.Select(size => size + sizeIncrease),
            [
                tokens.FontSizeCaption,
                tokens.FontSizeSmall,
                tokens.FontSizeBody,
                tokens.FontSizeEmphasis,
                tokens.FontSizeTitle,
                tokens.FontSizeHeading,
                tokens.FontSizeDisplay,
            ]
        );
        Assert.Equal((400, 600), (tokens.FontWeightNormal, tokens.FontWeightBold));
        Assert.Equal("default", ThemeManager.Style.Name);
        Assert.Equal(new Color(0x0E, 0x0F, 0x11), tokens.SurfaceSunken);
        Assert.Equal(new Color(0x14, 0x15, 0x18), tokens.SurfaceBase);
        Assert.Equal(new Color(0x10, 0x11, 0x14), tokens.SurfaceSidebar);
        Assert.Equal(new Color(0x17, 0x18, 0x1C), tokens.SurfaceHeader);
        Assert.Equal(new Color(0x1B, 0x1D, 0x21), tokens.SurfaceRaised);
        Assert.Equal(new Color(0x21, 0x24, 0x29), tokens.SurfaceOverlay);

        WithSettingsPath(path =>
        {
            var options = new SettingsOptions { FilePath = path };
            var section = new SettingsStore(options).Section<ThemeState>("theme");
            ThemeBootstrap.CaptureInto(section);
            section.Save();
            using var json = JsonDocument.Parse(File.ReadAllText(path));
            var theme = json.RootElement.GetProperty("theme");
            Assert.Equal("Dark", theme.GetProperty("mode").GetString());
            Assert.Equal(persistedPreset, theme.GetProperty("preset").GetString());
            Assert.Equal("Neutral", theme.GetProperty("surface").GetString());
            Assert.Equal(
                new[]
                {
                    "accent",
                    "accentTitleBar",
                    "backgroundStyle",
                    "controlBorderContrast", // EP-13: the input outlines' contrast, Standard unless set
                    "density",
                    "disabledPrimaryLook", // EP-12: the disabled Primary button's look, Dimmed unless set
                    "fontFamily",
                    "mode",
                    "preset",
                    "radius",
                    "selectionTint", // EP-10: the selection fill's hue, Accent unless set
                    "surface",
                    "windowBorderIntensity",
                },
                theme.EnumerateObject().Select(property => property.Name).Order(StringComparer.Ordinal)
            );
            var reopened = new SettingsStore(options).Section<ThemeState>("theme");
            Assert.Equal((ThemeMode.Dark, preset), (reopened.Settings.Mode, reopened.Settings.Preset));
        });
    }

    public static IEnumerable<TheoryDataRow<SurfacePalette, AppTheme, ThemePreset>> PlaceholderThemes()
    {
        SurfacePalette[] builtIns =
        [
            SurfacePalette.Neutral,
            SurfacePalette.Slate,
            SurfacePalette.Stone,
            SurfacePalette.Sand,
            SurfacePalette.Olive,
            SurfacePalette.Mauve,
            SurfacePalette.Ocean,
            SurfacePalette.Zinc,
            SurfacePalette.Gray,
            SurfacePalette.Iron,
            SurfacePalette.Graphite,
            SurfacePalette.Sepia,
        ];
        foreach (var palette in builtIns)
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        foreach (var preset in new[] { ThemePreset.Default, ThemePreset.Flat })
            yield return new TheoryDataRow<SurfacePalette, AppTheme, ThemePreset>(palette, theme, preset);
    }

    [Theory]
    [MemberData(nameof(PlaceholderThemes))]
    public void a5_painted_standard_hint_clears_contrast_against_the_painted_fill(
        SurfacePalette palette,
        AppTheme theme,
        ThemePreset preset
    )
    {
        ThemeManager.Initialize(theme, surface: palette, preset: preset);
        const string hint = "Find an item";
        using var field = new TextBox { Placeholder = hint };
        field.LayOutForHostTest(240, 40);
        using var drawing = new RecordingDrawingContext();
        field.RenderForHostTest(drawing, 240, 40);
        var renderedHint = Assert.Single(drawing.Texts, command => command.Text == hint);
        // Chrome can paint the whole border before filling the inner field. The last
        // covering draw before the hint determines the background beneath the glyphs.
        var fill = drawing.Rects.Last(command =>
            command.Op.StartsWith("Fill", StringComparison.Ordinal)
            && command.Sequence < renderedHint.Sequence
            && command.X <= 120
            && command.X + command.W > 120
            && command.Y <= 20
            && command.Y + command.H > 20
        );
        Assert.Equal(255, renderedHint.Color.A);
        Assert.Equal(255, fill.Color.A);
        double contrast = Contrast(renderedHint.Color, fill.Color);
        Assert.True(contrast >= 4.5, $"{palette}/{theme}/{preset}: contrast {contrast:F3}:1");
    }

    [Fact]
    public void a6_standard_placeholder_tracks_focus_contents_clear_and_validation()
    {
        const string hint = "Account reference";
        ThemeManager.Initialize();
        using var window = new Window { Width = 420, Height = 230 };
        using var field = new TextBox
        {
            Placeholder = hint,
            ShowClearButton = true,
            Width = 240,
            Height = 40,
        };
        window.Add(field);
        window.AttachInputForHostTest();
        var changed = new List<string>();
        field.TextChanged += changed.Add;

        Assert.True(PaintsText(field, hint));
        field.Focus();
        Assert.Same(field, window.FocusedControl);
        Assert.False(PaintsText(field, hint));
        field.TypeTextForHostTest("abc");
        Assert.Equal("abc", field.Text);
        Assert.False(PaintsText(field, hint));

        field.TypeTextForHostTest("ab");
        field.HasError = true;
        Assert.True(field.HasError);
        Assert.Equal("ab", field.Text);
        Assert.False(PaintsText(field, hint));

        field.TypeTextForHostTest("");
        Assert.Empty(field.Text);
        Assert.False(PaintsText(field, hint));
        window.SetFocus(null);
        Assert.Null(window.FocusedControl);
        Assert.True(PaintsText(field, hint));
        Assert.True(field.HasError);
        Assert.Equal(new[] { "abc", "ab", "" }, changed);
    }

    [Fact]
    public void a6_palette_search_keeps_the_empty_hint_visible_while_focused()
    {
        ThemeManager.Initialize();
        using var window = new Window { Width = 840, Height = 640 };
        window.AttachInputForHostTest();
        using var palette = new CommandPalette();
        palette.Sources.Add(new TestCommandSource());
        palette.Open(window);
        var search = Assert.IsType<TextBox>(window.FocusedControl);
        Assert.True(PaintsText(search, "Find a command"));
        search.TypeTextForHostTest("launch");
        Assert.False(PaintsText(search, "Find a command"));
        search.TypeTextForHostTest("");
        Assert.Same(search, window.FocusedControl);
        Assert.True(PaintsText(search, "Find a command"));
    }

    [Fact]
    public void a7_four_warmed_price_sorts_stay_within_key_and_allocation_budgets()
    {
        const int count = 100_000;
        var rows = Enumerable
            .Range(0, count)
            .Select(index => new GridRow(
                (count - index).ToString("D6", CultureInfo.InvariantCulture),
                ((index * 7919L) % count) / 10.0
            ))
            .ToArray();
        int reads = 0;
        using var grid = new DataGrid();
        var price = DataGridColumn.Number<GridRow>(
            "Price",
            row =>
            {
                reads++;
                return row.Price;
            },
            (_, _) => { }
        );
        var name = DataGridColumn.Text<GridRow>("Name", row => row.Name, (_, _) => { });
        grid.Columns.AddRange([name, price]);
        grid.ItemsSource = rows;

        // Warm both call paths before measuring managed allocations.
        grid.SortBy(name, SortDirection.Ascending);
        grid.SortBy(price, SortDirection.Ascending);
        for (int trial = 1; trial <= 4; trial++)
        {
            grid.SortBy(name, SortDirection.Ascending);
            reads = 0;
            long before = GC.GetAllocatedBytesForCurrentThread();
            grid.SortBy(price, SortDirection.Ascending);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.InRange(reads, 1, 100_000);
            Assert.True(bytes < 2_097_152, $"Trial {trial} allocated {bytes:N0} bytes and read {reads:N0} keys.");
            var order = grid.DisplayOrder;
            Assert.Equal(rows.Length, order.Count);
            for (int display = 0; display < count; display++)
                Assert.Equal(display / 10.0, rows[order[display]].Price);
        }
    }

    [Fact]
    public void a8_price_order_matches_comparator_and_keeps_selection_arrows_and_notification_sequence()
    {
        var selected = new GridRow("selected", 2);
        object?[] rows =
        [
            new GridRow("positive infinity", double.PositiveInfinity),
            selected,
            null,
            new GridRow("not a number", double.NaN),
            "non-row",
            new GridRow("negative infinity", double.NegativeInfinity),
            new GridRow("tied", 2),
        ];
        using var numeric = new DataGrid();
        using var comparator = new DataGrid();
        var price = PriceColumn();
        var objectPrice = new DataGridColumn
        {
            Header = "Price",
            ValueGetter = row => (row as GridRow)?.Name ?? "",
            SortKey = row => (row as GridRow)?.Price,
        };
        numeric.Columns.Add(price);
        comparator.Columns.Add(objectPrice);
        numeric.ItemsSource = rows;
        comparator.ItemsSource = rows;
        numeric.SelectRows(1);
        var notifications = new List<(DataGridColumn, SortDirection?)>();
        numeric.SortChanged += (column, direction) => notifications.Add((column, direction));

        SortDirection?[] sequence = [SortDirection.Ascending, SortDirection.Descending, SortDirection.Ascending, null];
        foreach (var direction in sequence)
        {
            numeric.SortBy(price, direction);
            comparator.SortBy(objectPrice, direction);
            Assert.Equal(comparator.DisplayOrder, numeric.DisplayOrder);
            Assert.Equal(Enumerable.Range(0, 7), numeric.DisplayOrder.Order());
            Assert.Same(selected, Assert.Single(numeric.SelectedItems));
            Assert.Equal(direction, price.SortDirection);
            selected.Price = -10;
        }
        Assert.Equal(Enumerable.Range(0, 7), numeric.DisplayOrder);
        Assert.Equal(sequence.Select(direction => (price, direction)), notifications);

        numeric.ItemsSource = new[] { new GridRow("a", 10), new GridRow("b", 2), new GridRow("c", 30) };
        price.SortKey = row => -((GridRow)row).Price;
        numeric.SortBy(price, SortDirection.Ascending);
        Assert.Equal(new[] { 2, 0, 1 }, numeric.DisplayOrder);
        price.SortKey = null;
        numeric.SortBy(price, SortDirection.Ascending);
        Assert.Equal(new[] { 0, 1, 2 }, numeric.DisplayOrder);

        numeric.SortsItems = false;
        price.SortKey = _ => throw new InvalidOperationException("The consumer owns this sort.");
        numeric.SortBy(price, SortDirection.Descending);
        Assert.Equal(new[] { 0, 1, 2 }, numeric.DisplayOrder);
        Assert.Equal(SortDirection.Descending, price.SortDirection);
        Assert.Equal((price, SortDirection.Descending), notifications[^1]);
    }

    [Fact]
    public void a8_singleton_skips_keys_and_multirow_failure_preserves_order_and_reports_original_exception()
    {
        ThemeManager.Initialize();
#pragma warning disable CA2201 // Section 2.3 specifies this caller exception.
        var fault = new ApplicationException("Price service failed.");
#pragma warning restore CA2201
        int reads = 0;
        double ReadPrice(GridRow _)
        {
            reads++;
            throw fault;
        }

        var rows = new[] { new GridRow("a", 6), new GridRow("c", 4), new GridRow("b", 2) };
        (bool GridFocused, bool EditorFocused) Probe(DataGridColumn failingPrice)
        {
            using var host = new Window();
            using var grid = new DataGrid { Width = 360, Height = 220 };
            host.Add(grid);
            host.AttachInputForHostTest();
            var name = DataGridColumn.Text<GridRow>("Name", row => row.Name, (_, _) => { });
            grid.Columns.AddRange([name, failingPrice]);
            grid.ItemsSource = new[] { new GridRow("solo", 4) };

            var events = new List<SortDirection?>();
            grid.SortChanged += (_, direction) => events.Add(direction);
            int committed = 0;
            grid.CellEdited += (_, _) => committed++;
            int baselineReads = reads;
            grid.SortBy(failingPrice, SortDirection.Ascending);
            Assert.Equal(baselineReads, reads);
            Assert.Equal(new[] { 0 }, grid.DisplayOrder);

            grid.ItemsSource = rows;
            grid.SelectRows(0);
            grid.SortBy(name, SortDirection.Descending);
            Assert.Equal(new[] { 1, 2, 0 }, grid.DisplayOrder);
            host.SetFocus(grid, focusVisible: true);
            grid.FocusCell(0, 0);
            Assert.True(grid.KeyDownForHostTest(0x71)); // F2
            var activeEditor = Assert.IsAssignableFrom<TextBox>(host.FocusedControl);
            Assert.Equal("c", activeEditor.Text);
            Assert.Same(rows[1], grid.SelectedItem);
            activeEditor.TypeTextForHostTest("draft");

            var actual = Assert.Throws<InvalidOperationException>(() => grid.SortBy(failingPrice, SortDirection.Ascending));
            Assert.Same(fault, actual.InnerException);
            Assert.Equal(new[] { 1, 2, 0 }, grid.DisplayOrder);
            Assert.Null(name.SortDirection);
            Assert.Equal(SortDirection.Ascending, failingPrice.SortDirection);
            Assert.Equal(new SortDirection?[] { SortDirection.Ascending, SortDirection.Descending }, events);
            Assert.True(activeEditor.IsDisposed || !activeEditor.Visible);
            Assert.Equal(0, committed);
            Assert.Same(rows[1], grid.SelectedItem);
            return (ReferenceEquals(grid, host.FocusedControl), ReferenceEquals(activeEditor, host.FocusedControl));
        }

        var comparator = new DataGridColumn
        {
            Header = "Price",
            ValueGetter = row => ((GridRow)row).Name,
            SortKey = row => ReadPrice((GridRow)row),
        };
        Assert.Equal(Probe(comparator), Probe(DataGridColumn.Number<GridRow>("Price", ReadPrice, (_, _) => { })));
    }

    [Fact]
    public void a9_edits_constraints_and_metric_changes_match_fresh_label_geometry()
    {
        ThemeManager.Initialize();
        var stack = new StackLayout(Orientation.Horizontal, spacing: 7);
        var width = new Rectangle(0, 0, 500, 80);
        using var original = new Label { Text = "I" };
        using var sibling = new Label { Text = "Next" };
        stack.Arrange([original, sibling], width, default);
        int initialSibling = sibling.X;

        original.Text = "A WWWW-sized value";
        stack.Arrange([original, sibling], width, default);
        Assert.True(sibling.X > initialSibling);
        Assert.Equal(original.Bounds.Right + 7, sibling.X);

        original.FontSizeKind = FontSize.Lg;
        original.FontWeight = 700;
        original.Padding = new Padding(7, 3);
        original.Width = 121;
        original.Height = 36;
        var narrow = new Rectangle(0, 0, 175, 65);
        stack.Arrange([original, sibling], narrow, default);

        using var fresh = new Label
        {
            Text = "A WWWW-sized value",
            FontSizeKind = FontSize.Lg,
            FontWeight = 700,
            Padding = new Padding(7, 3),
            Width = 121,
            Height = 36,
        };
        using var freshSibling = new Label { Text = "Next" };
        stack.Arrange([fresh, freshSibling], narrow, default);
        Assert.Equal(121, original.Width);
        Assert.Equal((fresh.Bounds, freshSibling.Bounds), (original.Bounds, sibling.Bounds));
    }

    [Fact]
    public void a9_wrapped_geometry_matches_a_fresh_tree_when_scrollbars_appear_and_disappear()
    {
        ThemeManager.Initialize();
        string longValue = string.Concat(Enumerable.Repeat("wider wrapping text ", 45));
        using var parent = new Panel { Width = 260, Height = 80 };
        var viewer = new ScrollViewer { Width = 240, Height = 80 };
        var label = new Label { Text = "Short", Wrap = true };
        parent.Add(viewer);
        viewer.Add(label);
        viewer.LayOutForHostTest(240, 80);
        Assert.Equal(0, viewer.MaxScrollY);

        label.Text = longValue;
        viewer.Width = 132;
        viewer.LayOutForHostTest(132, 80);
        Assert.True(viewer.MaxScrollY > 0);

        using var freshParent = new Panel { Width = 260, Height = 80 };
        var freshViewer = new ScrollViewer { Width = 132, Height = 80 };
        var freshLabel = new Label { Text = longValue, Wrap = true };
        freshParent.Add(freshViewer);
        freshViewer.Add(freshLabel);
        freshViewer.LayOutForHostTest(132, 80);
        Assert.Equal((freshViewer.MaxScrollY, freshLabel.Bounds), (viewer.MaxScrollY, label.Bounds));

        label.Text = "Short";
        viewer.Width = 240;
        viewer.LayOutForHostTest(240, 80);
        Assert.Equal(0, viewer.MaxScrollY);
    }

    [Fact]
    public void a9_a_family_that_gains_a_registered_collection_is_measured_again()
    {
        ThemeManager.Initialize();
        string family = ThemeManager.Current.FontFamily;
        Assert.Equal(IntPtr.Zero, FontRegistry.CollectionFor(family));
        using var label = new Label { Text = "late registration" };
        var offer = new Size(1200, 150);
        int layouts = 0;
        IntPtr system = IntPtr.Zero;
        Label.NativeLayoutObserved = measured =>
        {
            if (measured == label)
                layouts++;
        };
        try
        {
            var size = label.Measure(offer);
            Assert.Equal(size, label.Measure(offer));
            Assert.Equal(1, layouts);

            // What a late RegisterFontFile does to the family, with the system's own fonts standing in for the
            // file: the name is unchanged and the collection it resolves through is not.
            System.Runtime.InteropServices.Marshal.ThrowExceptionForHR(
                D2DFactoryManager.DWriteFactory.GetSystemFontCollection(out system, checkForUpdates: 0)
            );
            FontRegistry.SetCollectionForTest(family, system);
            Assert.Equal(size, label.Measure(offer));
            Assert.Equal(2, layouts);
            label.Measure(offer);
            Assert.Equal(2, layouts);
        }
        finally
        {
            Label.NativeLayoutObserved = null;
            FontRegistry.SetCollectionForTest(family, IntPtr.Zero);
            if (system != IntPtr.Zero)
                System.Runtime.InteropServices.Marshal.Release(system);
        }
    }

    [Fact(Explicit = true)]
    public void a9_late_registration_remeasures_an_existing_label_using_the_same_family_name()
    {
        ThemeManager.Initialize();
        // Run this test alone in a fresh process because private font registrations last for that process.
        const string family = "Roboto";
        string? path = Environment.GetEnvironmentVariable("DR_PRIVATE_TTF");
        Assert.True(File.Exists(path), "Point DR_PRIVATE_TTF to an existing Roboto Regular TTF.");
        Assert.False(FontRegistry.IsFamilyInstalled(family));
        ThemeManager.Apply(new ThemeState { FontFamily = family }, notify: false);
        Assert.Equal(family, ThemeManager.Current.FontFamily);
        using var label = new Label { Text = "iiiiiiiiiWWWWWWWWWmmmmmmmmmmM" };
        var offer = new Size(1200, 150);
        var fallback = label.Measure(offer);
        Assert.Equal(family, FontRegistry.RegisterFontFile(path));
        using var fresh = new Label { Text = label.Text };
        var registered = fresh.Measure(offer);
        Assert.NotEqual(fallback, registered);
        Assert.Equal(registered, label.Measure(offer));
    }

    private static void WithSettingsPath(Action<string> run)
    {
        string path = Path.Combine(Path.GetTempPath(), $"win32ui-december-qa-{Guid.NewGuid():N}.json");
        try
        {
            run(path);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static bool PaintsText(TextBox field, string text)
    {
        using var drawing = new RecordingDrawingContext();
        field.RenderForHostTest(drawing, field.Width, field.Height);
        return drawing.Texts.Exists(command => command.Text == text);
    }

    private static double Contrast(Color left, Color right)
    {
        static double Linear(byte channel)
        {
            double srgb = channel / 255.0;
            return srgb <= 0.04045 ? srgb / 12.92 : Math.Pow((srgb + 0.055) / 1.055, 2.4);
        }

        static double Luminance(Color color) => 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);

        double first = Luminance(left);
        double second = Luminance(right);
        return (Math.Max(first, second) + 0.05) / (Math.Min(first, second) + 0.05);
    }

    private sealed class TestCommandSource : ICommandPaletteSource
    {
        public string? Prefix => null;
        public string Title => "Commands";
        public string Placeholder => "Find a command";

        public Task<IReadOnlyList<CommandPaletteItem>> GetItemsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CommandPaletteItem>>([new CommandPaletteItem("Launch")]);
    }

    private sealed class GridRow(string name, double price)
    {
        public string Name { get; } = name;
        public double Price { get; set; } = price;
    }

    private static DataGridColumn PriceColumn() => DataGridColumn.Number<GridRow>("Price", row => row.Price, (_, _) => { });
}
