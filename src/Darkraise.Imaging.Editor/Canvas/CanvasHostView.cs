using System.Globalization;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Canvas;

/// <summary>
/// The canvas with a layer above it for floating chrome (spec §5.6): the zoom capsule, the context bar, the progress
/// capsule. The host fills both children to its bounds and adds the overlay last, so the overlay paints and hit-tests
/// above the canvas. The overlay has no background and is not hit-visible itself: the hit test skips it, still reaches
/// its children, and keeps scanning the siblings below, so a press on its empty area lands on the canvas.
/// </summary>
public sealed class CanvasHostView : Panel
{
    public CanvasHostView(CanvasControl canvas)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        Name = "canvas-host";
        Canvas = canvas;
        OverlayLayout = new CanvasLayout();
        Overlay = new Panel
        {
            Name = "canvas-overlay",
            Layout = OverlayLayout,
            IsHitTestVisible = false,
        };
        Add(canvas);
        Add(Overlay);
    }

    public CanvasControl Canvas { get; }

    /// <summary>The floating layer above the canvas. A piece added here is placed with <see cref="OverlayLayout"/>.</summary>
    public Panel Overlay { get; }

    /// <summary>The overlay's layout: each piece anchored to the edges it names, at its desired size.</summary>
    public CanvasLayout OverlayLayout { get; }

    /// <summary>
    /// Raised after an arrange gives the host a new size, with the canvas and the overlay already laid out at it. The
    /// canvas's own resize signal is no substitute while it is hidden: a hidden child is not arranged.
    /// </summary>
    internal event Action? Resized;

    public override void ArrangeOverride(Rectangle bounds)
    {
        var resized = bounds.Width != Width || bounds.Height != Height;
        base.ArrangeOverride(bounds);
        if (resized)
            Resized?.Invoke();
    }
}

/// <summary>
/// Zoom out, the zoom percentage, zoom in, Fit and 1:1, floating at the canvas's bottom right (spec §5.6): square
/// buttons on a translucent plate of the theme's overlay surface.
/// </summary>
public sealed class ZoomCapsule : Panel
{
    /// <summary>90 %: the picture shows faintly through, the controls stay legible over any of it.</summary>
    private const byte PlateAlpha = 0xE6;

    // Label.HAlign takes DrawText's alignment: 0 near, 1 center, 2 far.
    private const int CenterAligned = 1;

    private readonly Label _percent;
    private double _zoomPercent = 100;

    public ZoomCapsule(Action zoomOut, Action zoomIn, Action fit, Action actualPixels)
    {
        ArgumentNullException.ThrowIfNull(zoomOut);
        ArgumentNullException.ThrowIfNull(zoomIn);
        ArgumentNullException.ThrowIfNull(fit);
        ArgumentNullException.ThrowIfNull(actualPixels);
        var tokens = Tokens;
        Name = "zoom-capsule";
        Layout = new StackLayout(Orientation.Horizontal, tokens.SpacingXs) { Align = StackAlign.Center };
        Padding = new Padding(tokens.SpacingXs);
        ShowBorder = true;
        ApplyPlate();

        ZoomOutButton = SquareButton("Zoom out", CommandId.ZoomOut, zoomOut, icon: IconKind.Minus);
        _percent = new Label
        {
            Text = Format(_zoomPercent),
            FontSizeKind = FontSize.Sm,
            HAlign = CenterAligned,
            Width = EditorMetrics.IconButton * 2,
        };
        ZoomInButton = SquareButton("Zoom in", CommandId.ZoomIn, zoomIn, icon: IconKind.Plus);
        FitButton = SquareButton("Fit on screen", CommandId.ZoomFit, fit, icon: IconKind.Maximize);
        ActualPixelsButton = SquareButton("Actual pixels", CommandId.ZoomActual, actualPixels, text: "1:1");

        Add(ZoomOutButton);
        Add(_percent);
        Add(ZoomInButton);
        Add(FitButton);
        Add(ActualPixelsButton);
    }

    public Button ZoomOutButton { get; }

    public Button ZoomInButton { get; }

    public Button FitButton { get; }

    public Button ActualPixelsButton { get; }

    /// <summary>The percentage shown, as <see cref="EditorStatus.ZoomPercent"/> reports it.</summary>
    public double ZoomPercent
    {
        get => _zoomPercent;
        set
        {
            _zoomPercent = value;
            _percent.Text = Format(value);
        }
    }

    /// <summary>One decimal below 100 %, where a tenth is a visible step; whole numbers above.</summary>
    public static string Format(double percent) =>
        percent.ToString(percent < 100 ? "0.#" : "0", CultureInfo.InvariantCulture) + "%";

    internal string PercentTextForTest => _percent.Text;

    protected override void OnThemeChanged()
    {
        base.OnThemeChanged();
        // A BackgroundColor is a fixed colour, so the plate is re-read from the new theme here.
        ApplyPlate();
    }

    private void ApplyPlate()
    {
        BackgroundColor = Tokens.SurfaceOverlay.WithAlpha(PlateAlpha);
        CornerRadius = Tokens.RadiusMd;
    }

    private static Button SquareButton(string tip, CommandId command, Action click, IconKind? icon = null, string text = "")
    {
        var button = new Button
        {
            Icon = icon,
            Text = text,
            IconSize = EditorMetrics.SmallGlyph,
            Size = ButtonSize.Sm,
            Width = EditorMetrics.IconButton,
            Height = EditorMetrics.IconButton,
            Variant = ButtonVariant.Ghost,
        };
        EditorTooltips.Command(button, command, tip);
        button.Click += click;
        return button;
    }
}
