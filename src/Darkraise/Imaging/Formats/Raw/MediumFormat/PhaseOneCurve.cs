using Darkraise.Imaging.Formats.Raw.Correction;

namespace Darkraise.Imaging.Formats.Raw.MediumFormat;

/// <summary>A curve for a part of the sensor, made when it runs.</summary>
internal sealed class PhaseOneCurve(RawArea area, Func<ushort[]> curve) : AreaCorrection(area)
{
    public override long ExtraBytes(int width, int height, int channels) => (ushort.MaxValue + 1) * sizeof(ushort);

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        TableCorrection.Map(picture, Area.Inside(picture), curve(), context);
        return picture;
    }
}
