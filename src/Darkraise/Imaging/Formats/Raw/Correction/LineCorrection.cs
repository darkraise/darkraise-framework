namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>DeltaPerRow, DeltaPerColumn, ScalePerRow and ScalePerColumn: one number for each row or column touched.</summary>
/// <param name="area">The samples touched.</param>
/// <param name="values">The numbers, in samples when they are added.</param>
/// <param name="perColumn">Whether there is one for each column rather than each row.</param>
/// <param name="add">Whether they are added rather than multiplied.</param>
internal sealed class LineCorrection(RawArea area, float[] values, bool perColumn, bool add) : AreaCorrection(area)
{
    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        RawArea.Span inside = Area.Inside(picture);
        CorrectionRows.Run(
            inside.Rows,
            context,
            line =>
            {
                Span<ushort> row = picture.Row(inside.Row(line));
                for (int i = 0; i < inside.Columns; i++)
                {
                    float value = values[perColumn ? i : line];
                    int at = inside.Column(i) * picture.Channels + inside.Plane;
                    foreach (ref ushort sample in row.Slice(at, inside.Planes))
                        sample = CorrectionRows.Clip(add ? sample + value : sample * value);
                }
            }
        );
        return picture;
    }
}
