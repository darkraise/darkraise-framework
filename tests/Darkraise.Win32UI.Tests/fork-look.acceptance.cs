namespace Darkraise.Win32UI.Tests;

using System.Reflection;
using System.Text.Json;
using Darkraise.Git.Graph;
using Darkraise.Settings;
using Darkraise.Win32UI.Application;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Tabs;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// Acceptance tests for the Fork look design (A1, A2, A4, A5, A7, A27, A28, A29), written from the spec's acceptance text.
[Collection("ThemeManager")]
public sealed class ForkLookAcceptanceTests : IDisposable
{
    public ForkLookAcceptanceTests() => ThemeManager.Initialize();

    public void Dispose() => ThemeManager.Initialize();

    private static readonly string[] RampSteps =
    [
        nameof(ThemeTokens.FontSizeCaption),
        nameof(ThemeTokens.FontSizeSmall),
        nameof(ThemeTokens.FontSizeBody),
        nameof(ThemeTokens.FontSizeEmphasis),
        nameof(ThemeTokens.FontSizeTitle),
        nameof(ThemeTokens.FontSizeHeading),
        nameof(ThemeTokens.FontSizeDisplay),
        nameof(ThemeTokens.FontSizeSm),
        nameof(ThemeTokens.FontSizeMd),
        nameof(ThemeTokens.FontSizeLg),
        nameof(ThemeTokens.FontSizeXl),
    ];

    private static float Size(ThemeTokens tokens, string name) => (float)typeof(ThemeTokens).GetProperty(name)!.GetValue(tokens)!;

    private static ThemeTokens TokensFor(
        ThemePreset preset,
        Density density,
        AppTheme theme = AppTheme.Dark,
        AccentPreset accent = AccentPreset.Default,
        SurfacePalette surface = SurfacePalette.Neutral
    )
    {
        ThemeManager.Initialize(theme, accent, surface, preset: preset, density: density);
        return ThemeManager.Current;
    }

    private static bool IsColourToken(Type type) =>
        type == typeof(Color) || type == typeof(ColorSet) || type == typeof(Color[]) || type == typeof(SyntaxTokens);

    private static bool Same(object? a, object? b) =>
        a is Color[] left && b is Color[] right ? left.SequenceEqual(right) : Equals(a, b);

    private static readonly PropertyInfo[] ColourProperties = typeof(ThemeTokens)
        .GetProperties(BindingFlags.Public | BindingFlags.Instance)
        .Where(p => IsColourToken(p.PropertyType))
        .ToArray();

    // ── A1 ──────────────────────────────────────────────────────────────────

    [Fact]
    public void A1_Flat_has_no_token_shadows_and_every_colour_token_equals_Defaults()
    {
        Assert.True(ColourProperties.Length >= 20, $"only {ColourProperties.Length} colour tokens found");
        var differences = new List<string>();
        var shadowsChecked = 0;

        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        foreach (var density in Enum.GetValues<Density>())
        foreach (var accent in Enum.GetValues<AccentPreset>())
        foreach (var surface in Enum.GetValues<SurfacePalette>())
        {
            if (surface == SurfacePalette.Custom)
                continue;
            var baseline = TokensFor(ThemePreset.Default, density, theme, accent, surface);
            var flat = TokensFor(ThemePreset.Flat, density, theme, accent, surface);

            foreach (var property in ColourProperties)
            {
                if (!Same(property.GetValue(baseline), property.GetValue(flat)))
                    differences.Add($"{theme}/{density}/{accent}/{surface}: {property.Name}");
            }

            Assert.True(flat.Raise1.IsEmpty, $"Raise1 not empty ({theme}/{density}/{accent}/{surface})");
            Assert.True(flat.Raise2.IsEmpty, $"Raise2 not empty ({theme}/{density}/{accent}/{surface})");
            Assert.True(flat.Raise3.IsEmpty, $"Raise3 not empty ({theme}/{density}/{accent}/{surface})");
            shadowsChecked++;
        }

        Assert.True(shadowsChecked > 100);
        Assert.True(differences.Count == 0, string.Join("; ", differences.Take(10)));
    }

    // ── A2 ──────────────────────────────────────────────────────────────────

