namespace Darkraise.Documents.Office;

/// <summary>Where the cells of a table are: a cell of several rows has a place in each of them.</summary>
/// <typeparam name="T">The cells.</typeparam>
internal sealed class OfficeGrid<T>
    where T : class
{
    /// <summary>The places of each row from the left. There may be gaps between them.</summary>
    internal List<List<Place>> Rows { get; } = [];

    internal int Columns { get; private set; }

    /// <summary>Finds the places.</summary>
    /// <param name="rows">The cells that begin in each row, and the columns before the first.</param>
    /// <param name="spanOf">How many columns and rows a cell takes.</param>
    /// <param name="maxPlaces">The most places a table may have, gaps included.</param>
    /// <exception cref="InvalidOperationException">It has more.</exception>
    internal static OfficeGrid<T> Of(
        IEnumerable<(IList<T> Cells, int Skipped)> rows,
        Func<T, (int Columns, int Rows)> spanOf,
        long maxPlaces = long.MaxValue
    )
    {
        var grid = new OfficeGrid<T>();
        // The cells of the row above that go on, from the left.
        var open = new List<(Place Place, int Left)>();
        foreach ((IList<T> cells, int skipped) in rows)
        {
            var places = new List<Place>();
            var next = new List<(Place Place, int Left)>();
            int above = 0;
            int column = Math.Max(skipped, 0);
            foreach (T cell in cells)
            {
                for (; above < open.Count && open[above].Place.Column <= column; above++)
                {
                    column = Math.Max(column, open[above].Place.End);
                    Continue(open[above]);
                }

                (int width, int height) = spanOf(cell);
                // It ends where one from above stands.
                int end = above < open.Count ? open[above].Place.Column : int.MaxValue;
                Add(new Place(cell, column, Math.Min(Math.Max(width, 1), end - column), false), height - 1);
                column = places[^1].End;
            }

            for (; above < open.Count; above++)
                Continue(open[above]);
            if (places.Count > 0)
                grid.Columns = Math.Max(grid.Columns, places[^1].End);
            grid.Rows.Add(places);
            if ((long)grid.Columns * grid.Rows.Count > maxPlaces)
                throw new InvalidOperationException($"A table has more than {maxPlaces} places.");
            open = next;

            void Continue((Place Place, int Left) one) => Add(one.Place with { IsContinued = true }, one.Left - 1);

            void Add(Place place, int left)
            {
                places.Add(place);
                if (left > 0)
                    next.Add((place, left));
            }
        }

        return grid;
    }

    /// <summary>Where a cell stands in a row.</summary>
    /// <param name="Cell">The cell.</param>
    /// <param name="Column">Its first column.</param>
    /// <param name="Width">How many columns it takes.</param>
    /// <param name="IsContinued">Whether it began in a row above.</param>
    internal sealed record Place(T Cell, int Column, int Width, bool IsContinued)
    {
        internal int End => Column + Width;
    }
}
