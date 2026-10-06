using System.ComponentModel;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Panels;

public enum ColorWell : byte
{
    Foreground,
    Background,
}

/// <summary>
/// The Color panel's headless state (FR-UI-17). The foreground/background wells themselves live on the
/// tool rail (doc 12 §Color panel) over ToolColorState (H2-08); this panel is the editor and publishes
/// through ColorsChanged, so it depends on no tool-rail type. SyncFrom is the inbound direction
/// (eyedropper, tool-rail swap, preset load) and deliberately does not re-publish.
/// </summary>
public sealed class ColorPanelViewModel : ObservableObject
{
    public const int RecentCapacity = 12;

    private readonly List<ColorRgba> _recent = [];
    private ColorWell _activeWell;

    // Suppresses the auto-forward below while a method here is mutating both wells (or replaying an
    // inbound sync) as two separate ColorState calls, so the caller's own single explicit Publish —
    // or SyncFrom's deliberate silence — is what the outside world sees, not one raise per well.
    // Always set and cleared within the same synchronous call, never left straddling a suspension
    // point, so unlike a re-entrancy latch this cannot be observed half-toggled.
    private bool _suppressAutoPublish;

    public ColorPanelViewModel()
    {
        Foreground.SetFromRgb(0, 0, 0, 255);
        Background.SetFromRgb(255, 255, 255, 255);

        // ColorPanelView's controls — the HSV square, hue strip, alpha slider, RGB/HSL rows, hex
        // field — all mutate a ColorState instance DIRECTLY (Active.SetFromRgb and friends), with no
        // call back into this view-model. This is the one place that can still see every one of
        // those edits and publish for them, matching ColorPanelView's own _onActiveStateChanged,
        // which filters to Rgba for the identical reason: RaiseAll fires H/S/V/A/Rgba/Hex/Hsl for
        // every mutation, and Rgba is the one name guaranteed to appear exactly once per call.
        Foreground.PropertyChanged += OnWellChanged;
        Background.PropertyChanged += OnWellChanged;
    }

    public ColorState Foreground { get; } = new();
    public ColorState Background { get; } = new();

    public ColorWell ActiveWell
    {
        get => _activeWell;
        set
        {
            if (Set(ref _activeWell, value))
                Raise(nameof(Active));
        }
    }

    public ColorState Active => _activeWell == ColorWell.Foreground ? Foreground : Background;

    public IReadOnlyList<ColorRgba> Recent => _recent;

    /// <summary>Foreground then background; the shell forwards these into ToolColorState (H2-08).</summary>
    public event Action<ColorRgba, ColorRgba>? ColorsChanged;

    /// <summary>X: exchange the wells (doc 12 §Color panel).</summary>
    public void Swap()
    {
        var fore = Foreground.Rgba;
        var back = Background.Rgba;
        RunSuppressed(() =>
        {
            Foreground.SetFromRgb(back.R, back.G, back.B, back.A);
            Background.SetFromRgb(fore.R, fore.G, fore.B, fore.A);
        });
        Publish();
    }

    /// <summary>D: black foreground on white background.</summary>
    public void ResetToDefaults()
    {
        RunSuppressed(() =>
        {
            Foreground.SetFromRgb(0, 0, 0, 255);
            Background.SetFromRgb(255, 255, 255, 255);
        });
        Publish();
    }

    /// <summary>Applies an eyedropper result (doc 05 ColorSampler) to the active well.</summary>
    public void ApplySample(ColorRgba sampled)
    {
        RunSuppressed(() => Active.SetFromRgb(sampled.R, sampled.G, sampled.B, sampled.A));
        Publish();
    }

    /// <summary>
    /// Pushes the active well onto the recent-colours ring: most recent first, deduplicated. Called from
    /// the shell when a brush stroke COMMITS — the settle point FR-UI-17 needs and v0.5 shipped without,
    /// which is why the strip stayed empty however much you painted.
    /// </summary>
    public void CommitRecent()
    {
        var color = Active.Rgba;
        _recent.Remove(color);
        _recent.Insert(0, color);
        if (_recent.Count > RecentCapacity)
            _recent.RemoveRange(RecentCapacity, _recent.Count - RecentCapacity);
        Raise(nameof(Recent));
    }

    /// <summary>Inbound update from the tool rail. Silent by design: publishing here would loop.</summary>
    public void SyncFrom(ColorRgba foreground, ColorRgba background)
    {
        RunSuppressed(() =>
        {
            Foreground.SetFromRgb(foreground.R, foreground.G, foreground.B, foreground.A);
            Background.SetFromRgb(background.R, background.G, background.B, background.A);
        });
    }

    /// <summary>
    /// Runs a mutation that touches one or both wells with the auto-forward from
    /// <see cref="OnWellChanged"/> silenced, so a caller that mutates both wells (or wants no publish
    /// at all, per <see cref="SyncFrom"/>) controls the outcome instead of getting one raise per well.
    /// </summary>
    private void RunSuppressed(Action mutate)
    {
        _suppressAutoPublish = true;
        try
        {
            mutate();
        }
        finally
        {
            _suppressAutoPublish = false;
        }
    }

    /// <summary>Forwards a DIRECT edit on either well — every path through <see cref="ColorPanelView"/>'s
    /// own controls — into a single publish per edit, filtered to Rgba for the reason the constructor's
    /// remarks give.</summary>
    private void OnWellChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_suppressAutoPublish && e.PropertyName == nameof(ColorState.Rgba))
            Publish();
    }

    private void Publish() => ColorsChanged?.Invoke(Foreground.Rgba, Background.Rgba);
}
