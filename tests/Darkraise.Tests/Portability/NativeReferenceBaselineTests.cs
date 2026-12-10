namespace Darkraise.Tests.Portability;

public class NativeReferenceBaselineTests
{
    private static Dictionary<string, IReadOnlyDictionary<string, int>> Files(
        params (string File, string Category, int Count)[] rows
    ) =>
        rows.GroupBy(row => row.File)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyDictionary<string, int>)group.ToDictionary(row => row.Category, row => row.Count)
            );

    private static readonly Dictionary<string, IReadOnlyDictionary<string, int>> Baseline = Files(
        ("A.cs", "pinvoke", 2),
        ("B.cs", "type", 1)
    );

    [Theory]
    [InlineData("equal", "")]
    [InlineData("raised", "A.cs pinvoke: baseline 2, measured 3 (added native reference)")]
    [InlineData("lowered", "A.cs pinvoke: baseline 2, measured 1 (lower the baseline)")]
    [InlineData("new file", "C.cs constant: baseline 0, measured 4 (added native reference)")]
    [InlineData("file gone", "B.cs type: baseline 1, measured 0 (lower the baseline)")]
    public void Compare_reports_each_difference(string change, string expected)
    {
        Dictionary<string, IReadOnlyDictionary<string, int>> measured = change switch
        {
            "equal" => Files(("A.cs", "pinvoke", 2), ("B.cs", "type", 1)),
            "raised" => Files(("A.cs", "pinvoke", 3), ("B.cs", "type", 1)),
            "lowered" => Files(("A.cs", "pinvoke", 1), ("B.cs", "type", 1)),
            "new file" => Files(("A.cs", "pinvoke", 2), ("B.cs", "type", 1), ("C.cs", "constant", 4)),
            "file gone" => Files(("A.cs", "pinvoke", 2)),
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        Assert.Equal(expected.Length == 0 ? [] : [expected], NativeReferenceBaseline.Compare(Baseline, measured));
    }

    [Fact]
    public void Serialize_writes_the_sorted_format()
    {
        Dictionary<string, IReadOnlyDictionary<string, int>> files = new()
        {
            ["b/Z.cs"] = new Dictionary<string, int> { ["type"] = 3, ["constant"] = 0 },
            ["a/Y.cs"] = new Dictionary<string, int> { ["pinvoke"] = 1, ["direct2d"] = 2 },
            ["c/E.cs"] = new Dictionary<string, int>(),
        };

        Assert.Equal(
            "{\n  \"schemaVersion\": 1,\n  \"files\": {\n    \"a/Y.cs\": {\n      \"direct2d\": 2,\n      \"pinvoke\": 1\n    },\n    \"b/Z.cs\": {\n      \"type\": 3\n    }\n  }\n}\n",
            NativeReferenceBaseline.Serialize(files)
        );
    }

    [Fact]
    public void Parse_reads_what_Serialize_writes()
    {
        Dictionary<string, IReadOnlyDictionary<string, int>> files = Files(
            ("b/Z.cs", "type", 3),
            ("a/Y.cs", "pinvoke", 1),
            ("a/Y.cs", "direct2d", 2)
        );

        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> parsed = NativeReferenceBaseline.Parse(
            NativeReferenceBaseline.Serialize(files)
        );

        Assert.Equal(Plain(files), Plain(parsed));
    }

    [Fact]
    public void Parse_refuses_another_schema_version()
    {
        Assert.Throws<InvalidDataException>(() => NativeReferenceBaseline.Parse("{\"schemaVersion\": 2, \"files\": {}}"));
    }

    private static Dictionary<string, Dictionary<string, int>> Plain(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, int>> files
    ) =>
        files.ToDictionary(
            file => file.Key,
            file => file.Value.ToDictionary(category => category.Key, category => category.Value)
        );
}
