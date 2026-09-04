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

    [Fact]
    public void TheNewHeaderKeysAreOmittedWhenTheyAreDefault()
    {
        string text = RsonWriter.Write(Document("Mod_X", ""));

        Assert.DoesNotContain("ScriptTextPreserve", text, StringComparison.Ordinal);
        Assert.DoesNotContain("ScriptLossyReason", text, StringComparison.Ordinal);
    }

    [Fact]
    public void TheNewHeaderKeysRoundTripWhenSet()
    {
        var doc = Document("Mod_X", "");
        doc.PreserveTextReferences = true;
        doc.LossyReason = "a block does not reproduce";

        var back = RsonReader.Read(RsonWriter.Write(doc));

        Assert.True(back.PreserveTextReferences);
        Assert.Equal("a block does not reproduce", back.LossyReason);
    }

    /// <summary>A key the reader does not know is filed under UnknownHeaderFields and re-emitted by the
    /// unknown-fields pass, so the next write emits it TWICE and the document opens read-only. Writing
    /// the round trip out is the only thing that catches a missing KnownHeaderKeys entry.</summary>
    [Fact]
    public void TheNewHeaderKeysAreWrittenExactlyOnce()
    {
        var doc = Document("Mod_X", "");
        doc.PreserveTextReferences = true;
        doc.LossyReason = "a block does not reproduce";

        string once = RsonWriter.Write(doc);
        Assert.Equal(once, RsonWriter.Write(RsonReader.Read(once)));
    }

    /// <summary>RScript 4.15f's decompiler writes a scalar ("ConstellationCount") inside the
    /// Visual.Objects group beside the category arrays. Reading it as a category array threw and
    /// made every decompiled file unopenable; it must read, and write back in the same place.</summary>
    [Fact]
    public void AScalarInsideTheObjectGroupRoundTrips()
    {
        const string text = """
            {
              "FileID":  1,
              "FileVersion":  8,
              "ViewPos.x":  0,
              "ViewPos.y":  0,
              "ScriptName":  "Mod_X",
              "ScriptFileOut":  "",
              "ScriptTextOut":  "",
              "Visual.Objects":  
              [
                {
                  "ConstellationCount":  0,
                  "Variables":      
                  [
                    {
                      "Type":  "TVar",
                      "Name":  "v",
                      "Pos.x":  0,
                      "Pos.y":  0,
                      "Parent":  -1,
                      "#":  0
                    }      
                  ]    
                }  
              ]
            }
            """;

        var doc = RsonReader.Read(text);

        Assert.Single(doc.Objects);
        Assert.Equal(0, doc.UnknownObjectGroupFields["ConstellationCount"].GetInt32());

        string back = RsonWriter.Write(doc);
        Assert.Contains("\"ConstellationCount\"", back, StringComparison.Ordinal);
        Assert.True(
            back.IndexOf("ConstellationCount", StringComparison.Ordinal) < back.IndexOf("\"Variables\"", StringComparison.Ordinal)
        );
        Assert.Single(RsonReader.Read(back).Objects);
    }
}
