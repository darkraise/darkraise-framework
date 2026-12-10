namespace Darkraise.Win32UI.Tests.Scenes;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Scenes;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HeavySceneTests
{
    private const int SourceLength = 10_485_760;

    public HeavySceneTests() => ThemeManager.Initialize();

    [Fact]
    public void Source_Is10485760Characters_AndTheSameTwice()
    {
        string source = SceneData.Source();

        Assert.Equal(SourceLength, source.Length);
        Assert.True(source.AsSpan().Count('\n') > 100_000);
        Assert.DoesNotContain('\r', source);
        Assert.Equal(source, SceneData.Source());
    }

    [Fact]
    public void Rows_Are100000_AndTheSameTwice()
    {
        var rows = SceneData.Rows();

        Assert.Equal(100_000, rows.Count);
        Assert.True(rows.Select(row => row.Id).SequenceEqual(Enumerable.Range(1, 100_000)));
        Assert.True(rows.SequenceEqual(SceneData.Rows()));
    }

    [Fact]
    public void GridScene_Holds100000RowsAndSixColumns()
    {
        var grid = Assert.IsType<DataGrid>(GridSortScene.Build().Root);

        Assert.Equal(6, grid.Columns.Count);
        Assert.Equal(100_000, Assert.IsAssignableFrom<System.Collections.IList>(grid.ItemsSource).Count);

        var entry = Assert.Single(SceneCatalog.All, scene => scene.Id == "grid-sort-100k");
        Assert.Equal(50, entry.Frames);
    }

    [Fact]
    public void GridStep_SortsTheNextColumn_AlternatingDirection()
    {
        var built = GridSortScene.Build();
        var grid = (DataGrid)built.Root;
        var sorts = new List<(int Column, SortDirection? Direction)>();
        grid.SortChanged += (column, direction) => sorts.Add((grid.Columns.IndexOf(column), direction));

        for (int index = 0; index <= 6; index++)
            built.Step(index);

        (int, SortDirection?)[] expected =
        [
            (0, SortDirection.Ascending),
            (1, SortDirection.Descending),
            (2, SortDirection.Ascending),
            (3, SortDirection.Descending),
            (4, SortDirection.Ascending),
            (5, SortDirection.Descending),
            (0, SortDirection.Ascending),
        ];
        Assert.Equal(expected, sorts);
    }

    [Fact]
    public void CodeScene_HoldsTheDocument_WithTheCaretInTheMiddle()
    {
        var editor = Assert.IsType<CodeDisplay>(CodeEditScene.Build().Root);

        Assert.False(editor.ReadOnly);
        Assert.Equal(SourceLength, editor.Code.Length);
        int lines = editor.Code.AsSpan().Count('\n') + 1;
        Assert.Equal(lines / 2, editor.CaretLine);

        var entry = Assert.Single(SceneCatalog.All, scene => scene.Id == "code-edit-10mb");
        Assert.Equal(50, entry.Frames);
    }

    [Fact]
    public void CodeStep_TypesOneCharacter()
    {
        var built = CodeEditScene.Build();
        var editor = (CodeDisplay)built.Root;

        built.Step(0);
        Assert.Equal(SourceLength + 1, editor.Code.Length);

        built.Step(1);
        Assert.Equal(SourceLength + 2, editor.Code.Length);
    }
}
