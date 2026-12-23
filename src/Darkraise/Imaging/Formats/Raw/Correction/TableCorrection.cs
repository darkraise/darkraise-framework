namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>MapTable: a sample becomes the table's entry of its number, and the last entry beyond the table.</summary>
internal sealed class TableCorrection(RawArea area, ushort[] table) : AreaCorrection(area)
{
    public override RawPicture Apply(RawPicture picture, RawDecodeContext context)
    {
        Map(picture, Area.Inside(picture), table, context);
        return picture;
    }

    internal static void Map(RawPicture picture, RawArea.Span inside, ushort[] table, RawDecodeContext context) =>
        CorrectionRows.Run(
            inside.Rows,
            context,
            line =>
            {
                Span<ushort> row = picture.Row(inside.Row(line));
                int last = table.Length - 1;
                for (int i = 0; i < inside.Columns; i++)
                {
                    int at = inside.Column(i) * picture.Channels + inside.Plane;
                    foreach (ref ushort sample in row.Slice(at, inside.Planes))
                        sample = table[Math.Min(sample, last)];
                }
            }
        );
}
