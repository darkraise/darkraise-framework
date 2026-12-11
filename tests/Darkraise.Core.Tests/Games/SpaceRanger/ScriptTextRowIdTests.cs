using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

namespace Darkraise.Tests.Games.SpaceRanger;

/// <summary>RowIdOf names the row Extract would write for a literal, so the script editor can show a literal's
/// Lang.dat row without compiling. Each case is checked against Extract itself.</summary>
public sealed class ScriptTextRowIdTests
{
    private const string Path = "Script.t.";

    private static List<ScriptTextEntry> Table(params (int Id, string Text)[] rows) =>
        rows.Select(r => new ScriptTextEntry { Id = r.Id, Text = r.Text }).ToList();

    // The id Extract writes for the first literal of `code`, or null when it allocates one the table does not hold.
    private static int? Extracted(List<ScriptTextEntry> table, string code)
    {
        string output = new ScriptTextExtractor(table, Path).Extract(code);
        int at = output.IndexOf("CT(\"" + Path, StringComparison.Ordinal);
        if (at < 0)
            return null;
        int start = at + 4 + Path.Length;
        int id = int.Parse(output[start..output.IndexOf('"', start)], CultureInfo.InvariantCulture);
        return table.Any(e => e.Id == id) ? id : null;
    }

    [Fact]
    public void PlainText()
    {
        var table = Table((5, "hello"));
        Assert.Equal(5, ScriptTextExtractor.RowIdOf(table, "hello"));
        Assert.Equal(5, Extracted(table, "DText(\"hello\");"));
    }

    [Fact]
    public void EscapedQuotes()
    {
        var table = Table((5, "a\"b'c"));
        Assert.Equal(5, ScriptTextExtractor.RowIdOf(table, "a~quot~b~apostrophe~c"));
        Assert.Equal(5, Extracted(table, "DText(\"a~quot~b~apostrophe~c\");"));
    }

    [Fact]
    public void LineBreakTagStays()
    {
        var table = Table((5, "a<br>b"));
        Assert.Equal(5, ScriptTextExtractor.RowIdOf(table, "a<br>b"));
        Assert.Equal(5, Extracted(table, "DText(\"a<br>b\");"));
    }

    [Fact]
    public void HoistedRunsShareTheirRow()
    {
        var table = Table((7, "n=<0>"));
        Assert.Equal(7, ScriptTextExtractor.RowIdOf(table, "n=<int1>"));
        Assert.Equal(7, ScriptTextExtractor.RowIdOf(table, "n=<Max(a,b)>"));
        Assert.Equal(7, Extracted(table, "DText(\"n=<int1>\");"));
    }

    [Fact]
    public void PlayerNameIsNotHoisted()
    {
        var table = Table((4, "Hi <Player>"));
        Assert.Equal(4, ScriptTextExtractor.RowIdOf(table, "Hi <shortname(player())>"));
        Assert.Equal(4, Extracted(table, "DText(\"Hi <shortname(player())>\");"));
    }

    [Fact]
    public void DuplicateRowsGiveTheFirst()
    {
        var table = Table((3, "x"), (9, "x"));
        Assert.Equal(3, ScriptTextExtractor.RowIdOf(table, "x"));
        Assert.Equal(3, Extracted(table, "DText(\"x\");"));
    }

    [Fact]
    public void BareMarkerTheTableDoesNotHoldHasNoRow()
    {
        var table = Table((5, "hello"));
        Assert.Null(ScriptTextExtractor.RowIdOf(table, "<0>"));
        Assert.Null(Extracted(table, "DText(\"<0>\");"));
    }

    [Fact]
    public void BareMarkerTheTableHoldsIsThatRow()
    {
        var table = Table((2, "<0>"));
        Assert.Equal(2, ScriptTextExtractor.RowIdOf(table, "<1>"));
        Assert.Equal(2, Extracted(table, "DText(\"<1>\");"));
    }

    [Fact]
    public void UnsavedTextHasNoRow()
    {
        var table = Table((5, "hello"));
        Assert.Null(ScriptTextExtractor.RowIdOf(table, "hullo"));
        Assert.Null(Extracted(table, "DText(\"hullo\");"));
    }

    [Fact]
    public void FormatHeadKeepsAStrayPlaceholder()
    {
        var table = Table((149, "a <1> b"));
        Assert.Equal(149, ScriptTextExtractor.RowIdOf(table, "a <1> b", formatHead: true));
        Assert.Null(ScriptTextExtractor.RowIdOf(table, "a <1> b"));
        Assert.Equal(149, Extracted(table, "DText(Format(\"a <1> b\",x));"));
    }
}
