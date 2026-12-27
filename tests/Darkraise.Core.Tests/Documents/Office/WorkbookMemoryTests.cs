using Darkraise.Documents.Office.Spreadsheet;
using Darkraise.Testing;

namespace Darkraise.Tests.Documents.Office;

// What the process holds is measured, so no other test may run meanwhile.
[CollectionDefinition(nameof(WorkbookMemoryTests), DisableParallelization = true)]
public sealed class WorkbookMemoryCollectionDefinition;

[Collection(nameof(WorkbookMemoryTests))]
public sealed class WorkbookMemoryTests
{
    [Fact]
    public void Rows_are_read_without_keeping_them()
    {
        const int Rows = 200_000;
        using Workbook workbook = Workbook.Open(
            OfficeArchive.Source(
                OfficeArchive.MakeSheet(
                    "<sheetData>"
                        + string.Concat(
                            Enumerable.Range(1, Rows).Select(row => $"<row r=\"{row}\"><c r=\"A{row}\"><v>{row}</v></c></row>")
                        )
                        + "</sheetData>"
                )
            )
        );
        long most = 0;
        long before = GC.GetTotalMemory(true);
        foreach (SheetRow row in workbook.Sheets[0].ReadRows())
        {
            if (row.Index % 50_000 == 0)
                most = Math.Max(most, GC.GetTotalMemory(true) - before);
        }

        Assert.InRange(most, long.MinValue, 4 << 20);
    }
}
