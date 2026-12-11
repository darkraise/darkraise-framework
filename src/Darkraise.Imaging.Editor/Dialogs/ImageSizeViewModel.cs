using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Imaging.Transforms;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Editor.Dialogs;

/// <summary>
/// Image Size (doc 08). Pixel dimensions and PPI are the two independent values; inches and
/// centimetres are views over them through <see cref="UnitMath"/>. With <see cref="Resample"/> on,
/// editing a physical dimension changes pixels at the held PPI and editing the PPI holds the
/// physical size while the pixel count follows. With it off, no pixel may move at all: the pixel
/// setters refuse edits and the PPI absorbs every physical edit.
/// </summary>
public sealed class ImageSizeViewModel : ObservableObject
{
    private readonly int _originalWidth;
    private readonly int _originalHeight;
    private readonly double _originalPpi;

    private int _pixelWidth;
    private int _pixelHeight;
    private double _ppi;
    private double _aspect;
    private bool _resample = true;
    private bool _constrainProportions = true;

    // Bicubic is the general-purpose default for a whole-image resize that may go either way, and
    // matches what the crop tool already resamples with. ExportAsViewModel's Lanczos3 is a different
    // job: a one-way downscale of a delivery copy, where the extra sharpness is worth the ringing.
    private ResampleFilter _filter = ResampleFilter.Bicubic;

    public ImageSizeViewModel(int pixelWidth, int pixelHeight, double ppi)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(pixelHeight, 1);
        if (!double.IsFinite(ppi) || ppi <= 0)
            throw new ArgumentOutOfRangeException(nameof(ppi), ppi, "PPI must be a positive, finite value.");