    [Fact]
    public void A2_Flat_at_Compact_has_ListRowHeight_25_small_13_and_body_14()
    {
        var flat = TokensFor(ThemePreset.Flat, Density.Compact);

        Assert.Equal(25, flat.ListRowHeight);
        Assert.Equal(13f, flat.FontSizeSmall);
        Assert.Equal(14f, flat.FontSizeBody);
    }

    [Theory]
    [InlineData(Density.Compact)]
    [InlineData(Density.Comfortable)]
    [InlineData(Density.Spacious)]
    public void A2_every_Flat_type_size_and_alias_is_2px_above_Defaults(Density density)
    {
        var baseline = TokensFor(ThemePreset.Default, density);
        var flat = TokensFor(ThemePreset.Flat, density);

        foreach (var name in RampSteps)
            Assert.Equal(Size(baseline, name) + 2f, Size(flat, name));
    }

    [Fact]
    public void A2_Default_ListRowHeight_is_22_at_every_density()
    {
        foreach (var density in Enum.GetValues<Density>())
            Assert.Equal(22, TokensFor(ThemePreset.Default, density).ListRowHeight);
    }

    [Fact]
    public void A2_Flat_values_at_Comfortable_and_Spacious_are_larger_than_at_Compact()
    {
        var compact = TokensFor(ThemePreset.Flat, Density.Compact);
        foreach (var density in new[] { Density.Comfortable, Density.Spacious })
        {
            var larger = TokensFor(ThemePreset.Flat, density);
            Assert.True(larger.ListRowHeight > compact.ListRowHeight, $"ListRowHeight at {density}");
            Assert.True(larger.FontSizeSmall > compact.FontSizeSmall, $"FontSizeSmall at {density}");
            Assert.True(larger.FontSizeBody > compact.FontSizeBody, $"FontSizeBody at {density}");
        }

        Assert.Equal(29, TokensFor(ThemePreset.Flat, Density.Comfortable).ListRowHeight);
        Assert.Equal(34, TokensFor(ThemePreset.Flat, Density.Spacious).ListRowHeight);
    }

    // ── A3 ──────────────────────────────────────────────────────────────────

    [Fact]
    public void A3_Default_keeps_its_tokens_shadows_and_row_height_at_every_density()
    {
        var compact = TokensFor(ThemePreset.Default, Density.Compact);
        Assert.Equal(11f, compact.FontSizeSmall);
        Assert.Equal(12f, compact.FontSizeBody);
        Assert.Equal(28, compact.Cell);

        foreach (var theme in new[] { AppTheme.Dark, AppTheme.Light })
        foreach (var density in Enum.GetValues<Density>())
        {
            var tokens = TokensFor(ThemePreset.Default, density, theme);
            Assert.Equal(22, tokens.ListRowHeight);
            Assert.False(tokens.Raise1.IsEmpty);
            Assert.False(tokens.Raise2.IsEmpty);
            Assert.False(tokens.Raise3.IsEmpty);
        }

        var definition = Presets.For(ThemePreset.Default);
        Assert.Null(definition.RadiusOverride);
        Assert.Null(definition.PostProcess);
        Assert.Null(definition.BackgroundOverride);
    }

    [Theory]
    [InlineData(ThemePreset.Default)]
    [InlineData(ThemePreset.Flat)]
    public void A3_the_new_control_options_default_to_todays_rendering_under_either_preset(ThemePreset preset)
    {
        var t = TokensFor(preset, Density.Compact);

        Assert.False(new ListBox().UseListRowHeight);
        Assert.Equal(t.ControlHeight, new ListBox().ItemHeight);
        Assert.Equal(t.ControlHeight, new TreeView().RowHeightForTest);
        Assert.Equal(t.ListRowHeight, new ListBox { UseListRowHeight = true }.ItemHeight);
        Assert.Equal(t.ListRowHeight, new TreeView { UseListRowHeight = true }.RowHeightForTest);
        Assert.Equal(AvatarShape.Circle, new Avatar().Shape);
        Assert.Equal(ChipFill.Tinted, new CommitGraph().ChipFill);
        Assert.Equal(CloseGlyphVisibility.Always, new TabControl().CloseGlyph);
        Assert.False(new TabControl().CompactHeader);
    }

