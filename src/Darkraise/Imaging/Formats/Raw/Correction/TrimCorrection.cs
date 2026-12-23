using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>TrimBounds: the picture becomes one of its rectangles.</summary>
internal sealed class TrimCorrection(uint top, uint left, uint bottom, uint right) : RawCorrection
{
    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        if (bottom > picture.Height || right > picture.Width)
        {
            throw new MalformedFileException(
                $"A trim to rows {top}-{bottom} and columns {left}-{right} leaves the picture of {picture.Width}x{picture.Height}."
            );
        }

        return picture.Trim(new RectI((int)left, (int)top, (int)(right - left), (int)(bottom - top)));
    }
}