        _originalWidth = _pixelWidth = pixelWidth;
        _originalHeight = _pixelHeight = pixelHeight;
        _originalPpi = _ppi = ppi;
        _aspect = (double)pixelWidth / pixelHeight;
    }

    public int PixelWidth
    {
        get => _pixelWidth;
        set => SetPixelWidth(value);
    }

    public int PixelHeight
    {
        get => _pixelHeight;
        set => SetPixelHeight(value);
    }

    /// <summary>
    /// Pixels per inch. With resampling on the physical size is held and the pixel count follows, so
    /// entry order does not change the result; with it off the pixels are held and the physical size
    /// moves.
    /// </summary>
    public double Ppi
    {
        get => _ppi;
        set
        {
            if (!IsUsable(value) || value == _ppi)
            {
                RaiseAll(); // a rejected or no-op edit must still snap a bound field back
                return;
            }
            if (_resample)
            {
                // Capture the physical size before _ppi moves, then drive both axes from it. Routing
                // through the pixel setters would apply constrain-proportions and clobber one axis.
                double w = WidthInches;
                double h = HeightInches;
                _ppi = value;
                _pixelWidth = ToPixels(UnitMath.UnitToPixels(w, MeasureUnit.Inches, _ppi));
                _pixelHeight = ToPixels(UnitMath.UnitToPixels(h, MeasureUnit.Inches, _ppi));
                // Both axes scaled by the same factor, so _aspect still holds.
            }
            else
            {
                _ppi = value;
            }
            RaiseAll();
        }
    }

    public double WidthInches
    {
        get => UnitMath.PixelsToUnit(_pixelWidth, MeasureUnit.Inches, _ppi);
        set => SetPhysical(value, MeasureUnit.Inches, horizontal: true);
    }

    public double HeightInches
    {
        get => UnitMath.PixelsToUnit(_pixelHeight, MeasureUnit.Inches, _ppi);
        set => SetPhysical(value, MeasureUnit.Inches, horizontal: false);
    }

    public double WidthCentimetres
    {
        get => UnitMath.PixelsToUnit(_pixelWidth, MeasureUnit.Centimeters, _ppi);
        set => SetPhysical(value, MeasureUnit.Centimeters, horizontal: true);
    }

    public double HeightCentimetres
    {
        get => UnitMath.PixelsToUnit(_pixelHeight, MeasureUnit.Centimeters, _ppi);
        set => SetPhysical(value, MeasureUnit.Centimeters, horizontal: false);
    }

    /// <summary>
    /// The user's consent to change pixels. Turning it off restores the original pixel dimensions, so pixel edits
    /// made while it was on cannot survive into a resample-off apply, and moves the PPI so the print size the dialog
    /// showed is the one it keeps.
    /// </summary>
    public bool Resample
    {
        get => _resample;
        set
        {
            if (!Set(ref _resample, value))
                return;
            if (!value)
            {
                double ppi = PpiKeepingShownWidth();
                _pixelWidth = _originalWidth;
                _pixelHeight = _originalHeight;
                _aspect = (double)_originalWidth / _originalHeight;
                _ppi = ppi;
                RaiseAll();
            }
        }
    }

    // A PPI that lands within half a pixel of the original is the original: a resampled PPI edit rounds its pixels,
    // and keeping the drift would leave a resolution command for an edit that changed nothing.
    private double PpiKeepingShownWidth()
    {
        double shownInches = UnitMath.PixelsToUnit(_pixelWidth, MeasureUnit.Inches, _ppi);
        if (ToPixels(UnitMath.UnitToPixels(shownInches, MeasureUnit.Inches, _originalPpi)) == _originalWidth)
            return _originalPpi;
        return _originalWidth / UnitMath.UnitToPixels(shownInches, MeasureUnit.Inches, 1.0);
    }

    public bool ConstrainProportions
    {
        get => _constrainProportions;
        set => Set(ref _constrainProportions, value);
    }

    public ResampleFilter Filter
    {
        get => _filter;
        set => Set(ref _filter, value);
    }

    public SizeI PixelSize => new(_pixelWidth, _pixelHeight);

    /// <summary>Inline feedback for the engine's canvas limits, mirroring NewDocumentViewModel.</summary>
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
                // The engine owns the limits and ResizeImageCommand re-validates; this is feedback only.
                return ex.Message;
            }
        }
    }

    public bool CanApply => ValidationMessage is null;

    /// <summary>
    /// The commands OK must execute, in order. Empty when nothing changed, so a no-op OK leaves no
    /// history entry. A combined pixel-and-PPI edit yields two commands (the engine has no composite),
    /// which the caller executes in sequence.
    /// </summary>
    public IReadOnlyList<DocumentCommand> BuildCommands()
    {
        var commands = new List<DocumentCommand>(2);
        if (_pixelWidth != _originalWidth || _pixelHeight != _originalHeight)
            commands.Add(new ResizeImageCommand(PixelSize, _filter));
        if (_ppi != _originalPpi)
            commands.Add(new SetPpiCommand(_ppi));
        return commands;
    }

    private void SetPixelWidth(int value)
    {
        // Resampling off means no pixel moves, whatever the caller asks for.
        if (!_resample || value < 1 || value == _pixelWidth)
        {
            RaiseAll();
            return;
        }
        _pixelWidth = value;
        if (_constrainProportions)
            _pixelHeight = Math.Max(1, ToPixels(value / _aspect));
        else
            _aspect = (double)_pixelWidth / _pixelHeight;
        RaiseAll();
    }

    private void SetPixelHeight(int value)
    {
        if (!_resample || value < 1 || value == _pixelHeight)
        {
            RaiseAll();
            return;
        }
        _pixelHeight = value;
        if (_constrainProportions)
            _pixelWidth = Math.Max(1, ToPixels(value * _aspect));
        else
            _aspect = (double)_pixelWidth / _pixelHeight;
        RaiseAll();
    }

    // The direction the whole dialog turns on: with resampling the physical size drives the pixel
    // count at the held PPI; without it the pixel count is untouchable and the PPI absorbs the edit.
    private void SetPhysical(double value, MeasureUnit unit, bool horizontal)
    {
        if (!IsUsable(value))
        {
            RaiseAll();
            return;
        }
        if (_resample)
        {
            int pixels = Math.Max(1, ToPixels(UnitMath.UnitToPixels(value, unit, _ppi)));
            if (horizontal)
                SetPixelWidth(pixels);
            else
                SetPixelHeight(pixels);
            return;
        }
        int held = horizontal ? _pixelWidth : _pixelHeight;
        Ppi = held / UnitMath.UnitToPixels(value, unit, 1.0);
    }

    private static bool IsUsable(double v) => double.IsFinite(v) && v > 0;

    // Whole pixels are reached only here, at the pixel boundary, so a physical round-trip through
    // inches and centimetres does not accumulate rounding drift.
    private static int ToPixels(double v) => (int)Math.Round(v, MidpointRounding.AwayFromZero);

    private void RaiseAll()
    {
        Raise(nameof(PixelWidth));
        Raise(nameof(PixelHeight));
        Raise(nameof(PixelSize));
        Raise(nameof(Ppi));
        Raise(nameof(WidthInches));
        Raise(nameof(HeightInches));
        Raise(nameof(WidthCentimetres));
        Raise(nameof(HeightCentimetres));
        Raise(nameof(ValidationMessage));
        Raise(nameof(CanApply));
    }
}
