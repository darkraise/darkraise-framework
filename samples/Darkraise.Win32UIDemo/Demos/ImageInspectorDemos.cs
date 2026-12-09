namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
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
        View.ImageInspector().EmptyText("Select an image to inspect.")
        """;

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
        private readonly SegmentedControl _image = new();
        private readonly SegmentedControl _channel = new();
        private readonly SegmentedControl _backdrop = new();
        private readonly CheckBox _hideGrid = new() { Text = "Hide pixel grid" };
        private readonly CheckBox _showCuts = new() { Text = "Show cuts" };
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
                    Wrap(_channel, _backdrop, _hideGrid, _showCuts),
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
                        LabelOver("Empty", View.ImageInspector().EmptyText(EmptyText).Width(240).Height(160).Build())
                    )
                )
            );
        }

        public IReadOnlyList<string> States { get; } =
        ["fitted", "actual", "grid", "red", "alpha", "black", "empty", "no-readout", "animated", "regions", "worst-case"];

        public Task EnterAsync(string state)
        {
            _inspector.ShowReadout = true;
            _showCuts.IsChecked = false;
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
                    page.ScrollIntoView(_inspector);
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
        private void ShowCuts() =>
            _inspector.Regions =
                _showCuts.IsChecked && _inspector.HasImage ? Cells(_inspector.ImageWidth, _inspector.ImageHeight, 8, 5) : [];

        private void ShowStatus()
        {
            _play.Text = _inspector.IsPlaying ? "Pause" : "Play";
            foreach (Button button in _frameButtons)
                button.Enabled = _inspector.FrameCount > 1;
            _status.Text = _inspector.HasImage ? $"{_inspector.ZoomText}  ·  {_inspector.ReadoutText}" : "No image";
        }
    }
}
