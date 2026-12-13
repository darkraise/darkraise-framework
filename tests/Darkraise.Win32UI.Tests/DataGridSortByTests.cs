namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridSortByTests
{
    public DataGridSortByTests() => ThemeManager.Initialize();

    [Fact]
    public void WarmPriceBudget()
    {
        var rows = SceneData.Rows();
        using var grid = new DataGrid();
        int reads = 0;
        grid.Columns.Add(
            DataGridColumn.Number<GridRow>(
                "Price",
                r =>
                {
                    reads++;
                    return r.Price;
                },
                (_, _) => { }
            )
        );
        grid.Columns.Add(DataGridColumn.Text<GridRow>("Name", r => r.Name, (_, _) => { }));
        grid.ItemsSource = rows;
        Assert.Equal(100_000, rows.Count);
        var measurements = new (int Reads, long Bytes)[4];
        for (int trial = -1; trial < measurements.Length; trial++)
        {
            grid.SortBy(1, SortDirection.Ascending);
            reads = 0;
            long start = GC.GetAllocatedBytesForCurrentThread();
            grid.SortBy(0, SortDirection.Ascending);
            long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
            if (trial < 0)
                continue;
            Console.WriteLine($"trial={trial} reads={reads} allocated={bytes}");
            measurements[trial] = (reads, bytes);
            var seen = new bool[rows.Count];
            double prior = double.NegativeInfinity;
            for (int i = 0; i < rows.Count; i++)
            {
                int source = grid.SourceIndexForTest(i);
                Assert.False(seen[source]);
                seen[source] = true;
                Assert.True(rows[source].Price >= prior);
                prior = rows[source].Price;
            }
        }
        Assert.All(
            measurements,
            result =>
            {
                Assert.Equal(rows.Count, result.Reads);
                Assert.True(result.Bytes < 2_097_152, $"{result.Bytes} bytes");
            }
        );
    }

    [Fact]
    public void NumericKeysAreNeitherPooledNorLeftOnTheManagedHeap()
    {
        const int count = 100_000;
        const double price = 123_456.789;
        var rows = new PriceRow[count];
        Array.Fill(rows, new PriceRow(price));
        using var grid = new DataGrid();
        grid.Columns.Add(DataGridColumn.Number<PriceRow>("Price", r => r.Price, (_, _) => { }));
        grid.ItemsSource = rows;
        grid.SortBy(0, SortDirection.Ascending);

        // Hold this thread's pooled array, so that one a sort returned is the next one rented.
        var held = System.Buffers.ArrayPool<double>.Shared.Rent(count);
        long start = GC.GetAllocatedBytesForCurrentThread();
        grid.SortBy(0, SortDirection.Descending);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - start;
        var next = System.Buffers.ArrayPool<double>.Shared.Rent(count);
        try
        {
            Assert.DoesNotContain(price, next);
            // The order is one int per row. The keys are eight more bytes per row.
            Assert.True(bytes < count * 6, $"{bytes} bytes");
        }
        finally
        {
            System.Buffers.ArrayPool<double>.Shared.Return(held);
            System.Buffers.ArrayPool<double>.Shared.Return(next);
        }
    }

    // Run with --explicit on when collecting per-column timings. WarmPriceBudget stays in the ordinary suite.
    [Fact(Explicit = true)]
    public void ReportColumnTimes()
    {
        var scene = GridSortScene.Build();
        using var grid = (DataGrid)scene.Root;
        var rows = Assert.IsAssignableFrom<IReadOnlyList<GridRow>>(grid.ItemsSource);
        Assert.Equal(100_000, rows.Count);
        int sorts = 0;
        grid.SortChanged += (_, _) => sorts++;
        for (int i = 0; i < 12; i++)
            scene.Step(i);
        for (int column = 0; column < 6; column++)
        {
            var direction = column % 2 == 0 ? SortDirection.Ascending : SortDirection.Descending;
            var times = new double[20];
            for (int trial = 0; trial < times.Length; trial++)
            {
                int index = trial * 6 + column;
                int before = sorts;
                long start = System.Diagnostics.Stopwatch.GetTimestamp();
                scene.Step(index);
                times[trial] = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Assert.Equal(before + 1, sorts);
                Assert.Equal(direction, grid.Columns[column].SortDirection);
                var prior = rows[grid.SourceIndexForTest(0)];
                for (int i = 1; i < rows.Count; i++)
                {
                    var next = rows[grid.SourceIndexForTest(i)];
                    int order = column switch
                    {
                        0 => prior.Id.CompareTo(next.Id),
                        1 => StringComparer.OrdinalIgnoreCase.Compare(prior.Name, next.Name),
                        2 => StringComparer.OrdinalIgnoreCase.Compare(prior.City, next.City),
                        3 => prior.Quantity.CompareTo(next.Quantity),
                        4 => prior.Price.CompareTo(next.Price),
                        _ => StringComparer.OrdinalIgnoreCase.Compare(prior.Status, next.Status),
                    };
                    Assert.True(direction == SortDirection.Ascending ? order <= 0 : order >= 0);
                    prior = next;
                }
            }
            Array.Sort(times);
            Console.WriteLine($"{grid.Columns[column].Header} medianMs={(times[9] + times[10]) / 2} p90Ms={times[17]}");
        }
    }

    private sealed class PriceRow(double number)
    {
        public double Price { get; set; } = number;
    }

    [Fact]
    public void NumberOrderMatchesObjectPathIncludingMissingValues()
    {
        var first = new PriceRow(4);
        object[] rows =
        [
            first,
            null!,
            new PriceRow(double.NaN),
            new PriceRow(4),
            "other",
            new PriceRow(double.NegativeInfinity),
            new PriceRow(double.PositiveInfinity),
        ];
        using var grid = new DataGrid();
        using var reference = new DataGrid();
        static DataGridColumn Column() => DataGridColumn.Number<PriceRow>("Price", r => r.Price, (_, _) => { });
        grid.Columns.Add(Column());
        var slow = Column();
        slow.SortKey = o => o is PriceRow p ? p.Price : null;
        reference.Columns.Add(slow);
        grid.ItemsSource = reference.ItemsSource = rows;
        grid.SelectedIndex = reference.SelectedIndex = 0;
        int changes = 0;
        grid.SortChanged += (_, _) => changes++;
        foreach (
            var direction in new SortDirection?[]
            {
                SortDirection.Ascending,
                SortDirection.Descending,
                null,
                SortDirection.Ascending,
            }
        )
        {
            grid.SortBy(0, direction);
            reference.SortBy(0, direction);
            Assert.Equal(reference.FocusedCellForTest, grid.FocusedCellForTest);
            Assert.Equal(0, grid.SelectedIndex);
            Assert.Equal(direction, grid.Columns[0].SortDirection);
            for (int i = 0; i < rows.Length; i++)
                Assert.Equal(reference.SourceIndexForTest(i), grid.SourceIndexForTest(i));
            first.Price = -100;
        }
        Assert.Equal(4, changes);
        grid.ItemsSource = new[] { new PriceRow(10), new PriceRow(2), new PriceRow(30) };
        grid.Columns[0].SortKey = o => -((PriceRow)o).Price;
        grid.SortBy(0, SortDirection.Ascending);
        Assert.Equal(2, grid.SourceIndexForTest(0));
        grid.Columns[0].SortKey = null;
        grid.SortBy(0, SortDirection.Ascending);
        Assert.Equal(0, grid.SourceIndexForTest(0));
    }

    [Fact]
    public void GetterFailurePreservesOrderAndCancelsEdit()
    {
        int reads = 0;
#pragma warning disable CA2201 // Simulate the caller's ApplicationException to verify the original instance survives.
        var failure = new ApplicationException("price");
#pragma warning restore CA2201
        using var grid = new DataGrid { Width = 400, Height = 300 };
        grid.Columns.Add(DataGridColumn.Text<Row>("Name", r => r.Name, (_, _) => { }));
        grid.Columns.Add(
            DataGridColumn.Number<Row>(
                "Price",
                _ =>
                {
                    reads++;
                    throw failure;
                },
                (_, _) => { }
            )
        );
        grid.ItemsSource = new[] { new Row("one", "") };
        int events = 0;
        grid.SortChanged += (_, _) => events++;
        grid.SortBy(1, SortDirection.Ascending);
        Assert.Equal(0, reads);
        Assert.Equal(1, events);
        grid.ItemsSource = Rows();
        grid.SortBy(0, SortDirection.Descending);
        grid.BeginEditForTest(0, 0);
        Assert.True(grid.IsEditingForTest);
        int[] before = Enumerable.Range(0, 4).Select(grid.SourceIndexForTest).ToArray();
        var ex = Assert.Throws<InvalidOperationException>(() => grid.SortBy(1, SortDirection.Ascending));
        Assert.Same(failure, ex.InnerException);
        Assert.Equal(before, Enumerable.Range(0, 4).Select(grid.SourceIndexForTest).ToArray());
        Assert.False(grid.IsEditingForTest);
        Assert.Null(grid.Columns[0].SortDirection);
        Assert.Equal(SortDirection.Ascending, grid.Columns[1].SortDirection);
        Assert.Equal(2, events);
        grid.SortsItems = false;
        grid.SortBy(1, SortDirection.Descending);
        Assert.Equal(3, events);
    }

    [Fact]
    public void EmptySortSkipsGetterAndInvalidIndexMatchesArraySort()
    {
        using var grid = new DataGrid();
        var prices = Array.Empty<double>();
        grid.Columns.Add(DataGridColumn.Number<Row>("Price", _ => prices[0], (_, _) => { }));
        grid.ItemsSource = Array.Empty<Row>();
        grid.SortBy(0, SortDirection.Ascending);
        grid.ItemsSource = Rows();
        var error = Assert.Throws<ArgumentException>(() => grid.SortBy(0, SortDirection.Ascending));
        Assert.Null(error.InnerException);
    }

    private sealed record Row(string Name, string Started);

    private static List<object> Rows() =>
        [new Row("alpha", "01:30"), new Row("bravo", "02:00"), new Row("charlie", "00:45"), new Row("delta", "01:12")];

    private static DataGrid MakeGrid()
    {
        var grid = new DataGrid { Width = 400, Height = 300 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 1,
                ValueGetter = o => ((Row)o).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Started",
                Flex = 1,
                ValueGetter = o => ((Row)o).Started,
            }
        );
        grid.ItemsSource = Rows();
        return grid;
    }

    [Fact]
    public void SortBy_Descending_ReordersDisplayRows()
    {
        var grid = MakeGrid();

        grid.SortBy(1, SortDirection.Descending);

        // Started desc: 02:00 (src 1), 01:30 (src 0), 01:12 (src 3), 00:45 (src 2)
        Assert.Equal(1, grid.SourceIndexForTest(0));
        Assert.Equal(0, grid.SourceIndexForTest(1));
        Assert.Equal(3, grid.SourceIndexForTest(2));
        Assert.Equal(2, grid.SourceIndexForTest(3));
    }

    [Fact]
    public void SetSortIndicator_ShowsTheArrow_WithoutReorderingOrFiringSortChanged()
    {
        var grid = MakeGrid();
        bool sortChanged = false;
        grid.SortChanged += (_, _) => sortChanged = true;

        // Started is UNSORTED (01:30, 02:00, 00:45, 01:12) — a real sort here would reorder, so the
        // no-reorder assertion below has teeth.
        grid.SetSortIndicator(1, SortDirection.Ascending);

        Assert.Equal(SortDirection.Ascending, grid.Columns[1].SortDirection);
        Assert.Equal(1, grid.SortColumnIndexForTest); // the Started column owns the icon
        Assert.True(grid.SortIconOpacityForTest > 0.9f); // shown at full opacity, no fade-in
        // No reorder — Started-asc would put 00:45 (src 2) first, but the indicator leaves rows as-is.
        Assert.Equal(0, grid.SourceIndexForTest(0));
        Assert.Equal(1, grid.SourceIndexForTest(1));
        // No SortChanged — firing it would loop a consumer that re-sorts on the event.
        Assert.False(sortChanged);
    }

    [Fact]
    public void SetSortIndicator_ByColumnReference_TargetsThatColumn_AndClearsOthers()
    {
        var grid = MakeGrid();

        grid.SetSortIndicator(grid.Columns[1], SortDirection.Descending);

        Assert.Equal(1, grid.SortColumnIndexForTest);
        Assert.Equal(SortDirection.Descending, grid.Columns[1].SortDirection);
        Assert.Null(grid.Columns[0].SortDirection);
    }

    [Fact]
    public void SetSortIndicator_ByReference_ResolvesTheLiveIndex_UnderTheSelectionColumnShift()
    {
        var grid = MakeGrid();
        var startedCol = grid.Columns[1]; // "Started" — before the selection marker shifts indices
        grid.ShowSelectionColumn = true; // inserts a checkbox marker at Columns[0], shifting Started to 2

        grid.SetSortIndicator(startedCol, SortDirection.Ascending);

        // The reference overload resolves the SHIFTED live index — the icon owns the right column, the
        // same shift-survival the SortBy reference overload guards (the config the Data manager uses).
        Assert.Equal(grid.Columns.IndexOf(startedCol), grid.SortColumnIndexForTest);
        Assert.Equal(SortDirection.Ascending, startedCol.SortDirection);
    }

    [Fact]
    public void SortBy_SetsTheColumnDirectionAndIconOwner()
    {
        var grid = MakeGrid();

        grid.SortBy(1, SortDirection.Descending);

        Assert.Equal(SortDirection.Descending, grid.Columns[1].SortDirection);
        Assert.Equal(1, grid.SortColumnIndexForTest);
    }

    [Fact]
    public void SortBy_ClearsAnyOtherColumnsDirection()
    {
        var grid = MakeGrid();
        grid.SortBy(0, SortDirection.Ascending);

        grid.SortBy(1, SortDirection.Descending);

        Assert.Null(grid.Columns[0].SortDirection);
    }

    [Fact]
    public void SortBy_Null_ClearsTheSortBackToSourceOrder()
    {
        var grid = MakeGrid();
        grid.SortBy(1, SortDirection.Descending);

        grid.SortBy(1, direction: null);

        Assert.Null(grid.Columns[1].SortDirection);
        for (int i = 0; i < 4; i++)
            Assert.Equal(i, grid.SourceIndexForTest(i));
    }

    [Fact]
    public void SortBy_RaisesSortChanged()
    {
        var grid = MakeGrid();
        DataGridColumn? changedColumn = null;
        SortDirection? changedDirection = null;
        grid.SortChanged += (col, dir) =>
        {
            changedColumn = col;
            changedDirection = dir;
        };

        grid.SortBy(1, SortDirection.Descending);

        Assert.Same(grid.Columns[1], changedColumn);
        Assert.Equal(SortDirection.Descending, changedDirection);
    }

    [Fact]
    public void SortBy_AfterItemsSourceReassignment_ReappliesTheOrder()
    {
        var grid = MakeGrid();
        grid.SortBy(1, SortDirection.Descending);

        // Reassignment drops the sorted order (documented reset) — the consumer re-applies.
        grid.ItemsSource = Rows();
        Assert.Equal(0, grid.SourceIndexForTest(0));

        grid.SortBy(1, SortDirection.Descending);
        Assert.Equal(1, grid.SourceIndexForTest(0));
    }

    [Fact]
    public void SortBy_OutOfRangeColumn_Throws()
    {
        var grid = MakeGrid();

        Assert.Throws<ArgumentOutOfRangeException>(() => grid.SortBy(-1, SortDirection.Ascending));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.SortBy(2, SortDirection.Ascending));
    }

    [Fact]
    public void SortBy_ColumnObject_SurvivesTheSelectionColumnIndexShift()
    {
        // ShowSelectionColumn inserts a grid-managed column at Columns[0], shifting every app
        // column by one — the column-object overload resolves the live index.
        var grid = MakeGrid();
        var started = grid.Columns[1];
        grid.ShowSelectionColumn = true;

        grid.SortBy(started, SortDirection.Descending);

        Assert.Equal(SortDirection.Descending, started.SortDirection);
        Assert.Equal(1, grid.SourceIndexForTest(0)); // 02:00 first
        Assert.Equal(grid.Columns.IndexOf(started), grid.SortColumnIndexForTest);
    }

    [Fact]
    public void SortBy_ColumnNotInTheGrid_Throws()
    {
        var grid = MakeGrid();

        Assert.Throws<ArgumentException>(() => grid.SortBy(new DataGridColumn { Header = "Elsewhere" }, SortDirection.Ascending));
    }

    private sealed record Measurement(int Size, DateTime Taken);

    private static DataGrid MakeTypedGrid()
    {
        var grid = new DataGrid { Width = 400, Height = 300 };
        grid.Columns.Add(DataGridColumn.Number<Measurement>("Size", m => m.Size, (_, _) => { }, decimals: 0));
        grid.Columns.Add(DataGridColumn.Date<Measurement>("Taken", m => m.Taken, (_, _) => { }));
        grid.ItemsSource = new List<object>
        {
            new Measurement(2, new DateTime(2026, 3, 1)),
            new Measurement(10, new DateTime(2026, 1, 2)),
            new Measurement(1, new DateTime(2026, 2, 3)),
        };
        return grid;
    }

    [Fact]
    public void SortBy_NumberColumn_OrdersNumerically_NotLexicographically()
    {
        var grid = MakeTypedGrid();

        grid.SortBy(0, SortDirection.Ascending);

        // Lexicographic ordering of the formatted text would give 1, 10, 2.
        Assert.Equal(2, grid.SourceIndexForTest(0)); // 1
        Assert.Equal(0, grid.SourceIndexForTest(1)); // 2
        Assert.Equal(1, grid.SourceIndexForTest(2)); // 10
    }

    [Fact]
    public void SortBy_DateColumn_OrdersChronologically()
    {
        var grid = MakeTypedGrid();

        grid.SortBy(1, SortDirection.Ascending);

        Assert.Equal(1, grid.SourceIndexForTest(0)); // 2026-01-02
        Assert.Equal(2, grid.SourceIndexForTest(1)); // 2026-02-03
        Assert.Equal(0, grid.SourceIndexForTest(2)); // 2026-03-01
    }

    [Fact]
    public void SortBy_WithSortsItemsOff_RaisesSortChanged_WithoutReordering()
    {
        var grid = MakeGrid();
        grid.SortsItems = false;
        SortDirection? raised = null;
        grid.SortChanged += (_, direction) => raised = direction;

        grid.SortBy(1, SortDirection.Descending);

        Assert.Equal(SortDirection.Descending, raised);
        Assert.Equal(SortDirection.Descending, grid.Columns[1].SortDirection);
        for (var row = 0; row < 4; row++)
            Assert.Equal(row, grid.SourceIndexForTest(row));
    }

    [Fact]
    public void SortBy_ColumnWithoutSortKey_FallsBackToDisplayText()
    {
        var grid = MakeGrid();

        grid.SortBy(0, SortDirection.Ascending);

        Assert.Equal(0, grid.SourceIndexForTest(0)); // alpha
        Assert.Equal(3, grid.SourceIndexForTest(3)); // delta sorts last
    }
}
