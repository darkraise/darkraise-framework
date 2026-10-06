using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Editor.Dialogs;

/// <summary>
/// FR-UI-10. Pure: the clipboard probe arrives as a measured size, so the view-model never names
/// ClipboardService and the dialog stays headless-testable.
/// </summary>
public sealed class NewDocumentViewModel : ObservableObject
{
    private static readonly NewDocumentSpec Fallback = new(
        new SizeI(1920, 1080),
        72,
        ColorDepth.Bpc8,
        ColorProfileId.SRgb,
        BackgroundFill.White
    );

    private double _width;
    private double _height;
    private double _ppi;
    private SizeUnit _unit = SizeUnit.Pixels;
    private ColorDepth _depth;
    private ColorProfileId _profile;
    private BackgroundFill _background;

    public NewDocumentViewModel(NewDocumentSpec? lastUsed, SizeI? clipboardSize)
    {
        var presets = ImmutableArray.CreateBuilder<DocumentPreset>();
        if (clipboardSize is { } size)
            presets.Add(DocumentPresets.Clipboard(size));
        presets.AddRange(DocumentPresets.Standard);
        Presets = presets.ToImmutable();

        var seed = lastUsed ?? Fallback;
        _width = seed.Size.Width;
        _height = seed.Size.Height;
        _ppi = seed.Ppi;
        _depth = seed.Depth;
        _profile = seed.Profile;
        _background = seed.Background;
    }

    public ImmutableArray<DocumentPreset> Presets { get; }

    public ImmutableArray<ColorProfileId> Profiles { get; } =
    [ColorProfile.SRgb.Id, ColorProfile.AdobeRgbCompatible.Id, ColorProfile.DisplayP3.Id];

    // The dialog lists only the built-in profiles: ColorEngine can read an .icc file, but no UI offers
    // one here yet (doc 03).
    [SuppressMessage(
        "Performance",
        "CA1822:Mark members as static",
        Justification = "Bindable view-model surface the dialog reads off the instance alongside "
            + "Profiles; it becomes real instance state once the dialog offers loading an .icc file."
    )]
    public bool CanLoadIccProfile => false;

    public double Width
    {
        get => _width;
        set
        {
            if (Set(ref _width, value))
                RaiseDerived();
        }
    }

    public double Height
    {
        get => _height;
        set
        {
            if (Set(ref _height, value))
                RaiseDerived();
        }
    }

    public double Ppi
    {
        get => _ppi;
        set
        {
            if (Set(ref _ppi, value))
                RaiseDerived();
        }
    }

    public SizeUnit Unit
    {
        get => _unit;
        set
        {
            if (Set(ref _unit, value))
                RaiseDerived();
        }
    }

    public ColorDepth Depth
    {
        get => _depth;
        set => Set(ref _depth, value);
    }

    public ColorProfileId Profile
    {
        get => _profile;
        set => Set(ref _profile, value);
    }

    public BackgroundFill Background
    {
        get => _background;
        set => Set(ref _background, value);
    }

    public SizeI PixelSize => new(ToPixels(Width, Unit, Ppi), ToPixels(Height, Unit, Ppi));

    public string? ValidationMessage
    {
        get
        {
            try
            {
                DocumentLimits.Validate(PixelSize);
                return null;
            }
            catch (DocumentLimitException ex)
            {
                // The engine owns the limits and CreateAsync re-validates; this is inline feedback only.
                return ex.Message;
            }
        }
    }

    public bool CanCreate => ValidationMessage is null;

    public void SelectPreset(DocumentPreset preset)
    {
        ArgumentNullException.ThrowIfNull(preset);
        Unit = SizeUnit.Pixels;
        Ppi = preset.Ppi;
        Width = preset.Size.Width;
        Height = preset.Size.Height;
    }

    public NewDocumentSpec CreateSpec() => new(PixelSize, Ppi, Depth, Profile, Background);

    private static int ToPixels(double value, SizeUnit unit, double ppi) =>
        unit switch
        {
            SizeUnit.Pixels => (int)Math.Round(value),
            SizeUnit.Inches => (int)Math.Round(value * ppi),
            SizeUnit.Centimeters => (int)Math.Round(value * ppi / 2.54),
            _ => throw new ArgumentOutOfRangeException(nameof(unit), unit, null),
        };

    private void RaiseDerived()
    {
        Raise(nameof(PixelSize));
        Raise(nameof(ValidationMessage));
        Raise(nameof(CanCreate));
    }
}