    [Fact]
    public void A3_the_commit_graph_under_Default_keeps_its_22px_rows_16px_chips_and_fixed_columns()
    {
        ThemeManager.Initialize();
        var graph = ChipGraph(fill: null);
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        Assert.Equal(22f, graph.RowHeight);
        Assert.Equal(130f, graph.AuthorColumnWidth);
        Assert.Equal(74f, graph.ShaColumnWidth);
        Assert.Equal(120f, graph.DateColumnWidth);
        var chips = ctx.Rects.Where(r => r.Op == "FillRoundedRectWithBorder" && r.W > r.H).ToArray();
        Assert.NotEmpty(chips);
        Assert.All(chips, chip => Assert.Equal(16f, chip.H));
    }

    // ── A4 ──────────────────────────────────────────────────────────────────

    private static ThemeState LoadSavedTheme(string presetName)
    {
        var dir = Directory.CreateTempSubdirectory("drui-acceptance-").FullName;
        try
        {
            var path = Path.Combine(dir, "settings.json");
            File.WriteAllText(path, $"{{\"theme\":{{\"mode\":\"Dark\",\"preset\":\"{presetName}\"}}}}");
            var store = new SettingsStore(
                new SettingsOptions { FilePath = path, TypeInfoResolver = ThemeStateJsonContext.Default }
            );
            return ThemeBootstrap.ResolveStartupTheme(
                store,
                store.Section<ThemeState>("theme"),
                new ApplicationConfiguration { Preset = ThemePreset.Default }
            );
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A4_a_saved_theme_naming_Flat_loads_as_Flat()
    {
        Assert.Equal(ThemePreset.Flat, LoadSavedTheme("Flat").Preset);
        Assert.Equal(ThemePreset.Flat, JsonSerializer.Deserialize<ThemeState>("{\"Preset\":\"Flat\"}")!.Preset);

        ThemeManager.Apply(LoadSavedTheme("Flat"), notify: false);
        Assert.Equal(ThemePreset.Flat, ThemeManager.Preset);
    }

    [Theory]
    [InlineData("Glass")]
    [InlineData("SciFi")]
    [InlineData("Fluent")]
    [InlineData("Banana")]
    [InlineData("")]
    public void A4_removed_and_unknown_preset_names_load_as_Default(string name)
    {
        Assert.Equal(ThemePreset.Default, LoadSavedTheme(name).Preset);
        Assert.Equal(ThemePreset.Default, JsonSerializer.Deserialize<ThemeState>($"{{\"Preset\":\"{name}\"}}")!.Preset);

        ThemeManager.Apply(LoadSavedTheme(name), notify: false);
        Assert.Equal(ThemePreset.Default, ThemeManager.Preset);
    }

    // ── A5 ──────────────────────────────────────────────────────────────────

    [Fact]
    public void A5_with_no_saved_theme_the_configured_preset_Flat_reaches_ThemeManager()
    {
        var dir = Directory.CreateTempSubdirectory("drui-acceptance-").FullName;
        try
        {
            var store = new SettingsStore(
                new SettingsOptions
                {
                    FilePath = Path.Combine(dir, "settings.json"),
                    TypeInfoResolver = ThemeStateJsonContext.Default,
                }
            );
            var config = new ApplicationConfiguration { Preset = ThemePreset.Flat };
            Assert.Equal(ThemePreset.Default, new ApplicationConfiguration().Preset);

            ThemeBootstrap.ApplyStartupTheme(store, store.Section<ThemeState>("theme"), config);

            Assert.Equal(ThemePreset.Flat, ThemeManager.Preset);
            Assert.True(ThemeManager.Current.Raise1.IsEmpty);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void A5_the_configured_preset_Flat_reaches_ThemeManager_on_the_no_persistence_path()
    {
        ThemeBootstrap.InitializeFromConfiguration(new ApplicationConfiguration { Preset = ThemePreset.Flat });

        Assert.Equal(ThemePreset.Flat, ThemeManager.Preset);
        Assert.True(ThemeManager.Current.Raise1.IsEmpty);
    }

    // ── A7 ──────────────────────────────────────────────────────────────────

    private sealed record ChipCase(RefBadgeKind Kind, float Ratio);

    private static readonly ChipCase[] ChipCases =
    [
        new(RefBadgeKind.Head, 0.55f),
        new(RefBadgeKind.CurrentBranch, 0.55f),
        new(RefBadgeKind.LocalBranch, 0.35f),
        new(RefBadgeKind.Worktree, 0.35f),
        new(RefBadgeKind.RemoteBranch, 0.22f),
        new(RefBadgeKind.Tag, 0.22f),
        new(RefBadgeKind.Stash, 0.22f),
    ];

    private static readonly Color[] Lanes =
    [
        new(220, 50, 47),
        new(38, 139, 210),
        new(133, 153, 0),
        new(181, 137, 0),
        new(108, 113, 196),
        new(42, 161, 152),
        new(211, 54, 130),
    ];

    private static CommitGraph ChipGraph(ChipFill? fill)
    {
        var rows = ChipCases
            .Select(
                (c, i) =>
                    new CommitGraphRow(
                        $"{i:x40}",
                        $"{i:x8}",
                        $"subject {i}",
                        "Ada",
                        new DateTimeOffset(2026, 10, 4, 20, 53, 0, TimeSpan.Zero),
                        new GraphRow(0, 0, [], 1),
                        [new RefBadge("chip", c.Kind, i)],
                        IsHead: false
                    )
            )
            .ToArray();
        var graph = new CommitGraph { Rows = rows, LaneColor = index => Lanes[index % Lanes.Length] };
        if (fill is { } chosen)
            graph.ChipFill = chosen;
        graph.ArrangeOverride(new Rectangle(0, 0, 900, 400));
        return graph;
    }

    private static byte Blend(byte background, byte lane, float ratio) =>
        (byte)MathF.Round(background + (lane - background) * ratio);

    private static bool Near(Color a, Color b) =>
        Math.Abs(a.R - b.R) <= 1 && Math.Abs(a.G - b.G) <= 1 && Math.Abs(a.B - b.B) <= 1 && a.A == b.A;

    [Theory]
    [InlineData(ThemePreset.Default)]
    [InlineData(ThemePreset.Flat)]
    public void A7_Solid_chips_are_opaque_blends_of_the_lane_colour_at_55_35_and_22_percent(ThemePreset preset)
    {
        ThemeManager.Initialize(preset: preset, density: Density.Compact);
        var background = ThemeManager.Current.SurfaceBase;
        var graph = ChipGraph(ChipFill.Solid);
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        for (var i = 0; i < ChipCases.Length; i++)
        {
            var lane = Lanes[i % Lanes.Length];
            var expected = new Color(
                Blend(background.R, lane.R, ChipCases[i].Ratio),
                Blend(background.G, lane.G, ChipCases[i].Ratio),
                Blend(background.B, lane.B, ChipCases[i].Ratio)
            );
            var top = i * graph.RowHeight;
            var chips = ctx
                .Rects.Where(r => r.Op.StartsWith("FillRoundedRect", StringComparison.Ordinal))
                .Where(r => r.Y >= top - 0.5f && r.Y + r.H <= top + graph.RowHeight + 0.5f && r.H < graph.RowHeight && r.W > r.H)
                .ToArray();

            Assert.True(chips.Length > 0, $"no chip painted for {ChipCases[i].Kind}");
            var chip = Assert.Single(chips);
            Assert.Equal(255, chip.Color.A);
            Assert.True(Near(chip.Color, expected), $"{ChipCases[i].Kind}: fill {chip.Color} but expected about {expected}");
        }
    }

    [Fact]
    public void A7_the_default_ChipFill_is_Tinted_and_paints_alpha_fills_inside_lane_borders()
    {
        ThemeManager.Initialize();
        var graph = ChipGraph(fill: null);
        var ctx = new RecordingDrawingContext();

        graph.PaintForTest(ctx);

        Assert.Equal(ChipFill.Tinted, new CommitGraph().ChipFill);
        for (var i = 0; i < ChipCases.Length; i++)
        {
            var lane = Lanes[i % Lanes.Length];
            var top = i * graph.RowHeight;
            var chip = Assert.Single(
                ctx.Rects,
                r =>
                    r.Op == "FillRoundedRectWithBorder"
                    && r.Y >= top - 0.5f
                    && r.Y + r.H <= top + graph.RowHeight + 0.5f
                    && r.H < graph.RowHeight
                    && r.W > r.H
            );
            Assert.Equal(lane, chip.BorderColor);
            byte expectedAlpha = ChipCases[i].Ratio switch
            {
                0.55f => 56,
                0.35f => 28,
                _ => 0,
            };
            Assert.Equal(expectedAlpha, chip.Color.A);
            if (expectedAlpha > 0)
                Assert.Equal(lane with { A = expectedAlpha }, chip.Color);
        }
    }

    // ── A28 ─────────────────────────────────────────────────────────────────

    private static double Linear(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }

    private static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);

    private static double Contrast(Color a, Color b)
    {
        var (hi, lo) = (Luminance(a), Luminance(b));
        if (hi < lo)
            (hi, lo) = (lo, hi);
        return (hi + 0.05) / (lo + 0.05);
    }

    [Theory]
    [InlineData(AppTheme.Dark)]
    [InlineData(AppTheme.Light)]
    public void A28_Solid_chip_text_contrasts_at_least_4_5_to_1_for_every_lane_colour(AppTheme theme)
    {
        var failures = new List<string>();
        var checkedCount = 0;
        var steps = new byte[] { 0, 51, 102, 153, 204, 255 };
        foreach (var surface in new[] { SurfacePalette.Neutral, SurfacePalette.Slate, SurfacePalette.Sand })
        {
            var tokens = TokensFor(ThemePreset.Flat, Density.Compact, theme, AccentPreset.Default, surface);
            var lanes = steps
                .SelectMany(r => steps.SelectMany(g => steps.Select(b => new Color(r, g, b))))
                .Concat(tokens.ChartColors)
                .Concat(Lanes);
            foreach (var lane in lanes)
            foreach (var kind in ChipCases.Select(c => c.Kind))
            {
                var (fill, text) = CommitGraph.SolidChipColors(lane, kind, tokens);
                checkedCount++;
                var ratio = Contrast(fill, text);
                if (ratio < 4.5)
                    failures.Add($"{theme}/{surface}/{kind}: lane {lane} fill {fill} text {text} = {ratio:F2}");
            }
        }

        Assert.True(checkedCount > 1000);
        Assert.True(failures.Count == 0, $"{failures.Count} below 4.5:1, e.g. {string.Join("; ", failures.Take(5))}");
    }

    // ── A29 ─────────────────────────────────────────────────────────────────

    public static TheoryData<ThemePreset, Density> PresetsAndDensities()
    {
        var data = new TheoryData<ThemePreset, Density>();
        foreach (var preset in Enum.GetValues<ThemePreset>())
        foreach (var density in Enum.GetValues<Density>())
            data.Add(preset, density);
        return data;
    }

    private static int LineHeight(float fontSize, int weight) =>
        (int)MathF.Ceiling(ThemeRenderer.MeasureText("Agjpy|Ág", fontSize, weight).Height);

    [Theory]
    [MemberData(nameof(PresetsAndDensities))]
    public void A29_every_type_ramp_steps_line_height_fits_the_controls_that_host_it(ThemePreset preset, Density density)
    {
        var t = TokensFor(preset, density);
        var normal = t.FontWeightNormal;
        var bold = t.FontWeightBold;

        float ButtonHeight(ButtonSize size)
        {
            var button = new Button { Text = "Agjpy", Size = size };
            return button.Measure(new Size(1000, 1000)).Height;
        }

        var textBox = new TextBox();
        var hosts = new (string Host, float Height, float FontSize, int Weight)[]
        {
            ("Button Sm", ButtonHeight(ButtonSize.Sm), t.FontSizeSmall, bold),
            ("Button Md", ButtonHeight(ButtonSize.Md), t.FontSizeBody, bold),
            ("Button Lg", ButtonHeight(ButtonSize.Lg), t.FontSizeEmphasis, bold),
            ("TextBox", textBox.Measure(new Size(1000, 1000)).Height, t.FontSizeMd, normal),
            ("ListBox row", new ListBox().ItemHeight, t.FontSizeMd, normal),
            ("TreeView row", new TreeView().RowHeightForTest, t.FontSizeMd, normal),
            ("Menu row", t.ControlHeight, t.FontSizeMd, normal),
            ("Tab header", t.Cell, t.FontSizeMd, bold),
            ("Status bar", new StatusBar().Height, t.FontSizeSm, normal),
        };

        var misfits = hosts
            .Select(h => (h.Host, Line: LineHeight(h.FontSize, h.Weight), h.Height))
            .Where(h => h.Line > h.Height)
            .Select(h => $"{h.Host}: line {h.Line} > height {h.Height}")
            .ToArray();

        Assert.True(misfits.Length == 0, $"{preset}/{density}: {string.Join("; ", misfits)}");
    }

    // ── A27 ─────────────────────────────────────────────────────────────────

    private sealed class Page : Control;

    private static TabControl FlatTabs(int count, int width, Action<TabControl>? configure = null, bool sized = true)
    {
        var tabs = new TabControl
        {
            Variant = TabVariant.Flat,
            Sizing = TabSizing.Fill,
            TabHeight = ThemeManager.Current.Cell,
            CompactHeader = true,
        };
        if (sized)
        {
            tabs.Width = width;
            tabs.Height = 200;
        }
        tabs.IsVisualNode = true;
        configure?.Invoke(tabs);
        for (var i = 0; i < count; i++)
            tabs.AddTab(new TabItem($"Tab {i}", new Page { Width = 100, Height = 50 }) { IsClosable = true });
        return tabs;
    }

    private static RecordingDrawingContext PaintStrip(TabControl tabs, int width, int height = 200)
    {
        var ctx = new RecordingDrawingContext();
        tabs.PaintContentForTest(ctx, new Rectangle(0, 0, width, height));
        return ctx;
    }

    [Fact]
    public void A27_with_the_compact_header_metric_the_strip_row_is_28px_at_Compact()
    {
        ThemeManager.Initialize(density: Density.Compact);
        Assert.Equal(28, ThemeManager.Current.Cell);
        var tabs = FlatTabs(3, 450);

        PaintStrip(tabs, 450);

        Assert.All(tabs.TabBoundsForTest, b => Assert.Equal(28, b.Height));
    }

    [Fact]
    public void A27_without_the_compact_header_metric_the_strip_keeps_todays_32px_floor()
    {
        ThemeManager.Initialize(density: Density.Compact);
        var tabs = FlatTabs(3, 450, configure: t => t.CompactHeader = false);

        PaintStrip(tabs, 450);

        Assert.False(new TabControl().CompactHeader);
        Assert.All(tabs.TabBoundsForTest, b => Assert.Equal(32, b.Height));
    }

    [Fact]
    public void A27_the_flat_strip_raises_the_active_tab_with_a_2px_accent_line_and_sinks_the_others()
    {
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral, density: Density.Compact);
        var t = ThemeManager.Current;
        var tabs = FlatTabs(3, 450, configure: _ => { });
        tabs.ActiveTabIndex = 1;

        var ctx = PaintStrip(tabs, 450);
        var bounds = tabs.TabBoundsForTest;

        Assert.Equal(3, bounds.Count);
        Assert.All(bounds, b => Assert.Equal(28, b.Height));
        Assert.Equal(bounds[0].Width, bounds[1].Width);
        Assert.Equal(bounds[1].Width, bounds[2].Width);
        Assert.Contains(
            ctx.Rects,
            r =>
                r.Op == "FillRectangle"
                && r.Color == t.SurfaceRaised
                && r.X <= bounds[1].X
                && r.X + r.W >= bounds[1].Right
                && r.H >= 26
        );
        Assert.Contains(
            ctx.Rects,
            r => r.Op == "FillRectangle" && r.Color == t.Primary.Base && r.H == 2 && r.X == bounds[1].X && r.W == bounds[1].Width
        );
        foreach (var inactive in new[] { 0, 2 })
        {
            Assert.Contains(
                ctx.Rects,
                r =>
                    r.Op == "FillRectangle"
                    && r.Color == t.SurfaceSunken
                    && r.X <= bounds[inactive].X
                    && r.X + r.W >= bounds[inactive].Right
            );
        }

        Assert.DoesNotContain(ctx.Rects, r => r.Color == t.Primary.Base && (r.X < bounds[1].X || r.X >= bounds[1].Right));
        var separators = ctx.Rects.Where(r => r.Color == t.BorderSubtle && r.W == 1 && r.H >= 20).ToArray();
        Assert.True(separators.Length >= 2, $"{separators.Length} one-pixel BorderSubtle separators");
    }

    [Fact]
    public void A27_Fill_honours_MinTabWidth_by_overflowing_to_the_menu_instead_of_shrinking()
    {
        ThemeManager.Initialize(density: Density.Compact);
        var tabs = FlatTabs(
            12,
            400,
            configure: t =>
            {
                t.MinTabWidth = 80;
                t.OverflowMode = TabOverflowMode.Menu;
                t.FillStopsAtMinimum = true;
            }
        );

        PaintStrip(tabs, 400);
        var bounds = tabs.TabBoundsForTest;
        var visible = bounds.Where(b => b.Width > 0 && b.X >= 0 && b.Right <= 400).ToArray();

        Assert.True(visible.Length is >= 3 and <= 5, $"{visible.Length} visible tabs of 12");
        Assert.All(visible, b => Assert.True(b.Width >= 80, $"tab {b} narrower than MinTabWidth"));
        Assert.True(visible.Length < 12, "tabs below MinTabWidth must leave the strip");

        IReadOnlyList<int>? hidden = null;
        tabs.OverflowMenuInvokedForTests = list => hidden = list;
        tabs.SimulateMenuChevronClickForTests(new Rectangle(0, 0, 400, 28));
        Assert.NotNull(hidden);
        Assert.Equal(12 - visible.Length, hidden!.Count);
    }

    [Fact]
    public void A27_without_overflow_pressure_Fill_tabs_share_the_row_in_equal_widths()
    {
        ThemeManager.Initialize(density: Density.Compact);
        var tabs = FlatTabs(4, 480, configure: t => t.MinTabWidth = 80);

        PaintStrip(tabs, 480);
        var bounds = tabs.TabBoundsForTest;

        Assert.Equal(4, bounds.Count);
        Assert.All(bounds, b => Assert.InRange(b.Width, 119, 121));
    }

    // Counts the ink painted inside a tab's right-hand glyph column: the close glyph is the only thing there.
    private static int InkAtRightEdge(RecordingDrawingContext ctx, Rectangle tab)
    {
        var left = tab.Right - 30f;
        var right = tab.Right - 1f;
        var count = ctx.Rects.Count(r => r.W > 1 && r.W < 30 && r.X >= left && r.X + r.W <= right);
        count += ctx.Texts.Count(x => x.X >= left && x.X + x.W <= right + 1);
        count += ctx.Images.Count(i => i.DestX >= left && i.DestX + i.DestW <= right + 1);
        count += ctx.PathPoints.Count(p => p.Count > 0 && p.All(pt => pt.X >= left && pt.X <= right));
        return count;
    }

    [Theory]
    [InlineData(CloseGlyphVisibility.Always, true, true, true)]
    [InlineData(CloseGlyphVisibility.ActiveOrHovered, true, true, false)]
    [InlineData(CloseGlyphVisibility.Hovered, false, true, false)]
    public void A27_the_close_glyph_is_painted_per_its_visibility_option(
        CloseGlyphVisibility mode,
        bool onActive,
        bool onHovered,
        bool onOther
    )
    {
        ThemeManager.Initialize(density: Density.Compact);
        var tabs = FlatTabs(3, 450, configure: t => t.CloseGlyph = mode);
        tabs.ActiveTabIndex = 0;
        PaintStrip(tabs, 450);
        var bounds = tabs.TabBoundsForTest;
        tabs.OnMouseMoveForTest(bounds[1].X + 20, 10);

        var ctx = PaintStrip(tabs, 450);

        Assert.Equal(onActive, InkAtRightEdge(ctx, bounds[0]) > 0);
        Assert.Equal(onHovered, InkAtRightEdge(ctx, bounds[1]) > 0);
        Assert.Equal(onOther, InkAtRightEdge(ctx, bounds[2]) > 0);
    }

    [Fact]
    public void A27_the_default_close_glyph_option_shows_it_on_every_closable_tab()
    {
        ThemeManager.Initialize(density: Density.Compact);
        Assert.Equal(CloseGlyphVisibility.Always, new TabControl().CloseGlyph);
        var tabs = FlatTabs(3, 450);
        tabs.ActiveTabIndex = 0;

        var ctx = PaintStrip(tabs, 450);

        Assert.All(tabs.TabBoundsForTest, b => Assert.True(InkAtRightEdge(ctx, b) > 0));
    }
}
