namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// One correction a file asks for: a DNG opcode, or a maker's own flat field or defect list. Its parameters are parsed and
/// checked when it is made; it is not changed afterwards and may serve several pictures.
/// </summary>
internal abstract class RawCorrection
{
    /// <summary>
    /// Applies the correction and returns the result: <paramref name="picture"/> itself changed in place, or another picture
    /// after disposing it. When it throws, the caller still owns <paramref name="picture"/>. Values are clipped to 0-65535
    /// before the next correction runs.
    /// </summary>
    public abstract RawPicture Apply(RawPicture picture, RawDecodeContext context);

    /// <summary>
    /// The bytes the correction holds beside a picture of this size, so the caller can refuse it under the limits before
    /// anything runs.
    /// </summary>
    public virtual long ExtraBytes(int width, int height, int channels) => 0;
}
