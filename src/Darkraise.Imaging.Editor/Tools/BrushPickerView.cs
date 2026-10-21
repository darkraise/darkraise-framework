using System.ComponentModel;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>The built picker: its root for a popover, its binding, and its parts for tests.</summary>
internal sealed record BrushPicker(
    StackPanel Root,
    IDisposable Attachment,
    BrushStrokePreview Preview,
    ScrubField Size,
    ScrubField Hardness,
    IReadOnlyList<BrushTipSwatch> Presets
);

/// <summary>
/// The brush picker a right click opens at the cursor (spec §7.7): a stroke preview, Size and Hardness scrub
/// fields, and the round tip presets. It edits one tool's options in place, as the options strip does, so
/// nothing here is an undo step.
/// </summary>
internal static class BrushPickerView
{
    /// <summary>Hard round, then three softness steps.</summary>
    internal static readonly double[] PresetHardness = [1.0, 0.7, 0.4, 0.0];

    internal static readonly string[] PresetNames = ["Hard round", "Soft round 70%", "Soft round 40%", "Soft round 0%"];

    public static BrushPicker Build(BrushOptionsViewModel options)
    {
        ArgumentNullException.ThrowIfNull(options);

        var preview = new BrushStrokePreview(options);
        var size = new ScrubField
        {
            Name = "brush-size",
            Label = "Size",
            Unit = "px",
            Size = ScrubFieldSize.Md,
            Min = BrushOptionsViewModel.MinSize,
            Max = BrushOptionsViewModel.MaxSize,
            Step1 = 1,
            Value = options.Size,
        };
        var hardness = new ScrubField
        {
            Name = "brush-hardness",
            Label = "Hardness",
            Unit = "%",
            Size = ScrubFieldSize.Md,
            Min = 0,
            Max = 100,
            Step1 = 1,
            Value = options.Hardness * 100.0,
            Visible = options.SupportsHardness,
        };

        var presets = new List<BrushTipSwatch>();
        var presetRow = new Inline { Gap = StackGap.Sm, Visible = options.SupportsHardness };
        for (int i = 0; i < PresetHardness.Length; i++)
        {
            double preset = PresetHardness[i];
            var swatch = new BrushTipSwatch(options, preset, () => options.Hardness = preset)
            {
                Name = PresetNames[i],
                Visible = options.SupportsHardness,
            };
            presets.Add(swatch);
            presetRow.Add(swatch);
        }

        var root = new StackPanel { Gap = StackGap.Sm, Width = EditorMetrics.FlyoutWidth };
        root.Add(preview);
        root.Add(size);
        root.Add(hardness);
        root.Add(presetRow);

        bool syncing = false;

        void OnSizeChanged(double value)
        {
            if (!syncing)
                options.Size = value;
        }

        void OnHardnessChanged(double value)
        {
            if (!syncing)
                options.Hardness = value / 100.0;
        }

        void OnOptionsChanged(object? sender, PropertyChangedEventArgs e)
        {
            syncing = true;
            try
            {
                if (e.PropertyName == nameof(BrushOptionsViewModel.Size))
                    size.Value = options.Size;
                else if (e.PropertyName == nameof(BrushOptionsViewModel.Hardness))
                    hardness.Value = options.Hardness * 100.0;
            }
            finally
            {
                syncing = false;
            }
            preview.Invalidate();
            foreach (var swatch in presets)
                swatch.Invalidate();
        }

        size.ValueChanged += OnSizeChanged;
        hardness.ValueChanged += OnHardnessChanged;
        options.PropertyChanged += OnOptionsChanged;

        var attachment = new Detach(() =>
        {
            size.ValueChanged -= OnSizeChanged;
            hardness.ValueChanged -= OnHardnessChanged;
            options.PropertyChanged -= OnOptionsChanged;
        });
        return new BrushPicker(root, attachment, preview, size, hardness, presets);
    }

    private sealed class Detach(Action detach) : IDisposable
    {
        private Action? _detach = detach;

        public void Dispose() => Interlocked.Exchange(ref _detach, null)?.Invoke();
    }
}

/// <summary>
/// A short S-shaped stroke of dabs at the brush's size, capped to the strip's height, with each dab's hard core
/// drawn at the hardness fraction of its radius — the same reading the heads-up disc's ring gives.
/// </summary>
internal sealed class BrushStrokePreview : Control
{
    private const float EdgeInset = 2f;
    internal const byte HaloAlpha = 70;

