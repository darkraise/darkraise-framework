using System.Globalization;
using Darkraise.Css;
using Darkraise.Layout;
using Darkraise.Layout.Text;
using Darkraise.Text.Html.Core;

namespace Darkraise.Tests.Layout.Grid;

// CSS Grid 2 §8.5 step by step over a set of cells, against where layout puts the same items.
[Trait("Category", "Webview")]
public sealed class GridPlacementTests
{
    private const int Columns = 7;

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    [InlineData(false, 3)]
    [InlineData(true, 4)]
    [InlineData(true, 5)]
    [InlineData(true, 6)]
    public void Items_take_the_first_cells_they_fit(bool dense, int seed)
    {
        for (int run = 0; run < 10; run++)
        {
            var random = new Random(seed * 100 + run);
            var items = new List<(int? Row, int? Column, int Rows, int Columns)>();
            for (int i = 0; i < 60; i++)
                items.Add(
                    (
                        random.Next(6) == 0 ? random.Next(12) : null,
                        random.Next(5) == 0 ? random.Next(Columns - 3) : null,
                        random.Next(1, 4),
                        random.Next(1, 4)
                    )
                );
            Assert.Equal(Expected(items, dense), Laid(items, dense));
        }
    }

    private static List<(int Row, int Column)> Expected(List<(int? Row, int? Column, int Rows, int Columns)> items, bool dense)
    {
        var taken = new HashSet<(int, int)>();
        var placed = new (int Row, int Column)[items.Count];

        bool Fits(int index, int row, int column)
        {
            for (int r = 0; r < items[index].Rows; r++)
            for (int c = 0; c < items[index].Columns; c++)
                if (taken.Contains((row + r, column + c)))
                    return false;
            return true;
        }

        void Take(int index, int row, int column)
        {
            for (int r = 0; r < items[index].Rows; r++)
            for (int c = 0; c < items[index].Columns; c++)
                taken.Add((row + r, column + c));
            placed[index] = (row, column);
        }

        for (int i = 0; i < items.Count; i++)
            if (items[i] is { Row: { } row, Column: { } column })
                Take(i, row, column);
        var cursors = new Dictionary<int, int>();
        int width = Columns;
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i] is not { Row: { } row, Column: null })
                continue;
            int column = dense ? 0 : cursors.GetValueOrDefault(row);
            while (!Fits(i, row, column))
                column++;
            Take(i, row, column);
            cursors[row] = column + items[i].Columns;
            width = Math.Max(width, cursors[row]);
        }
        (int Row, int Column) cursor = (0, 0);
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Row is not null)
                continue;
            if (dense)
                cursor = (0, 0);
            if (items[i].Column is { } column)
            {
                cursor = (cursor.Row + (!dense && column < cursor.Column ? 1 : 0), column);
                while (!Fits(i, cursor.Row, column))
                    cursor.Row++;
            }
            else
                while (cursor.Column + items[i].Columns > width || !Fits(i, cursor.Row, cursor.Column))
                    cursor = cursor.Column + items[i].Columns >= width ? (cursor.Row + 1, 0) : (cursor.Row, cursor.Column + 1);
            Take(i, cursor.Row, cursor.Column);
        }
        return [.. placed];
    }

    private static List<(int Row, int Column)> Laid(List<(int? Row, int? Column, int Rows, int Columns)> items, bool dense)
    {
        string Item((int? Row, int? Column, int Rows, int Columns) item) =>
            string.Create(
                CultureInfo.InvariantCulture,
                $"<i style='grid-row:{Line(item.Row)} span {item.Rows};grid-column:{Line(item.Column)} span {item.Columns}'></i>"
            );
        static string Line(int? line) => line is { } l ? (l + 1).ToString(CultureInfo.InvariantCulture) + " /" : "";
        HtmlDocument document = HtmlDocument.Parse(
            $"<style>body {{ margin: 0 }} div {{ display: grid; grid-template-columns: repeat({Columns}, 10px); "
                + $"grid-auto-columns: 10px; grid-auto-rows: 10px; grid-auto-flow: row {(dense ? "dense" : "")} }}</style><div>"
                + string.Concat(items.Select(Item))
                + "</div>"
        );
        using var styles = new StyleEngine(document, new CssMedia { ViewportWidth = 400, ViewportHeight = 300 });
        DocumentLayout layout = DocumentLayout.Run(
            document,
            styles,
            WebUnitLayout.Measurer(),
            SimpleLineBreaker.Instance,
            400,
            300
        );
        return
        [
            .. document
                .DocumentElement!.DescendantElements()
                .Where(element => element.LocalName == "i")
                .Select(element => layout.BorderBox(element)!.Value)
                .Select(box => ((int)(box.Y / 10), (int)(box.X / 10))),
        ];
    }
}
