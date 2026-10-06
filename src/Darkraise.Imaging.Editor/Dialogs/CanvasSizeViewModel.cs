using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Transforms.Commands;

namespace Darkraise.Imaging.Editor.Dialogs;

/// <summary>
/// Canvas Size (doc 08 §Canvas Size, FR-XFRM-03): pure re-anchoring, never resampling —
/// <see cref="ResizeCanvasCommand"/> owns every pixel of that behaviour. This view-model only holds the
/// three fields OK needs to build one: the new pixel size, which of the 3x3 grid anchors keeps the old
/// content in place, and an optional extension colour for the newly exposed band.
/// </summary>
public sealed class CanvasSizeViewModel : ObservableObject
{
    private int _width;
    private int _height;
    private CanvasAnchor _anchor = CanvasAnchor.Center;
    private bool _fillExtension;
    private ColorRgba _extensionColor = new(255, 255, 255, 255);

    public CanvasSizeViewModel(int currentWidth, int currentHeight)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(currentWidth, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(currentHeight, 1);
        _width = currentWidth;
        _height = currentHeight;
    }

    public int Width
    {
        get => _width;
        set
        {
            if (Set(ref _width, value))
                RaiseDerived();
        }
    }

    public int Height
    {
        get => _height;
        set
        {
            if (Set(ref _height, value))
                RaiseDerived();
        }
    }

    public CanvasAnchor Anchor
    {
        get => _anchor;
        set => Set(ref _anchor, value);
    }

    /// <summary>
    /// The user's consent to extend the opaque bottom layer into the newly exposed band with
    /// <see cref="ExtensionColor"/>, rather than leaving it transparent. Mirrors
    /// <see cref="ResizeCanvasCommand"/>'s own nullable convention: off is exactly a <see langword="null"/>
    /// extension colour, not a colour the caller happens not to want.
    /// </summary>
    public bool FillExtension
    {
        get => _fillExtension;
        set => Set(ref _fillExtension, value);
    }

    public ColorRgba ExtensionColor
    {
        get => _extensionColor;
        set => Set(ref _extensionColor, value);
    }

    public SizeI NewSize => new(_width, _height);

    public ColorRgba? EffectiveExtensionColor => _fillExtension ? _extensionColor : null;

    /// <summary>Inline feedback for the engine's canvas limits, mirroring NewDocumentViewModel.</summary>
    public string? ValidationMessage
    {
        get
        {
            try
            {
                DocumentLimits.Validate(NewSize);
                return null;
            }
            catch (DocumentLimitException ex)
            {
                // The engine owns the limits and ResizeCanvasCommand re-validates; this is feedback only.
                return ex.Message;
            }
        }
    }

    public bool CanApply => ValidationMessage is null;

    public ResizeCanvasCommand BuildCommand() => new(NewSize, Anchor, EffectiveExtensionColor);

    private void RaiseDerived()
    {
        Raise(nameof(NewSize));
        Raise(nameof(ValidationMessage));
        Raise(nameof(CanApply));
    }
}