    private readonly BrushOptionsViewModel _options;

    public BrushStrokePreview(BrushOptionsViewModel options)
    {
        _options = options;
        Height = EditorMetrics.TipPreview * 2;
        IsHitTestVisible = false;
    }

    internal readonly record struct Dab(float X, float Y, float Radius, float Core);

    internal static IReadOnlyList<Dab> Dabs(Rectangle area, double size, double hardness)
    {
        float maxRadius = area.Height / 2f - EdgeInset;
        if (maxRadius <= 0 || area.Width <= 0)
            return [];
        float radius = (float)Math.Clamp(size / 2.0, 1.0, maxRadius);
        float core = radius * (float)Math.Clamp(hardness, 0.0, 1.0);
        float swing = maxRadius - radius;
        float centreY = area.Y + area.Height / 2f;
        float spacing = MathF.Max(radius * 0.5f, 1f);
        var dabs = new List<Dab>();
        for (float x = area.X + radius; x <= area.Right - radius; x += spacing)
        {
            double t = (x - area.X) / area.Width;
            float y = centreY + (float)Math.Sin(t * Math.PI * 2) * swing;
            dabs.Add(new Dab(x, y, radius, core));
        }
        return dabs;
    }

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => PaintForTest(ctx, contentArea);

    internal void PaintForTest(IDrawingContext ctx, Rectangle contentArea)
    {
        var ink = Tokens.Foreground;
        double opacity = _options.SupportsOpacityAndFlow ? _options.Opacity : 1.0;
        var halo = ink.WithAlpha((byte)(HaloAlpha * opacity));
        var coreInk = ink.WithAlpha((byte)(255 * opacity));
        foreach (var dab in Dabs(contentArea, _options.Size, _options.SupportsHardness ? _options.Hardness : 1.0))
        {
            ctx.FillEllipse(dab.X - dab.Radius, dab.Y - dab.Radius, dab.Radius * 2, dab.Radius * 2, halo);
            if (dab.Core >= 0.5f)
                ctx.FillEllipse(dab.X - dab.Core, dab.Y - dab.Core, dab.Core * 2, dab.Core * 2, coreInk);
        }
    }
}

/// <summary>One round tip preset: a square swatch showing the tip's softness, ringed while it is the one in use.</summary>
internal sealed class BrushTipSwatch : Control
{
    private const double MatchTolerance = 0.005;

    // Keeps the disc clear of the 2 px focus ring drawn along the swatch's edge.
    private const float DiscInset = 3f;

    private readonly BrushOptionsViewModel _options;
    private readonly double _hardness;
    private readonly Action _apply;

    public BrushTipSwatch(BrushOptionsViewModel options, double hardness, Action apply)
    {
        _options = options;
        _hardness = hardness;
        _apply = apply;
        Width = EditorMetrics.IconButton;
        Height = EditorMetrics.IconButton;
        Focusable = true;
        Cursor = CursorType.Hand;
    }

    protected override bool ActivatesOnEnter => true;

    protected override bool ActivatesOnSpace => true;

    protected override void OnClick()
    {
        base.OnClick();
        _apply();
    }

    internal void ClickForTest() => OnClick();

    protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea) => PaintForTest(ctx, contentArea);

    internal void PaintForTest(IDrawingContext ctx, Rectangle contentArea)
    {
        float radius = MathF.Min(contentArea.Width, contentArea.Height) / 2f - DiscInset;
        if (radius <= 0)
            return;
        float cx = contentArea.X + contentArea.Width / 2f;
        float cy = contentArea.Y + contentArea.Height / 2f;
        var ink = Tokens.Foreground;
        ctx.FillEllipse(cx - radius, cy - radius, radius * 2, radius * 2, ink.WithAlpha(BrushStrokePreview.HaloAlpha));
        float core = radius * (float)_hardness;
        if (core >= 0.5f)
            ctx.FillEllipse(cx - core, cy - core, core * 2, core * 2, ink);

        bool current = Math.Abs(_options.Hardness - _hardness) < MatchTolerance;
        if (IsFocusVisible)
            ctx.DrawRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Tokens.BorderFocus, 2f);
        else if (current)
            ctx.DrawRectangle(contentArea.X, contentArea.Y, contentArea.Width, contentArea.Height, Tokens.Primary.Base, 1f);
    }
}
