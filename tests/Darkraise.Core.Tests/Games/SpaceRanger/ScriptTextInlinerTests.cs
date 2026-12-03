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

    /// <summary>
    /// PC_part0: row 118 reads "…you have &lt;Money&gt; cr…" and carries no positional placeholder, so
    /// the caller's Format argument has nowhere to substitute. Folding the wrapper deletes the
    /// argument outright; the wrapper has to survive instead.
    /// </summary>
    [Fact]
    public void AWrapperWhosePlaceholderIsAbsentFromTheRowSurvives()
    {
        var rows = new[]
        {
            new ScriptTextEntry { Id = 118, Text = "you have <Money> cr" },
        };
        const string original = "gInject('', Format(CT(\"Script.t.118\"),\"<0>\",SubCrackCost()), '', 8, 0);";

        string inlined = new ScriptTextInliner(rows, Path).Inline(original);
        Assert.Contains("SubCrackCost()", inlined, StringComparison.Ordinal);

        Assert.Equal(original, new ScriptTextExtractor(rows, Path).Extract(inlined));
    }

    /// <summary>The normal case must keep folding: the placeholder IS in the row, so the argument goes
    /// back into the text and no wrapper survives.</summary>
    [Fact]
    public void AWrapperWhosePlaceholderIsPresentStillFolds()
    {
        var rows = new[]
        {
            new ScriptTextEntry { Id = 5, Text = "a <0> b" },
        };
        const string original = "DText(Format(CT(\"Script.t.5\"),\"<0>\",expr));";

        Assert.Equal("DText(\"a <expr> b\");", new ScriptTextInliner(rows, Path).Inline(original));
        Assert.Equal(original, new ScriptTextExtractor(rows, Path).Extract("DText(\"a <expr> b\");"));
    }

    /// <summary>
    /// Mod_ExpAcryn and mod_invaders: the hoisted expression is the literal <c>0</c> and its
    /// placeholder is <c>&lt;0&gt;</c>, so Substitute — which puts an expression back INSIDE its angle
    /// brackets — restores text byte-identical to the row. Matching that whole would drop the Format
    /// wrapper, so a surviving positional placeholder has to send it through Hoist instead.
    /// </summary>
    [Fact]
    public void ARestoredTemplateWhoseExpressionEqualsItsPlaceholderKeepsItsWrapper()
    {
        var rows = new[]
        {
            new ScriptTextEntry { Id = 642, Text = "hello <0> world" },
        };
        const string original = "Ether(0, '', Format(CT(\"Script.t.642\"),\"<0>\",0));";

        string inlined = new ScriptTextInliner(rows, Path).Inline(original);
        Assert.Equal("Ether(0, '', \"hello <0> world\");", inlined);

        Assert.Equal(original, new ScriptTextExtractor(rows, Path).Extract(inlined));
    }

    /// <summary>
    /// mod_invaders: row 2 IS the text <c>&lt;0&gt;</c>, so <c>Format(CT(2),"&lt;0&gt;",1)</c> folds to
    /// the literal <c>"&lt;1&gt;"</c> — a different index than the row, but hoisting it yields body
    /// <c>&lt;0&gt;</c> and argument 1, which is the call it came from. A bare placeholder must not be
    /// short-circuited as a marker when the table holds the row it would hoist to.
    /// </summary>
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void ABarePlaceholderRowRoundTripsAtAnyArgumentIndex(int argument)
    {
        // The wrapper only folds when Format( sits immediately before the reference, which is the
        // shape mod_invaders ships: the call fills an outer argument slot.
        var rows = new[]
        {
            new ScriptTextEntry { Id = 2, Text = "<0>" },
        };
        string original = $"Ether(0, Format(CT(\"Script.t.2\"),\"<0>\",{argument}), x);";

        string inlined = new ScriptTextInliner(rows, Path).Inline(original);
        Assert.Equal(original, new ScriptTextExtractor(rows, Path).Extract(inlined));
    }

    /// <summary>The other reading of the same shape: with no such row, a bare placeholder beside a
    /// preserved wrapper is this extractor's own marker and must stay verbatim rather than allocating
    /// a junk row for "&lt;0&gt;".</summary>
    [Fact]
    public void ABarePlaceholderStaysAMarkerWhenNoRowClaimsIt()
    {
        var rows = new[]
        {
            new ScriptTextEntry { Id = 118, Text = "you have <Money> cr" },
        };
        const string original = "gInject('', Format(CT(\"Script.t.118\"),\"<0>\",SubCrackCost()), '', 8, 0);";

        string inlined = new ScriptTextInliner(rows, Path).Inline(original);
        string back = new ScriptTextExtractor(rows, Path).Extract(inlined);

        Assert.Equal(original, back);
        Assert.DoesNotContain("Script.t.119", back, StringComparison.Ordinal); // no row invented for "<0>"
    }

    /// <summary>
    /// PC_final row 149 carries a stray <c>&lt;1&gt;</c> the call never fills, so the inliner preserves
    /// the wrapper — and the literal then sits as that wrapper's head. Hoisting it would invent a row
    /// and nest a second Format around one the code already has, so a Format head keeps its row even
    /// with a positional placeholder still in it.
    /// </summary>
    [Fact]
    public void APreservedWrapperHeadKeepsItsRowDespiteAStrayPlaceholder()
    {
        var rows = new[]
        {
            new ScriptTextEntry { Id = 149, Text = "hello <1> world" },
        };
        const string original = "DText(Format(CT(\"Script.t.149\"),\"<0>\",ShipName(Player())));";

        string inlined = new ScriptTextInliner(rows, Path).Inline(original);
        Assert.Equal("DText(Format(\"hello <1> world\",\"<0>\",ShipName(Player())));", inlined);

        string back = new ScriptTextExtractor(rows, Path).Extract(inlined);
        Assert.Equal(original, back);
        Assert.DoesNotContain("Format(Format(", back, StringComparison.Ordinal);
    }

    /// <summary>
    /// Mod_RefKillingPBFix ships <c>NewsAdd(Format(CT(...),'system',Name(...)));</c> — a wrapper the
    /// AUTHOR wrote, whose placeholder is single-quoted and named rather than the double-quoted
    /// <c>"&lt;N&gt;"</c> the extractor emits. It is not the extractor's own shape, so it is left alone
    /// and only the reference is inlined; failing to read it is not a reason to give up on the file.
    /// </summary>
    [Fact]
    public void AHandWrittenWrapperWithANamedPlaceholderIsLeftAlone()
    {
        var rows = new[]
        {
            new ScriptTextEntry { Id = 0, Text = "war in <system>" },
        };
        const string original = "NewsAdd(Format(CT(\"Script.t.0\"),'system',Name(GalaxyStar(tdwd-1))));";
        var inliner = new ScriptTextInliner(rows, Path);

        string inlined = inliner.Inline(original);
        Assert.Equal("NewsAdd(Format(\"war in <system>\",'system',Name(GalaxyStar(tdwd-1))));", inlined);
        Assert.Empty(inliner.Diagnostics);

        Assert.Equal(original, new ScriptTextExtractor(rows, Path).Extract(inlined));
    }

    /// <summary>A literal with no matching row must hoist exactly as it always did, so the pre-match
    /// cannot quietly disable hoisting for genuinely new text.</summary>
    [Fact]
    public void AFreshLiteralWithNoMatchingRowStillHoists() =>
        Assert.Equal(
            "DText(Format(CT(\"Script.t.0\"),\"<0>\",Money));",
            new ScriptTextExtractor([], Path).Extract("DText(\"you have <Money> cr\");")
        );

    [Fact]
    public void PreserveModeLeavesEveryReferenceExactlyAsItStands()
    {
        var rows = new[]
        {
            new ScriptTextEntry { Id = 5, Text = "hello" },
        };
        const string original = "DText(CT(\"Script.t.5\"));DText(Format(CT(\"Script.t.5\"),\"<0>\",x));";
        var inliner = new ScriptTextInliner(rows, Path, preserve: true);

        Assert.Equal(original, inliner.Inline(original));
        Assert.Empty(inliner.Diagnostics);
        Assert.Empty(inliner.Referenced);
    }

    [Fact]
    public void PreserveModeExtractsNothingAndBuildsNoTable()
    {
        var rows = new[]
        {
            new ScriptTextEntry { Id = 5, Text = "hello" },
        };
        const string original = "DText(CT(\"Script.t.5\"));DText(\"fresh text\");DText('a <n(x)> b');";
        var extractor = new ScriptTextExtractor(rows, Path, preserve: true);

        Assert.Equal(original, extractor.Extract(original));
        Assert.Empty(extractor.Table);
    }

    [Fact]
    public void WhitespaceInsideAKnownTagStaysInTheText()
    {
        Assert.True(ScriptTextExtractor.IsDisplayTag("<br >"));
        Assert.True(ScriptTextExtractor.IsDisplayTag("< br>"));
        Assert.True(ScriptTextExtractor.IsDisplayTag("< clr >"));
    }

    [Fact]
    public void AWellFormedKnownTagIsStillExempt()
    {
        // The paired positive: proves the rewrite did not simply return true for everything.
        Assert.True(ScriptTextExtractor.IsDisplayTag("<br>"));
        Assert.True(ScriptTextExtractor.IsDisplayTag("<PlayerFull>"));
        Assert.False(ScriptTextExtractor.IsDisplayTag("<crl>"));
        Assert.False(ScriptTextExtractor.IsDisplayTag("<Player <br>"));
        Assert.False(ScriptTextExtractor.IsDisplayTag("<0>"));
    }

    [Fact]
    public void TheColourRuleStillMatchesAMergedRun()
    {
        // Unchanged behaviour, pinned so the port cannot quietly swap Contains for StartsWith.
        Assert.True(ScriptTextExtractor.IsDisplayTag("<color=FFFFFF>"));
        Assert.True(ScriptTextExtractor.IsDisplayTag("<x </color>"));
    }

    [Fact]
    public void AMalformedRunMakesARowUnreproducible()
    {
        // Exercised on the FOLD path: off it the row is inlined verbatim and round-trips whatever it
        // holds, so a non-folding reference here would pin nothing.
        var rows = new Dictionary<int, string> { [5] = "hello <crl>world <0>" };
        string code = "Format(CT(\"Script.T.5\"),\"<0>\",Name())";
        Assert.Equal([5], ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void ACleanRowIsReproducible()
    {
        // Paired negative: same fold path, same shape, a display tag instead of a misspelling. Proves
        // the walk reaches the row at all and does not report everything that folds.
        var rows = new Dictionary<int, string> { [5] = "hello <br>world <0>" };
        string code = "Format(CT(\"Script.T.5\"),\"<0>\",Name())";
        Assert.Empty(ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void AnUnbackedMarkerUnderAFoldingWrapperIsUnreproducible()
    {
        var rows = new Dictionary<int, string> { [7] = "a <0> b <1> c" };
        string code = "Format(CT(\"Script.T.7\"),\"<0>\",Name())";
        Assert.Equal([7], ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void AnUnbackedMarkerUnderANonFoldingWrapperIsLeftAlone()
    {
        // The PC_final row 149 shape. The wrapper supplies "<9>", which the row does not contain, so
        // Placeholders fails, the wrapper does not fold, and the row survives the round trip untouched.
        var rows = new Dictionary<int, string> { [149] = "a <1> b" };
        string code = "Format(CT(\"Script.T.149\"),\"<9>\",Name())";
        Assert.Empty(ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void EveryMarkerBackedByAFoldingWrapperIsReproducible()
    {
        var rows = new Dictionary<int, string> { [8] = "a <0> b" };
        string code = "Format(CT(\"Script.T.8\"),\"<0>\",Name())";
        Assert.Empty(ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void ATwoCharacterRunIsTooShortToHoistAndIsReproducible()
    {
        // Mirrors ScriptTextExtractor.HoistRun's own `run.Length < 3` short-circuit, which fires
        // BEFORE IsExempt: a bare "<>" is left in the row text untouched, never hoisted into a table
        // row, so it round-trips fine even though IsDisplayTag("<>") returns false.
        var rows = new Dictionary<int, string> { [11] = "before <> after <0>" };
        string code = "Format(CT(\"Script.T.11\"),\"<0>\",Name())";
        Assert.Empty(ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void AThreeCharacterMalformedRunIsUnreproducible()
    {
        // Paired positive for the length guard above: one character longer, past HoistRun's
        // shortest-run exemption, an unrecognised run is still reported.
        var rows = new Dictionary<int, string> { [12] = "before <z> after <0>" };
        string code = "Format(CT(\"Script.T.12\"),\"<0>\",Name())";
        Assert.Equal([12], ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void AnUnclosedRunCopiesVerbatimAndIsReproducible()
    {
        // Mirrors ScriptTextExtractor.Hoist, which breaks the scan at an unclosed '<' and copies
        // the tail verbatim on both the extract and inline paths - "HP < 100" round-trips
        // byte-exactly and must not flip the whole row into preserve mode.
        // The marker leads so the unclosed '<' has no '>' anywhere after it; trailing it would let
        // the scan close the run on the marker's own bracket and test something else entirely.
        var rows = new Dictionary<int, string> { [13] = "<0> HP < 100" };
        string code = "Format(CT(\"Script.T.13\"),\"<0>\",Name())";
        Assert.Empty(ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void AMalformedClosedRunInTheSamePositionIsStillUnreproducible()
    {
        // Paired positive: proves the fix stops reporting the specific unclosed shape rather than
        // suppressing everything - a genuinely malformed CLOSED run at the same position still fires.
        var rows = new Dictionary<int, string> { [14] = "<0> HP <bogus> 100" };
        string code = "Format(CT(\"Script.T.14\"),\"<0>\",Name())";
        Assert.Equal([14], ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void AnUnrecognisedRunOffTheFoldPathIsLeftAlone()
    {
        // The PC_final row 193 shape, measured across the corpus: the row really does ship with
        // <Money> in its stored text, and the reference wrapping it does not fold. The inliner puts
        // the row back verbatim inside that wrapper, and re-extraction's `matched` shortcut maps the
        // hoisted result onto the same row with the same arguments, so the file round-trips exactly.
        var rows = new Dictionary<int, string> { [193] = "you have <Money> cr in your account" };
        Assert.Empty(ScriptTextInliner.UnreproducibleRows("CT(\"Script.T.193\")", rows, "Script.T."));
    }

    [Fact]
    public void TheSameUnrecognisedRunUnderAFoldingWrapperIsReported()
    {
        // Paired positive for the fold-path restriction: the identical run in the identical row is
        // still reported once a wrapper folds, because folding substitutes only the digit markers and
        // leaves the run to be renumbered on re-extraction. Without this pair, a fix that stopped
        // reporting ENTIRELY would pass the negative above.
        var rows = new Dictionary<int, string> { [193] = "you have <Money> cr in your account <0>" };
        string code = "Format(CT(\"Script.T.193\"),\"<0>\",Name())";
        Assert.Equal([193], ScriptTextInliner.UnreproducibleRows(code, rows, "Script.T."));
    }

    [Fact]
    public void AnUnfoldedWrapperWithBareMarkerArgumentsIsReported()
    {
        // The Mod_ExpRepair / Mod_ShuMiniBoss shape: References leaves a CT-reference wrapper
        // unfolded when the row text doesn't actually contain every placeholder its own argument
        // list names, so Literal emits the row text double-quoted and raw, and the argument literals
        // survive into the recompile untouched.
        Assert.True(ScriptTextInliner.HasUnfoldedBareMarkerWrapper("Format(\"a b\",\"<9>\",0)"));
    }

    [Fact]
    public void AFoldedWrapperIsNotReported()
    {
        // Paired positive: same shape, but the placeholder IS in the head, so References would have
        // folded the whole CT(...) wrapper away before any Format(...) wrapper could ever reach here.
        Assert.False(ScriptTextInliner.HasUnfoldedBareMarkerWrapper("Format(\"a <0> b\",\"<0>\",0)"));
    }

    [Fact]
    public void AnUnfoldedWrapperWithNamedArgumentsIsNotReported()
    {
        // mod_invaders' protection: an argument list naming something other than a bare marker
        // cannot defeat the guard, however un-folded its wrapper is.
        Assert.False(ScriptTextInliner.HasUnfoldedBareMarkerWrapper("Format(\"a b\",\"system\",Name())"));
    }

    [Fact]
    public void CodeWithNoWrapperIsNotReported() =>
        Assert.False(ScriptTextInliner.HasUnfoldedBareMarkerWrapper("CT(\"Script.T.5\")"));

    [Fact]
    public void TheRealShuMiniBossFragmentIsReported()
    {
        // A verbatim fragment of Mod_ShuMiniBoss.scr's actual derived source (row 17's wrapper),
        // captured via MODDER_SCRIPTDIFFPROBE against .../SRHD-Mods-Collection/Old_Translations/
        // ShusRangers/ShuMiniBoss/DATA/Script/Mod_ShuMiniBoss.scr. The row's own text carries a
        // malformed "< 2>" run (a stray space) rather than the "<2>" its own argument list names,
        // which is exactly why References leaves this wrapper unfolded.
        const string fragment =
            "DText(Format(\"Neural communication network error.<br>Possible cause: failure of "
            + "directive control channel of autonomous unit <0>.<br>Prior failure directive: "
            + "extermination of <1>.<br>Troubleshooting service unavailable, possible cause: "
            + "personality matrix corruption < 2>.<br>Logical Overwrite: Execution of a directive "
            + "that preceded a malfunction, followed by self-destruction of an autonomous combat "
            + "unit.\",\"<0>\",Name(GroupToShip(TrancGroup)),\"<1>\",Name(GroupToShip(PlayerGroup)),"
            + "\"<2>\",Name(GroupToShip(TrancGroup))));";

        Assert.True(ScriptTextInliner.HasUnfoldedBareMarkerWrapper(fragment));
    }
}
