using Darkraise.Imaging.Editor.Mvvm;
using Darkraise.Imaging.Editor.Ports;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Editor.Panels;

/// <summary>Which of a layer's two editable surfaces the tools target (doc 12 §Layers panel).</summary>
public enum MaskFocus : byte
{
    Layer,
    Mask,
}

public sealed class LayerRowModel(LayerRowInfo info) : ObservableObject
{
    private LayerRowInfo _info = info;
    private bool _isSelected;
    private MaskFocus _maskFocus;
    private ThumbnailBitmap? _thumbnail;
    private ThumbnailBitmap? _maskThumbnail;

    public LayerId Id => _info.Id;

    public LayerRowInfo Info
    {
        get => _info;
        internal set
        {
            // Every document revision reprojects every row, so an unconditional raise would storm
            // the binding layer with one notification per layer per edit.
            if (_info == value)
                return;
            _info = value;
            Raise(nameof(Info));
            Raise(nameof(Name));
            Raise(nameof(IsVisible));
        }
    }

    public string Name => _info.Name;
    public bool IsVisible => _info.IsVisible;

    public bool IsSelected
    {
        get => _isSelected;
        internal set => Set(ref _isSelected, value);
    }

    public MaskFocus MaskFocus
    {
        get => _maskFocus;
        set => Set(ref _maskFocus, value);
    }

    /// <summary>
    /// Null until the queue delivers one. Non-raster layers resolve to ThumbnailBitmap.Glyph, which
    /// is 0x0 with HasContent false — the row paints its kind glyph instead.
    /// </summary>
    public ThumbnailBitmap? Thumbnail
    {
        get => _thumbnail;
        internal set
        {
            _thumbnail = value;
            Raise(nameof(Thumbnail));
            Raise(nameof(HasThumbnail));
        }
    }

    public bool HasThumbnail => _thumbnail is { HasContent: true };

    /// <summary>
    /// Null until the queue delivers one. A disabled mask still renders fully white (MaskSampling.
    /// TileCache.Coverage8 returns 255 when disabled), so the row signals that state with the red
    /// slash (Task 13), not by expecting this bitmap to look different.
    /// </summary>
    public ThumbnailBitmap? MaskThumbnail
    {
        get => _maskThumbnail;
        internal set
        {
            _maskThumbnail = value;
            Raise(nameof(MaskThumbnail));
            Raise(nameof(HasMaskThumbnail));
        }
    }

    public bool HasMaskThumbnail => _maskThumbnail is { HasContent: true };
}
