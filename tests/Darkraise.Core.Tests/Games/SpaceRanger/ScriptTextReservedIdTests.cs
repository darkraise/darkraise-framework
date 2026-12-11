using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

namespace Darkraise.Tests.Games.SpaceRanger;

/// <summary>Reserved ids belong to rows another script writes into the same Lang.dat table: new text never takes one,
/// and text the table already holds keeps its id.</summary>
public sealed class ScriptTextReservedIdTests
{
    private const string Path = "Script.t.";

    private static List<ScriptTextEntry> Table(params (int Id, string Text)[] rows) =>
        rows.Select(r => new ScriptTextEntry { Id = r.Id, Text = r.Text }).ToList();

    [Fact]
    public void NewTextSkipsReservedIds()
    {
        var extractor = new ScriptTextExtractor(Table((0, "kept")), Path, reserved: new HashSet<int> { 1, 2, 4 });
        string output = extractor.Extract("DText(\"kept\");DText(\"first\");DText(\"second\");");
        Assert.Contains("CT(\"Script.t.0\")", output);
        Assert.Contains("CT(\"Script.t.3\")", output);
        Assert.Contains("CT(\"Script.t.5\")", output);
        Assert.Equal([0, 3, 5], extractor.Table.Select(e => e.Id).OrderBy(id => id));
    }

    [Fact]
    public void ExistingTextKeepsAReservedId()
    {
        var extractor = new ScriptTextExtractor(Table((1, "shared")), Path, reserved: new HashSet<int> { 1 });
        Assert.Contains("CT(\"Script.t.1\")", extractor.Extract("DText(\"shared\");"));
    }

    [Fact]
    public void NoReservationKeepsTheOldNumbering()
    {
        var extractor = new ScriptTextExtractor(Table((0, "kept")), Path);
        Assert.Contains("CT(\"Script.t.1\")", extractor.Extract("DText(\"new\");"));
    }
}
