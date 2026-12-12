namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Assets;
using Darkraise.Imaging.Pixels;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ThumbnailGridDemos
{
    private const string EmptyText = "No assets match the filter.";

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "ThumbnailGrid",
            IconKind.LayoutGrid,
            () =>
                Page(
                    "ThumbnailGrid",
                    "A virtualised grid or list of thumbnails over any number of items. Ctrl and the wheel step the "
                        + "thumbnail size; arrows, Home, End and the page keys move the current item.",
                    new ThumbnailGridPage()
                )
        );
    }

    private const string PlaygroundCode = """
        var grid = View.ThumbnailGrid()
            .ItemCount(240)
            .ItemLabel(SampleAssets.Name)
            .ItemDetail(SampleAssets.Detail)
            .ThumbnailLoader((index, size, _) => Task.FromResult(SampleAssets.Render(index, size)))
            .EmptyText("No assets match the filter.")
            .ItemContextMenu(index => index < 0 ? null : ItemMenu())
            .OnSelectionChanged(ShowStatus)
            .OnItemActivated(index => status.Text = $"Opened {SampleAssets.Name(index)}")
            .OnThumbnailSizeChanged(size => sizeSlider.Value = size)
            .Height(336)
            .Build();

        viewSwitch.SelectionChanged += index => grid.View = index == 0 ? ThumbnailGridView.Grid : ThumbnailGridView.List;
        sizeSlider.ValueChanged += value => grid.ThumbnailSize = (int)value;
        multiple.CheckedChanged += on => grid.SelectionMode = on ? ListSelectionMode.Multiple : ListSelectionMode.One;
        """;

    private const string ListCode = """
        View.ThumbnailGrid()
            .View(ThumbnailGridView.List)
            .ItemCount(240)
            .ItemLabel(SampleAssets.Name)
            .ItemDetail(SampleAssets.Detail)
            .ThumbnailLoader((index, size, _) => Task.FromResult(SampleAssets.Render(index, size)))
            .Height(200)
        """;

    private const string SizesCode = """
        // Clamped to 32..512; the list view keeps one row height whatever the size.
        View.ThumbnailGrid().ThumbnailSize(48)
        View.ThumbnailGrid().ThumbnailSize(128)
        View.ThumbnailGrid().ThumbnailSize(256)
        """;

    private const string StatesCode = """
        View.ThumbnailGrid().ItemCount(0).EmptyText("No assets match the filter.")
        View.ThumbnailGrid().Busy()
        View.ThumbnailGrid().Enabled(false)
        // A failed load shows a glyph and its reason in the tooltip; a pending one shows the empty well.
        View.ThumbnailGrid().ThumbnailLoader((index, size, token) => loader(index, size, token))
        // An item with a glyph shows it in its well and is never asked for a thumbnail.
        View.ThumbnailGrid().ItemGlyph(index => IsModel(index) ? IconKind.Box : null)
        View.ThumbnailGrid().ShowBorder(false)
        """;

    private static ThumbnailGridBuilder Sample() =>
        View.ThumbnailGrid()
            .ItemCount(SampleAssets.Count)
            .ItemLabel(SampleAssets.Name)
            .ItemDetail(SampleAssets.Detail)
            .ThumbnailLoader((index, size, _) => Task.FromResult(SampleAssets.Render(index, size)))
            .ThumbnailSize(64)
            .Height(200);

    private static Control LabelOver(string caption, Control control)
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
        stack.Add(
            new Label
            {
                Text = caption,
                FontSizeKind = FontSize.Sm,
                TextColor = ThemeColor.Muted,
            }
        );
        stack.Add(control);
        return stack;
    }

    private static Control Wrap(params Control[] items)
    {
        int spacing = ThemeManager.Current.SpacingMd;
        var wrap = new LPC.WrapPanel { HSpacing = spacing, VSpacing = spacing };
        foreach (var item in items)
            wrap.Add(item);
        return wrap;
    }

    private static ContextMenu ItemMenu()
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = "Open" });
        menu.Items.Add(new MenuItem { Text = "Reveal in folder" });
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(new MenuItem { Text = "Copy path" });
        return menu;
    }

    private enum Dataset
    {
        Sample,
        Partial,
        Mixed,
        WorstCase,
    }

    /// <summary>
    /// The page's playground grid is what <c>tools/capture.sh --state</c> drives: one capture per state of the control.
    /// </summary>
    private sealed class ThumbnailGridPage : LPC.StackPanel, ICaptureStates
    {
        // Longer than the 60 ms a cell stays realised before it asks for its thumbnail.
        private static readonly TimeSpan RequestWait = TimeSpan.FromMilliseconds(120);

        // Two rows of default tiles, and short enough to stand whole in the demo's page area at 800 by 600.
        private const int PlaygroundHeight = 336;

        private readonly ThumbnailGrid _grid;
        private readonly SegmentedControl _viewSwitch = new();
        private readonly Slider _sizeSlider = new()
        {
            Min = ThumbnailGrid.MinThumbnailSize,
            Max = ThumbnailGrid.MaxThumbnailSize,
            Step = 16,
            Value = 128,
            Width = 200,
        };
        private readonly CheckBox _multiple = new() { Text = "Multiple selection" };
        private readonly Label _status = new() { TextColor = ThemeColor.Muted };
        private Dataset _dataset;

        public ThumbnailGridPage()
        {
            Gap = LPC.StackGap.Lg;

            _grid = View.ThumbnailGrid()
                .ItemCount(SampleAssets.Count)
                .ItemLabel(ItemName)
                .ItemDetail(Detail)
                .ItemGlyph(Glyph)
                .ThumbnailLoader(Load)
                .EmptyText(EmptyText)
                .ItemContextMenu(index => index < 0 ? null : ItemMenu())
                .OnSelectionChanged(ShowStatus)
                .OnItemActivated(index => _status.Text = $"Opened {ItemName(index)}")
                .OnThumbnailSizeChanged(size => _sizeSlider.Value = size)
                .Height(PlaygroundHeight)
                .Build();

            _viewSwitch.Items.Add("Grid");
            _viewSwitch.Items.Add("List");
            _viewSwitch.SelectedIndex = 0;
            _viewSwitch.SelectionChanged += index =>
            {
                _grid.View = index == 0 ? ThumbnailGridView.Grid : ThumbnailGridView.List;
                _sizeSlider.Enabled = index == 0;
            };
            _sizeSlider.ValueChanged += value => _grid.ThumbnailSize = (int)value;
            _multiple.CheckedChanged += on => _grid.SelectionMode = on ? ListSelectionMode.Multiple : ListSelectionMode.One;
            ShowStatus();

            Add(Section("Playground", PlaygroundCode, Wrap(_viewSwitch, _sizeSlider, _multiple), _grid, _status));
            Add(Section("List view", ListCode, Sample().View(ThumbnailGridView.List)));
            Add(
                Section(
                    "Thumbnail sizes",
                    SizesCode,
                    LabelOver("48", Sample().ThumbnailSize(48).Height(150)),
                    LabelOver("128 (default)", Sample().ThumbnailSize(128)),
                    LabelOver("256", Sample().ThumbnailSize(256).Height(310))
                )
            );
            Add(
                Section(
                    "States",
                    StatesCode,
                    LabelOver("Empty", Sample().ItemCount(0).EmptyText(EmptyText)),
                    LabelOver("Busy", Sample().Busy()),
                    LabelOver("Disabled", Sample().Enabled(false)),
                    LabelOver("Failed and pending thumbnails", Sample().ThumbnailLoader(SampleAssets.LoadPartial)),
                    LabelOver(
                        "Glyphs for items without a picture",
                        Sample()
                            .ItemLabel(SampleAssets.MixedName)
                            .ItemDetail(SampleAssets.MixedDetail)
                            .ItemGlyph(SampleAssets.Glyph)
                    ),
                    LabelOver("Without a border", Sample().ShowBorder(false))
                )
            );
        }

        public IReadOnlyList<string> States { get; } =
        [
            "grid",
            "list",
            "small",
            "large",
            "selected",
            "failed",
            "glyphs",
            "glyphs-list",
            "empty",
            "busy",
            "disabled",
            "single",
            "worst-case",
            "worst-case-list",
        ];

        public async Task EnterAsync(string state)
        {
            Apply(state);
            for (Control? ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (ancestor is ScrollViewer page)
                {
                    page.ScrollIntoView(_grid);
                    break;
                }
            }

            if (!CaptureHarness.IsActive || Window.MainWindow is not { } window)
                return;

            // A capture's window is hidden and paints only when asked. This paint realises the cells; after the wait
            // the capture's own paint asks for their thumbnails, which this page's loader answers at once.
            window.CaptureClient(out _, out _);
            await Task.Delay(RequestWait);
        }

        public Task LeaveAsync()
        {
            Apply("grid");
            return Task.CompletedTask;
        }

        private void Apply(string state)
        {
            Window.MainWindow?.SetFocus(null);
            _dataset = state switch
            {
                "failed" => Dataset.Partial,
                "glyphs" or "glyphs-list" => Dataset.Mixed,
                "worst-case" or "worst-case-list" => Dataset.WorstCase,
                _ => Dataset.Sample,
            };
            bool list = state is "list" or "glyphs-list" or "worst-case-list";
            bool multiple = state is "selected" or "disabled";
            _grid.Enabled = state != "disabled";
            _grid.IsBusy = state == "busy";
            _grid.ClearSelection();
            _grid.SelectionMode = multiple ? ListSelectionMode.Multiple : ListSelectionMode.One;
            _grid.ItemCount = state switch
            {
                "empty" => 0,
                "single" => 1,
                _ when _dataset == Dataset.WorstCase => WorstCaseAssets.Count,
                _ => SampleAssets.Count,
            };
            _grid.View = list ? ThumbnailGridView.List : ThumbnailGridView.Grid;
            _grid.ThumbnailSize = state switch
            {
                "small" => 48,
                "large" => 256,
                _ => 128,
            };
            _viewSwitch.SelectedIndex = list ? 1 : 0;
            _sizeSlider.Value = _grid.ThumbnailSize;
            _sizeSlider.Enabled = !list;
            _multiple.IsChecked = multiple;
            _grid.Reload();
            _grid.ScrollToTop();

            if (state is "selected" or "disabled")
                _grid.SelectRange(2, 5);
            if (state == "selected")
                Window.MainWindow?.SetFocus(_grid, focusVisible: true);
            ShowStatus();
        }

        private void ShowStatus()
        {
            string current = _grid.CurrentIndex >= 0 ? $", current {ItemName(_grid.CurrentIndex)}" : "";
            _status.Text = $"{_grid.ItemCount:N0} items, {_grid.SelectedCount:N0} selected{current}";
        }

        private string ItemName(int index) =>
            _dataset switch
            {
                Dataset.WorstCase => WorstCaseAssets.Name(index),
                Dataset.Mixed => SampleAssets.MixedName(index),
                _ => SampleAssets.Name(index),
            };

        private string? Detail(int index) =>
            _dataset switch
            {
                Dataset.WorstCase => WorstCaseAssets.Detail(index),
                Dataset.Mixed => SampleAssets.MixedDetail(index),
                _ => SampleAssets.Detail(index),
            };

        private IconKind? Glyph(int index) => _dataset == Dataset.Mixed ? SampleAssets.Glyph(index) : null;

        private Task<ThumbnailResult> Load(int index, int size, CancellationToken token) =>
            _dataset switch
            {
                Dataset.Partial => SampleAssets.LoadPartial(index, size, token),
                Dataset.WorstCase => WorstCaseAssets.Load(index, size, token),
                _ => Task.FromResult(SampleAssets.Render(index, size)),
            };
    }

    /// <summary>Drawn stand-ins for a project's images: a name, a natural size and a picture per index.</summary>
    private static class SampleAssets
    {
        public const int Count = 240;

        private static readonly string[] Subjects =
        [
            "hero",
            "slime",
            "tileset",
            "portrait",
            "frame",
            "tree",
            "coin",
            "torch",
            "banner",
            "crate",
            "cloud",
            "rune",
        ];
        private static readonly string[] Poses = ["idle", "walk", "attack", "hit", "atlas"];
        private static readonly (int Width, int Height)[] Sizes =
        [
            (512, 512),
            (512, 256),
            (256, 512),
            (384, 384),
            (64, 64),
            (640, 360),
            (32, 32),
        ];
        private static readonly string[] Failures =
        [
            "The file is not a valid PNG image.",
            "The image is larger than the 16,384 pixel limit.",
            "Access to the file was denied.",
        ];

        public static string Name(int index) =>
            $"{Subjects[index % Subjects.Length]}_{Poses[index / Subjects.Length % Poses.Length]}_{index:D4}.png";

        public static string Detail(int index)
        {
            var (width, height) = Sizes[index % Sizes.Length];
            return $"{width} × {height}";
        }

        /// <summary>Of every four items one is a picture, one a model, one a sound and one any other file.</summary>
        public static IconKind? Glyph(int index) =>
            (index % 4) switch
            {
                1 => IconKind.Box,
                2 => IconKind.Music,
                3 => IconKind.File,
                _ => null,
            };

        public static string MixedName(int index) =>
            Path.ChangeExtension(
                Name(index),
                (index % 4) switch
                {
                    1 => ".glb",
                    2 => ".ogg",
                    3 => ".json",
                    _ => ".png",
                }
            );

        public static string MixedDetail(int index) => Glyph(index) is null ? Detail(index) : $"{12 + index * 37 % 900} KB";

        public static ThumbnailResult Render(int index, int size)
        {
            var (width, height) = Sizes[index % Sizes.Length];
            return new ThumbnailResult { Pixels = Draw(index, index % 3, width, height, size) };
        }

        /// <summary>Every fourth item fails and every fourth stays pending, among loaded ones.</summary>
        public static Task<ThumbnailResult> LoadPartial(int index, int size, CancellationToken token) =>
            (index % 4) switch
            {
                1 => Task.FromResult(new ThumbnailResult { FailureReason = Failures[index / 4 % Failures.Length] }),
                3 => Pending(token),
                _ => Task.FromResult(Render(index, size)),
            };

        /// <summary>A load that ends only when the grid cancels it.</summary>
        public static Task<ThumbnailResult> Pending(CancellationToken token)
        {
            var pending = new TaskCompletionSource<ThumbnailResult>();
            token.Register(() => pending.TrySetCanceled(token));
            return pending.Task;
        }

        /// <summary>
        /// A picture of the natural size scaled down to fit <paramref name="maxDimension"/>, never up: a shaded disc on
        /// a transparent ground (0), a tile sheet (1) or a backdrop (2).
        /// </summary>
        public static PixelBuffer Draw(int seed, int pattern, int naturalWidth, int naturalHeight, int maxDimension)
        {
            double scale = Math.Min(1.0, (double)maxDimension / Math.Max(naturalWidth, naturalHeight));
            int width = Math.Max(1, (int)Math.Round(naturalWidth * scale));
            int height = Math.Max(1, (int)Math.Round(naturalHeight * scale));
            var (red, green, blue) = Hue(seed * 47 % 360);
            float disc = Math.Min(width, height) * 0.42f;
            int square = Math.Max(1, Math.Min(width, height) / 4);

            var pixels = PixelBuffer.Allocate(width, height, AssetPreview.Format);
            for (int y = 0; y < height; y++)
            {
                Span<byte> row = pixels.GetRow(0, y);
                for (int x = 0; x < width; x++)
                {
                    float shade;
                    float alpha = 1f;
                    if (pattern == 0)
                    {
                        float dx = x + 0.5f - width / 2f;
                        float dy = y + 0.5f - height / 2f;
                        float distance = MathF.Sqrt(dx * dx + dy * dy);
                        alpha = Math.Clamp(disc - distance + 0.5f, 0f, 1f);
                        shade = 1f - 0.5f * Math.Min(1f, distance / Math.Max(disc, 1f));
                    }
                    else if (pattern == 1)
                    {
                        shade = ((x / square + y / square) & 1) == 0 ? 1f : 0.6f;
                    }
                    else
                    {
                        shade = 1f - 0.6f * y / height;
                    }

                    // AssetPreview.Format is premultiplied BGRA.
                    float level = shade * alpha;
                    row[x * 4] = (byte)(blue * level);
                    row[x * 4 + 1] = (byte)(green * level);
                    row[x * 4 + 2] = (byte)(red * level);
                    row[x * 4 + 3] = (byte)(255f * alpha);
                }
            }

            return pixels;
        }

        private static (float Red, float Green, float Blue) Hue(int degrees)
        {
            const float Low = 100f;
            const float High = 230f;
            float sector = degrees / 60f;
            float rising = Low + (High - Low) * (sector - MathF.Floor(sector));
            float falling = High + Low - rising;
            return (int)sector switch
            {
                0 => (High, rising, Low),
                1 => (falling, High, Low),
                2 => (Low, High, rising),
                3 => (Low, falling, High),
                4 => (rising, Low, High),
                _ => (High, Low, falling),
            };
        }
    }

    /// <summary>
    /// The data the proof is taken with: 150,000 items whose first ones are a 180-character unbroken name, right-to-left
    /// and emoji names, a 1 by 1 image, two extreme aspects, a failure and a load that never ends.
    /// </summary>
    private static class WorstCaseAssets
    {
        public const int Count = 150_000;

        private static readonly string[] Names =
        [
            string.Concat(Enumerable.Repeat("long_asset_name_", 11)) + ".png",
            // Arabic, then Hebrew: both read right to left.
            "صورة_الخلفية.png",
            "תמונת_רקע.png",
            // A tree, a fire and a mage joined from three code points.
            "\U0001F332\U0001F525 forest \U0001F9D9‍♂️.png",
            "pixel_1x1.png",
            "strip_2048x2.png",
            "column_2x2048.png",
            "corrupt_header.png",
            "still_decoding.png",
        ];

        private static readonly string?[] Details =
        [
            "16384 × 16384, 1.07 GB, modified 2026-12-09 14:32",
            "512 × 512",
            "512 × 512",
            "512 × 512",
            "1 × 1",
            "2048 × 2",
            "2 × 2048",
            null,
            null,
        ];

        public static string Name(int index) => index < Names.Length ? Names[index] : SampleAssets.Name(index);

        public static string? Detail(int index) => index < Details.Length ? Details[index] : SampleAssets.Detail(index);

        public static Task<ThumbnailResult> Load(int index, int size, CancellationToken token) =>
            index switch
            {
                4 => Drawn(index, 1, 1, size),
                5 => Drawn(index, 2048, 2, size),
                6 => Drawn(index, 2, 2048, size),
                7 => Task.FromResult(new ThumbnailResult { FailureReason = "The file is not a valid PNG image." }),
                8 => SampleAssets.Pending(token),
                _ => Task.FromResult(SampleAssets.Render(index, size)),
            };

        private static Task<ThumbnailResult> Drawn(int index, int width, int height, int size) =>
            Task.FromResult(new ThumbnailResult { Pixels = SampleAssets.Draw(index, 2, width, height, size) });
    }
}
