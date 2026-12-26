using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Raw.Fujifilm;

/// <summary>Puts the stored samples of a SuperCCD into the picture turned by 45 degrees in which they are a Bayer mosaic.</summary>
internal sealed class SuperCcdDiamondCorrection(SuperCcdGrid grid) : RawCorrection
{
    public override long ExtraBytes(int width, int height, int channels) => SuperCcdPictures.Bytes(grid.Diamond, 1);

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context) =>
        SuperCcdPictures.Make(picture, grid.Stored, grid.Diamond, grid.DiamondMosaic, grid.FillDiamondRow, context);
}

/// <summary>Turns the interpolated picture of a SuperCCD upright again.</summary>
internal sealed class SuperCcdTurnCorrection(SuperCcdGrid grid) : RawCorrection
{
    public override long ExtraBytes(int width, int height, int channels) => SuperCcdPictures.Bytes(grid.Turned, channels);

    public override RawPicture Apply(RawPicture picture, RawDecodeContext context) =>
        SuperCcdPictures.Make(picture, grid.Diamond, grid.Turned, null, grid.FillTurnedRow, context);
}

file delegate void FillRow(RawPicture from, int y, Span<ushort> row);

file static class SuperCcdPictures
{
    public static long Bytes(SizeI size, int channels) => (long)size.Width * size.Height * channels * sizeof(ushort);

    // A picture of another size, row by row; the first one is disposed.
    public static RawPicture Make(
        RawPicture picture,
        SizeI from,
        SizeI to,
        RawMosaic? mosaic,
        FillRow fill,
        RawDecodeContext context
    )
    {
        if ((picture.Width, picture.Height) != (from.Width, from.Height))
        {
            throw new ArgumentException(
                $"A picture of {picture.Width}x{picture.Height} is not the SuperCCD's of {from.Width}x{from.Height}.",
                nameof(picture)
            );
        }

        byte[] samples = CodecBuffers.Rent(checked((int)Bytes(to, picture.Channels)));
        int stride = to.Width * picture.Channels * sizeof(ushort);
        var made = new RawPicture(samples, 0, stride, to.Width, to.Height, picture.Channels, mosaic);
        try
        {
            CorrectionRows.Run(to.Height, context, y => fill(picture, y, made.Row(y)));
        }
        catch
        {
            made.Dispose();
            throw;
        }

        picture.Dispose();
        return made;
    }
}
