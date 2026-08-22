using System;
using System.Collections.Generic;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ScriptTextInlinerTests
{
    private const string Path = "Script.t.";

    private static ScriptTextInliner Inliner(params (int Id, string Text)[] rows)
    {
        var table = new List<ScriptTextEntry>();
        foreach (var (id, text) in rows)
            table.Add(new ScriptTextEntry { Id = id, Text = text });

        return new ScriptTextInliner(table, Path);
    }

    [Fact]
    public void BareReferenceBecomesADoubleQuotedLiteral() =>
        Assert.Equal("DText(\"hello\");", Inliner((5, "hello")).Inline("DText(CT(\"Script.t.5\"));"));

    [Fact]
    public void QuotesAndApostrophesAreReEscaped() =>
        Assert.Equal("DText(\"a~quot~b~apostrophe~c\");", Inliner((5, "a\"b'c")).Inline("DText(CT(\"Script.t.5\"));"));

    [Fact]
    public void FormatWrapperRestoresTheHoistedRun() =>
        Assert.Equal("DText(\"n=<int1>\");", Inliner((7, "n=<0>")).Inline("DText(Format(CT(\"Script.t.7\"),\"<0>\",int1));"));

    [Fact]
    public void SeveralHoistedRunsAreRestoredInOrder() =>
        Assert.Equal(
            "DText(\"<a> and <b>\");",
            Inliner((7, "<0> and <1>")).Inline("DText(Format(CT(\"Script.t.7\"),\"<0>\",a,\"<1>\",b));")
        );

    [Fact]
    public void AnExpressionWithCommasAndParensSurvives() =>
        Assert.Equal(
            "DText(\"n=<Max(a,b)>\");",
            Inliner((7, "n=<0>")).Inline("DText(Format(CT(\"Script.t.7\"),\"<0>\",Max(a,b)));")
        );

    [Fact]
    public void SingleQuotedTextIsUntouched() =>
        Assert.Equal("DAnswer('restart');", Inliner((5, "hello")).Inline("DAnswer('restart');"));

    [Fact]
    public void AReferenceToAnotherScriptIsLeftAlone() =>
        Assert.Equal("DText(CT(\"Script.other.5\"));", Inliner((5, "hello")).Inline("DText(CT(\"Script.other.5\"));"));

    [Fact]
    public void ANestedCtBecomesAQuotedArgument() =>
        Assert.Equal("DText(CT(\"a path\"));", Inliner((5, "a path")).Inline("DText(CT(CT(\"Script.t.5\")));"));

    [Fact]
    public void AMissingRowIsDiagnosedAndLeftAsItStands()
    {
        var inliner = Inliner((5, "hello"));

        Assert.Equal("DText(CT(\"Script.t.9\"));", inliner.Inline("DText(CT(\"Script.t.9\"));"));
        Assert.Single(inliner.Diagnostics);
    }

    [Fact]
    public void ReferencedRecordsEveryIdTheCodeUsed()
    {
        var inliner = Inliner((5, "hello"), (7, "n=<0>"));
        inliner.Inline("DText(CT(\"Script.t.5\"));DText(Format(CT(\"Script.t.7\"),\"<0>\",a));");

        Assert.Equal(new[] { 5, 7 }, inliner.Referenced.OrderBy(i => i));
    }

    [Fact]
    public void InliningIsTheInverseOfExtraction()
    {
        const string original = "DText(\"a~quot~b\");DText(\"n=<int1>\");DAnswer('restart');";
        var extractor = new ScriptTextExtractor([], Path);
        string extracted = extractor.Extract(original);

        Assert.Equal(original, new ScriptTextInliner(extractor.Table, Path).Inline(extracted));
    }

    [Fact]
    public void AHoistedSingleQuotedLiteralIsFoldedBackTogether()
    {
        // A single quote is never extracted, so the extractor keeps the literal and only hoists its
        // embedded expression -- leaving a real "<0>" placeholder in the emitted code. Left alone, the
        // next compile extracts THAT and wraps the call in a second Format.
        Assert.Equal(
            "DText(' <UselessItems(x)></color>');",
            Inliner().Inline("DText(Format(' <0></color>',\"<0>\",UselessItems(x)));")
        );
    }

    [Fact]
    public void SeveralHoistedRunsInOneSingleQuotedLiteralAreFolded() =>
        Assert.Equal("DText('<a> and <b>');", Inliner().Inline("DText(Format('<0> and <1>',\"<0>\",a,\"<1>\",b));"));

    [Fact]
    public void AnExpressionThatLooksLikeALaterPlaceholderIsNotClobbered()
    {
        // Mod_ExpAcryn.scr: the first hoisted expression is the literal 1, so a sequential
        // String.Replace turns <0> into <1> and the next replacement then overwrites it.
        Assert.Equal(
            "DText(\"<1> of <n>\");",
            Inliner((7, "<0> of <1>")).Inline("DText(Format(CT(\"Script.t.7\"),\"<0>\",1,\"<1>\",n));")
        );
    }

    [Fact]
    public void AFormatWhoseHeadCarriesNoPlaceholderIsLeftAlone()
    {
        // A hand-written Format that merely starts with a single-quoted argument. Folding it would drop
        // a wrapper the author wrote, and the recompile would then emit no Format at all.
        const string handWritten = "DText(Format('plain',\"<0>\",x));";

        Assert.Equal(handWritten, Inliner().Inline(handWritten));
    }

    [Fact]
    public void InliningIsTheInverseOfExtractionForASingleQuotedHoist()
    {
        // The end-to-end shape Mod_EvoAmmoBox trips on: extract, inline, and require the original back.
        const string original = "DText('a <n(x)> b');";
        var extractor = new ScriptTextExtractor([], Path);
        string extracted = extractor.Extract(original);

        Assert.Contains("Format('a <0> b'", extracted, StringComparison.Ordinal);
        Assert.Equal(original, new ScriptTextInliner(extractor.Table, Path).Inline(extracted));
    }
}
