using System;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class RsonRoundTripTests
{
    private static ScriptSourceDocument Document(string scriptName, string textTableName) =>
        new()
        {
            FileId = 0x22334455,
            FileVersion = 8,
            ScriptName = scriptName,
            TextTableName = textTableName,
        };

    [Fact]
    public void TextTableNameIsOmittedWhenItMatchesTheScriptName()
    {
        Assert.DoesNotContain("ScriptTextName", RsonWriter.Write(Document("Mod_X", "Mod_X")), StringComparison.Ordinal);
        Assert.DoesNotContain("ScriptTextName", RsonWriter.Write(Document("Mod_X", "")), StringComparison.Ordinal);
    }

    [Fact]
    public void TextTableNameRoundTripsWhenItDiffersFromTheScriptName()
    {
        string text = RsonWriter.Write(Document("Mod_Clone", "Mod_Original"));

        Assert.Contains("\"ScriptTextName\"", text, StringComparison.Ordinal);
        Assert.Equal("Mod_Original", RsonReader.Read(text).TextTableName);
    }

    /// <summary>A document that never carried the key reads back with it empty rather than echoing
    /// ScriptName, so the writer's omission test stays meaningful after a round trip.</summary>
    [Fact]
    public void AnAbsentTextTableNameReadsBackEmpty()
    {
        string text = RsonWriter.Write(Document("Mod_X", ""));

        Assert.Equal("", RsonReader.Read(text).TextTableName);
    }
}
