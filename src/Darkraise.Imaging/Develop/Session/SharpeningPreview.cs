namespace Darkraise.Imaging.Develop;

/// <summary>
/// Which Sharpening control's grey analysis a Develop preview shows in place of the photograph (D124).
/// View state: it rides a preview post, is never saved, never captured by a preset and never baked.
/// </summary>
public enum SharpeningPreview
{
    None,
    Amount,
    Radius,
    Detail,
    Masking,
}
