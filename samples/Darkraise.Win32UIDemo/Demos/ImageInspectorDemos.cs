namespace Darkraise.Win32UIDemo.Demos;

using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Imaging;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class ImageInspectorDemos
{
    private const string EmptyText = "Select an image to inspect.";
    private const int StillWidth = 640;
    private const int StillHeight = 400;
    private const int FrameSide = 64;
    private const int StripWidth = 8192;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "ImageInspector",
            IconKind.Image,
            () =>
                Page(
                    "ImageInspector",
                    "Shows one image for inspection. The wheel zooms about the pointer and a drag pans; + and - zoom, "
                        + "0 fits, 1 shows actual size, the arrows pan, Space plays or pauses and . and , step a frame.",
                    new ImageInspectorPage()
                )
        );
    }

    private const string PlaygroundCode = """
        var inspector = View.ImageInspector()
            .EmptyText("Select an image to inspect.")
            .Height(336)
            .Build();
        inspector.SetImage(pixels, width, height);             // premultiplied BGRA8, top-down
        inspector.SetFrames(frames, width, height, loopCount);  // an animated image starts playing

        fit.Click += inspector.ZoomToFit;
        actual.Click += inspector.ZoomToActualSize;
        channel.SelectionChanged += index => inspector.Channel = (ImageChannel)index;
        inspector.ViewChanged += (_, _) => zoom.Text = inspector.ZoomText;
        inspector.PointerPixelChanged += (_, _) => status.Text = inspector.ReadoutText;
        """;

    private const string OptionsCode = """
        View.ImageInspector().Image(pixels, width, height).Channel(ImageChannel.Red)
        View.ImageInspector().Image(pixels, width, height).Channel(ImageChannel.Alpha)
        View.ImageInspector().Image(pixels, width, height).Backdrop(ImageBackdrop.Black)
        View.ImageInspector().Image(pixels, width, height).ShowReadout(false)
        View.ImageInspector().Image(pixels, width, height).Regions([new RectI(0, 0, 40, 50), new RectI(40, 0, 40, 50)])
        View.ImageInspector().Image(pixels, width, height).Regions(cells)
            .Guides([.. cells.Select(c => new RegionGuide(c) { Pivot = new PointD(c.X + (c.Width / 2.0), c.Bottom), BorderLeft = 8, BorderTop = 8, BorderRight = 8, BorderBottom = 8 })])
        View.ImageInspector().EmptyText("Select an image to inspect.")
        """;

    private const string VectorCode = """
        using var rasterizer = Direct2DSvgRasterizer.TryCreate();   // null before Windows 10 1703
        SvgDocumentInfo info = SvgDocument.Read(svg);
        using PixelBuffer base = rasterizer.Rasterize(svg, info, SvgRasterRequest.Whole(info, 4096));
        inspector.SetImage(Rows(base), base.Width, base.Height);

        // Once the view rests, draw what is visible again at the scale shown.
        inspector.ViewChanged += (_, _) =>
        {
            RectD part = inspector.VisibleImageRect;
            int width = (int)Math.Ceiling(part.Width * inspector.Scale);
            int height = (int)Math.Ceiling(part.Height * inspector.Scale);
            using PixelBuffer detail = rasterizer.Rasterize(svg, info, new SvgRasterRequest(part, width, height));
            inspector.SetDetail(Rows(detail), width, height, part);
        };
        """;

    // A 24 by 24 icon: shapes and a gradient, which zoomed in stay sharp only when drawn again at the scale shown.
    private static readonly byte[] VectorIcon = Encoding.UTF8.GetBytes(
        """
        <svg xmlns="http://www.w3.org/2000/svg" width="24" height="24" viewBox="0 0 24 24">
          <defs>
            <linearGradient id="g" x1="0" y1="0" x2="1" y2="1">
              <stop offset="0" stop-color="#38bdf8"/><stop offset="1" stop-color="#6366f1"/>
            </linearGradient>
          </defs>
          <rect x="2" y="2" width="20" height="20" rx="5" fill="url(#g)"/>
          <circle cx="12" cy="12" r="5" fill="none" stroke="#ffffff" stroke-width="1.5"/>
          <path d="M12 4.5v3M12 16.5v3M4.5 12h3M16.5 12h3" stroke="#ffffff" stroke-width="1.5" stroke-linecap="round"/>
        </svg>
        """
    );

    // One for the demo's life: the page is built again each time it is shown.
    private static readonly Lazy<Direct2DSvgRasterizer?> Rasterizer = new(Direct2DSvgRasterizer.TryCreate);

    private static byte[] Rows(PixelBuffer buffer)
    {
        int rowBytes = buffer.Width * 4;
        byte[] rows = new byte[rowBytes * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y)[..rowBytes].CopyTo(rows.AsSpan(y * rowBytes, rowBytes));
        return rows;
    }

    /// <summary>
    /// An inspector showing <see cref="VectorIcon"/> at 1600%, drawn again at the zoom shown; without Direct2D's SVG
    /// renderer it says so instead.
    /// </summary>
    private static Control VectorDetail()
    {
        var inspector = View.ImageInspector().Width(480).Height(240).EmptyText("Direct2D has no SVG renderer here.").Build();
        Direct2DSvgRasterizer? rasterizer = Rasterizer.Value;
        if (rasterizer is null)
            return inspector;

        SvgDocumentInfo info = SvgDocument.Read(VectorIcon);
        using (PixelBuffer whole = rasterizer.Rasterize(VectorIcon, info, SvgRasterRequest.Whole(info, 4096)))
            inspector.SetImage(Rows(whole), whole.Width, whole.Height);
        inspector.ViewChanged += (_, _) =>
        {
            RectD part = inspector.VisibleImageRect;
            int width = (int)Math.Ceiling(part.Width * inspector.Scale);
            int height = (int)Math.Ceiling(part.Height * inspector.Scale);
            if (width <= 0 || height <= 0 || inspector.Scale <= 1f)
            {
                inspector.ClearDetail();
                return;
            }

            using PixelBuffer detail = rasterizer.Rasterize(VectorIcon, info, new SvgRasterRequest(part, width, height));
            inspector.SetDetail(Rows(detail), width, height, part);
        };
        inspector.Scale = 16f;
        return inspector;
    }

    /// <summary>A colour ramp with a checker in its blue channel inside a soft-edged ellipse, so every channel differs.</summary>
    private static byte[] Still(int width, int height)
    {
        var pixels = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            float ny = height == 1 ? 0.5f : y / (float)(height - 1);
            for (int x = 0; x < width; x++)
            {
                float nx = width == 1 ? 0.5f : x / (float)(width - 1);
                float distance = MathF.Sqrt(MathF.Pow((nx - 0.5f) * 2f, 2f) + MathF.Pow((ny - 0.5f) * 2f, 2f));
                float alpha = Math.Clamp((1f - distance) / 0.2f, 0f, 1f);
                float blue = ((x / 8) + (y / 8)) % 2 == 0 ? 220f : 60f;
                int i = ((y * width) + x) * 4;
                pixels[i] = (byte)(blue * alpha);
                pixels[i + 1] = (byte)(255f * ny * alpha);
                pixels[i + 2] = (byte)(255f * nx * alpha);
                pixels[i + 3] = (byte)(255f * alpha);
            }
        }

        return pixels;
    }

    /// <summary>Twelve frames of a square crossing a transparent field.</summary>
    private static ImageInspectorFrame[] Animation()
    {
        const int Count = 12;
        const int Square = 16;
        var frames = new ImageInspectorFrame[Count];
        for (int frame = 0; frame < Count; frame++)
        {
            var pixels = new byte[FrameSide * FrameSide * 4];
            int left = frame * (FrameSide - Square) / (Count - 1);
            for (int y = (FrameSide - Square) / 2; y < (FrameSide + Square) / 2; y++)
            {
                for (int x = left; x < left + Square; x++)
                {
                    int i = ((y * FrameSide) + x) * 4;
                    pixels[i] = (byte)(40 + (frame * 18));
                    pixels[i + 1] = 160;
                    pixels[i + 2] = (byte)(240 - (frame * 18));
                    pixels[i + 3] = 255;
                }
            }

            frames[frame] = new ImageInspectorFrame(pixels, TimeSpan.FromMilliseconds(80));
        }

        return frames;
    }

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

    /// <summary>The cells of a grid of <paramref name="columns"/> by <paramref name="rows"/> over the whole image.</summary>
    private static RectI[] Cells(int width, int height, int columns, int rows)
    {
        var cells = new RectI[columns * rows];
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < columns; column++)
                cells[(row * columns) + column] = new RectI(
                    column * width / columns,
                    row * height / rows,
                    width / columns,
                    height / rows
                );
        }

        return cells;
    }

    private static RegionGuide[] SpriteGuides(RectI[] cells) =>
        [
            .. cells.Select(cell => new RegionGuide(cell)
            {
                Pivot = new PointD(cell.X + (cell.Width / 2.0), cell.Bottom),
                BorderLeft = 8,
                BorderTop = 8,
                BorderRight = 8,
                BorderBottom = 8,
            }),
        ];

    private static ImageInspectorBuilder Sample() =>
        View.ImageInspector().Image(Still(160, 100), 160, 100).Width(240).Height(160);

    /// <summary>
    /// The page's playground inspector is what <c>tools/capture.sh --state</c> drives: one capture per state of the control.
    /// </summary>
    private sealed class ImageInspectorPage : LPC.StackPanel, ICaptureStates
    {
        // Short enough to stand whole in the demo's page area at 800 by 600.
        private const int PlaygroundHeight = 336;

        private readonly byte[] _still = Still(StillWidth, StillHeight);
        private readonly ImageInspectorFrame[] _animation = Animation();
        private readonly ImageInspector _inspector;
        private readonly Control _vector;
        private readonly SegmentedControl _image = new();
        private readonly SegmentedControl _channel = new();
        private readonly SegmentedControl _backdrop = new();
        private readonly CheckBox _hideGrid = new() { Text = "Hide pixel grid" };
        private readonly CheckBox _showCuts = new() { Text = "Show cuts" };
        private readonly CheckBox _showGuides = new() { Text = "Show guides" };
        private readonly Button _play;
        private readonly Button[] _frameButtons;
        private readonly Label _status = new() { TextColor = ThemeColor.Muted };

        public ImageInspectorPage()
        {
            Gap = LPC.StackGap.Lg;

            _inspector = View.ImageInspector().EmptyText(EmptyText).Height(PlaygroundHeight).Build();
            _inspector.ViewChanged += (_, _) => ShowStatus();
            _inspector.PointerPixelChanged += (_, _) => ShowStatus();
            _inspector.PlaybackChanged += (_, _) => ShowStatus();

            foreach (string name in new[] { "Still", "Animated", "None" })
                _image.Items.Add(name);
            foreach (string name in new[] { "RGBA", "R", "G", "B", "A" })
                _channel.Items.Add(name);
            foreach (string name in new[] { "Checkerboard", "Black", "White" })
                _backdrop.Items.Add(name);

            _image.SelectionChanged += ShowImage;
            _channel.SelectionChanged += index => _inspector.Channel = (ImageChannel)index;
            _backdrop.SelectionChanged += index =>
                _inspector.Backdrop = index switch
                {
                    1 => ImageBackdrop.Black,
                    2 => ImageBackdrop.White,
                    _ => ImageBackdrop.Checkerboard,
                };
            _hideGrid.CheckedChanged += hidden => _inspector.ShowPixelGrid = !hidden;
            _showCuts.CheckedChanged += _ => ShowCuts();
            _showGuides.CheckedChanged += _ => ShowCuts();

            Button fit = View.Button("Fit").Variant(ButtonVariant.Outline).OnClick(_inspector.ZoomToFit).Build();
            Button actual = View.Button("100%").Variant(ButtonVariant.Outline).OnClick(_inspector.ZoomToActualSize).Build();
            Button zoomOut = View.Button("Zoom out").Variant(ButtonVariant.Outline).OnClick(_inspector.ZoomOut).Build();
            Button zoomIn = View.Button("Zoom in").Variant(ButtonVariant.Outline).OnClick(_inspector.ZoomIn).Build();
            Button previous = View.Button("Previous frame")
                .Variant(ButtonVariant.Outline)
                .OnClick(() => _inspector.StepFrame(-1))
                .Build();
            _play = View.Button("Pause")
                .Variant(ButtonVariant.Outline)
                .OnClick(() => _inspector.IsPlaying = !_inspector.IsPlaying)
                .Build();
            Button next = View.Button("Next frame").Variant(ButtonVariant.Outline).OnClick(() => _inspector.StepFrame(1)).Build();
            _frameButtons = [previous, _play, next];

            _image.SelectedIndex = 0;
            _channel.SelectedIndex = 0;
            _backdrop.SelectedIndex = 0;
            ShowImage(0);
            ShowStatus();

            Add(
                Section(
                    "Playground",
                    PlaygroundCode,
                    Wrap(_image, fit, actual, zoomOut, zoomIn),
                    Wrap(_channel, _backdrop, _hideGrid, _showCuts, _showGuides),
                    Wrap(previous, _play, next),
                    _inspector,
                    _status
                )
            );
            Add(
                Section(
                    "Options and states",
                    OptionsCode,
                    Wrap(
                        LabelOver("Red channel", Sample().Channel(ImageChannel.Red).Build()),
                        LabelOver("Alpha channel", Sample().Channel(ImageChannel.Alpha).Build()),
                        LabelOver("Black backdrop", Sample().Backdrop(ImageBackdrop.Black).Build()),
                        LabelOver("No readout", Sample().ShowReadout(false).Build()),
                        LabelOver("Regions", Sample().Regions(Cells(160, 100, 4, 2)).Build()),
                        LabelOver(
                            "Guides",
                            Sample().Regions(Cells(160, 100, 2, 1)).Guides(SpriteGuides(Cells(160, 100, 2, 1))).Build()
                        ),
                        LabelOver("Empty", View.ImageInspector().EmptyText(EmptyText).Width(240).Height(160).Build())
                    )
                )
            );
            _vector = VectorDetail();
            Add(Section("Vector detail", VectorCode, LabelOver("A 24 × 24 SVG icon at 1600%", _vector)));
        }

        public IReadOnlyList<string> States { get; } =
        [
            "fitted",
            "actual",
            "grid",
            "red",
            "alpha",
            "black",
            "empty",
            "no-readout",
            "animated",
            "regions",
            "guides",
            "worst-case",
            "vector-detail",
        ];

        public Task EnterAsync(string state)
        {
            _inspector.ShowReadout = true;
            _showCuts.IsChecked = false;
            _showGuides.IsChecked = false;
            _channel.SelectedIndex = 0;
            _backdrop.SelectedIndex = 0;
            _image.SelectedIndex = 0;
            ShowImage(0);

            switch (state)
            {
                case "actual":
                    _inspector.ZoomToActualSize();
                    break;
                case "grid":
                    _inspector.Scale = 16f;
                    break;
                case "red":
                    _channel.SelectedIndex = 1;
                    break;
                case "alpha":
                    _channel.SelectedIndex = 4;
                    break;
                case "black":
                    _backdrop.SelectedIndex = 1;
                    break;
                case "empty":
                    _image.SelectedIndex = 2;
                    ShowImage(2);
                    break;
                case "no-readout":
                    _inspector.ShowReadout = false;
                    break;
                case "animated":
                    _image.SelectedIndex = 1;
                    ShowImage(1);
                    _inspector.IsPlaying = false;
                    _inspector.FrameIndex = 5;
                    _inspector.Scale = 4f;
                    break;
                case "regions":
                    _showCuts.IsChecked = true;
                    break;
                case "guides":
                    _showCuts.IsChecked = true;
                    _showGuides.IsChecked = true;
                    break;
                case "worst-case":
                    // The widest strip the page has: it fits at a few percent and is one pixel high, cut into
                    // 65,536 one-pixel regions far below the width that numbers them.
                    _inspector.SetImage(Still(StripWidth, 1), StripWidth, 1);
                    _inspector.Regions = Cells(StripWidth, 1, StripWidth, 1);
                    break;
            }

            ShowStatus();
            for (Control? ancestor = Parent; ancestor is not null; ancestor = ancestor.Parent)
            {
                if (ancestor is ScrollViewer page)
                {
                    page.ScrollIntoView(state == "vector-detail" ? _vector : _inspector);
                    break;
                }
            }

            return Task.CompletedTask;
        }

        private void ShowImage(int index)
        {
            switch (index)
            {
                case 0:
                    _inspector.SetImage(_still, StillWidth, StillHeight);
                    break;
                case 1:
                    _inspector.SetFrames(_animation, FrameSide, FrameSide);
                    break;
                default:
                    _inspector.ClearImage();
                    break;
            }

            ShowCuts();
        }

        /// <summary>The image shown cut into 8 by 5 cells: 80 pixels square on the still image.</summary>
        private void ShowCuts()
        {
            RectI[] cells = _inspector.HasImage ? Cells(_inspector.ImageWidth, _inspector.ImageHeight, 8, 5) : [];
            _inspector.Regions = _showCuts.IsChecked ? cells : [];
            _inspector.Guides = _showGuides.IsChecked ? SpriteGuides(cells) : [];
        }

        private void ShowStatus()
        {
            _play.Text = _inspector.IsPlaying ? "Pause" : "Play";
            foreach (Button button in _frameButtons)
                button.Enabled = _inspector.FrameCount > 1;
            _status.Text = _inspector.HasImage ? $"{_inspector.ZoomText}  ·  {_inspector.ReadoutText}" : "No image";
        }
    }
}
