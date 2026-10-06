using System.Collections.Immutable;
using Darkraise.Imaging.Editor;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Ops.Paint;
using Darkraise.Imaging.Primitives;
using GradientSpec = Darkraise.Imaging.Ops.Paint.GradientSpec;

namespace Darkraise.Imaging.Editor.Tools;

/// <summary>
/// The gradient tool's options strip (FR-TOOL-06).
///
/// <para><b>Where the colours come from.</b> With no authored stops the gradient runs foreground to
/// background — Photoshop's own default — resolved from the LIVE tool colours at drag time rather than
/// cached, because a person can change the foreground between two drags and expect the second to use
/// it. Opening the stop editor authors an explicit gradient, and from then on that is what draws.</para>
/// </summary>
public sealed class GradientOptionsViewModel : ToolOptionsViewModel
{
    private GradientShape _shape = GradientShape.Linear;
    private bool _reverse;
    private bool _dither = true;
    private double _opacity = 1.0;
    private GradientStopModel? _authored;

    public GradientShape Shape
    {
        get => _shape;
        set => Set(ref _shape, value);
    }

    public bool Reverse
    {
        get => _reverse;
        set => Set(ref _reverse, value);
    }

    /// <summary>
    /// On by default. FR-TOOL-06's acceptance is that gradients "show no visible banding on 8-bit sRGB
    /// thanks to dithering", so the setting that satisfies it should not have to be found first.
    /// </summary>
    public bool Dither
    {
        get => _dither;
        set => Set(ref _dither, value);
    }

    public double Opacity
    {
        get => _opacity;
        set => Set(ref _opacity, Math.Clamp(value, 0.0, 1.0));
    }

    /// <summary>
    /// The gradient the stop editor authored, or null for the foreground-to-background default. Null is
    /// a real state rather than a missing one — see the class remarks.
    /// </summary>
    public GradientStopModel? Authored
    {
        get => _authored;
        set => Set(ref _authored, value);
    }

    public bool HasAuthoredGradient => _authored is not null;

    /// <summary>What a drag should lay down, given the tool colours as they stand right now.</summary>
    public GradientSpec BuildSpec(ColorRgba foreground, ColorRgba background) =>
        _authored?.BuildSpec() ?? DefaultSpec(foreground, background);

    /// <summary>
    /// A two-stop opaque ramp. Midpoints are 0.5 — an even blend — which is what
    /// <c>GradientSampler</c> treats as no skew.
    /// </summary>
    public static GradientSpec DefaultSpec(ColorRgba from, ColorRgba to) =>
        new(
            [new ColorStop(0f, from, 0.5f), new ColorStop(1f, to, 0.5f)],
            ImmutableArray<AlphaStop>.Empty
        );

    public override void Load(ToolOptionsSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var stored = settings.Gradient;
        Shape = stored.Shape;
        Reverse = stored.Reverse;
        Dither = stored.Dither;
        Opacity = stored.Opacity;

        // Fewer than two stops is not a gradient, and it is also what an untouched settings file holds,
        // so both cases resolve to the same answer: no authored gradient, use the tool colours.
        if (stored.ColorStops.Length < GradientStopTrack<ColorRgba>.MinStops)
        {
            Authored = null;
            return;
        }

        var first = stored.ColorStops[0];
        var last = stored.ColorStops[^1];
        var model = new GradientStopModel(
            new ColorRgba(first.R, first.G, first.B, first.A),
            new ColorRgba(last.R, last.G, last.B, last.A)
        );
        model.Colors.Reset(
            stored.ColorStops.Select(s =>
                (s.Position, new ColorRgba(s.R, s.G, s.B, s.A), s.Midpoint)
            )
        );
        if (stored.AlphaStops.Length >= GradientStopTrack<double>.MinStops)
            model.Alphas.Reset(stored.AlphaStops.Select(s => (s.Position, s.Alpha, s.Midpoint)));
        Authored = model;
    }

    public override void Persist(IEditorSettingsStore prefs)
    {
        ArgumentNullException.ThrowIfNull(prefs);
        var colors = ImmutableArray<GradientColorStopSetting>.Empty;
        var alphas = ImmutableArray<GradientAlphaStopSetting>.Empty;
        if (_authored is { } model)
        {
            colors =
            [
                .. model.Colors.Stops.Select(s => new GradientColorStopSetting(
                    s.Position,
                    s.Value.R,
                    s.Value.G,
                    s.Value.B,
                    s.Value.A,
                    s.Midpoint
                )),
            ];
            alphas =
            [
                .. model.Alphas.Stops.Select(s => new GradientAlphaStopSetting(
                    s.Position,
                    s.Value,
                    s.Midpoint
                )),
            ];
        }

        prefs.Update(s =>
            s with
            {
                ToolOptions = s.ToolOptions with
                {
                    Gradient = new GradientOptions(Shape, Reverse, Dither, Opacity, colors, alphas),
                },
            }
        );
    }
}
