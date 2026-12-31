namespace Darkraise.Imaging.Formats.Raw.Correction;

/// <summary>
/// The samples one opcode touches: every <see cref="RowPitch"/>th row and <see cref="ColumnPitch"/>th column of a rectangle, in
/// <see cref="Planes"/> channels from <see cref="Plane"/> on. It may reach past the picture and is then cut.
/// </summary>
internal readonly record struct RawArea(
    uint Top,
    uint Left,
    uint Bottom,
    uint Right,
    uint Plane,
    uint Planes,
    uint RowPitch,
    uint ColumnPitch
)
{
    /// <summary>The rows touched, before the cut.</summary>
    public long Rows => Touched(Top, Bottom, RowPitch);

    /// <summary>The columns touched, before the cut.</summary>
    public long Columns => Touched(Left, Right, ColumnPitch);

    /// <summary>The part inside a picture.</summary>
    public Span Inside(RawPicture picture)
    {
        int rows = (int)Touched(Top, Math.Min(Bottom, (uint)picture.Height), RowPitch);
        int columns = (int)Touched(Left, Math.Min(Right, (uint)picture.Width), ColumnPitch);
        int last = (int)Math.Min((long)Plane + Planes, picture.Channels);
        int planes = Math.Max(0, last - (int)Math.Min(Plane, int.MaxValue));
        return rows == 0 || columns == 0 || planes == 0
            ? default
            : new Span(rows, columns, planes, (int)Top, (int)Left, (int)Plane, RowPitch, ColumnPitch);
    }

    private static long Touched(uint from, uint to, uint pitch) => to <= from ? 0 : ((long)to - from + pitch - 1) / pitch;

    /// <summary>An area inside a picture; all counts are 0 when nothing of it is.</summary>
    internal readonly record struct Span(
        int Rows,
        int Columns,
        int Planes,
        int Top,
        int Left,
        int Plane,
        long RowPitch,
        long ColumnPitch
    )
    {
        /// <summary>The samples touched.</summary>
        public long Samples => (long)Rows * Columns * Planes;

        /// <summary>The picture's row of the area's row <paramref name="index"/>.</summary>
        public int Row(int index) => (int)(Top + index * RowPitch);

        /// <summary>The picture's column of the area's column <paramref name="index"/>.</summary>
        public int Column(int index) => (int)(Left + index * ColumnPitch);
    }
}
