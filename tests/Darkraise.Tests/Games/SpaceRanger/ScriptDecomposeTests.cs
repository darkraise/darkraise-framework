using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Derive;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ScriptDecomposeTests
{
    /// <summary>Derive a source and require the bytes not to move, whatever the decomposer decided.</summary>
    private static ScriptSourceDocument Derive(ScriptSourceDocument source)
    {
        var first = ScriptCompiler.Compile(source, new ScriptCompileOptions { Version = 8 });
        var result = ScriptDeriver.Derive(
            ScrReader.Read(first.Script),
            new ScriptDeriveOptions { ScriptName = source.ScriptName, Text = first.Text }
        );

        Assert.Empty(result.Diagnostics);
        Assert.Equal(first.Script, ScriptCompiler.Compile(result.Document, new ScriptCompileOptions { Version = 8 }).Script);
        return result.Document;
    }

    private static ScriptSourceDocument DeriveWith(string section, string code)
    {
        var source = ScrStructureTests.Quest();
        ScrStructureTests.CodeRoot(source, section, code);
        return Derive(source);
    }

    private static int Count(ScriptSourceDocument document, string type) => document.Objects.Count(o => o.Type == type);

    /// <summary>
    /// A block can only be recovered when the binary carries the canonical shape the emitter writes —
    /// "if(" with no space, ") {", a closing brace on its own line — and that shape only ever comes
    /// from a real Tif node. So the fixture plants one, rather than writing an if-block as text.
    /// </summary>
    private static ScriptSourceDocument WithBranch(string type, string condition)
    {
        var source = ScrStructureTests.Quest();
        var root = ScrStructureTests.CodeRoot(source, "Turn", "GRun();");

        var branch = new ScriptObject
        {
            Id = source.Objects.Count,
            Type = type,
            Category = ScriptCategories.CategoryFor(type)!,
            PosY = source.Objects.Count * 40,
        };
        ScriptPayload.SetLines(branch.Payload, "Code", [condition]);
        source.Objects.Add(branch);
        source.Links.Add(new ScriptLink { Begin = root.Id, End = branch.Id });

        var body = ScrStructureTests.CodeRoot(source, "Turn", "b=1;");
        source.Links.Add(new ScriptLink { Begin = branch.Id, End = body.Id });
        return source;
    }

    [Fact]
    public void ASequenceOfStatementsBecomesAChain()
    {
        int baseline = Count(Derive(ScrStructureTests.Quest()), "Top");

        Assert.Equal(baseline + 3, Count(DeriveWith("Turn", "GRun();\r\nb=1;\r\nc=2;"), "Top"));
    }

    [Fact]
    public void ATifBecomesATifWithABareCondition()
    {
        var derived = Derive(WithBranch("Tif", "a>0"));
        var branch = Assert.Single(derived.Objects.Where(o => o.Type == "Tif"));

        Assert.Equal("a>0", ScriptPayload.JoinedText(branch.Payload, "Code"));
    }

    [Fact]
    public void ATwhileBecomesATwhile() => Assert.Equal(1, Count(Derive(WithBranch("Twhile", "!PlayerBridge()")), "Twhile"));

    [Fact]
    public void AnIfWrittenAsTextStaysOpaque()
    {
        // Two independent reasons, either alone enough: the emitter writes every statement before any
        // block, and it writes "if(" where the author wrote "if (". Staying opaque is the supported
        // outcome and must not be reported as a problem.
        int baseline = Count(Derive(ScrStructureTests.Quest()), "Top");
        var derived = DeriveWith("Turn", "GRun();\r\nif (a>0) {\r\n  b=1;\r\n}\r\nc=2;");

        Assert.Equal(baseline + 1, Count(derived, "Top"));
        Assert.Equal(0, Count(derived, "Tif"));
    }

    [Fact]
    public void AnIndexFormChangeStateAndItsExitBecomeALink()
    {
        // A source cannot write this pair as text: the emitter synthesizes both lines from a link, so
        // the fixture plants the link and the assertion is that derivation recovers it.
        var source = ScrStructureTests.Quest();
        var root = ScrStructureTests.CodeRoot(source, "Turn", "GRun();");
        source.Links.Add(new ScriptLink { Begin = root.Id, End = source.Objects.First(o => o.Type == "TState").Id });

        var derived = Derive(source);
        var state = Assert.Single(derived.Objects.Where(o => o.Type == "TState"));

        Assert.Contains(derived.Links, l => l.End == state.Id && derived.FindById(l.Begin)?.Type == "Top");
    }

    [Fact]
    public void ANameFormChangeStateStaysALiteralStatement()
    {
        // The emitter only ever writes the index form, so turning this into a link would re-emit
        // ChangeState(0) and change the bytes. Staying text is the correct outcome.
        var derived = DeriveWith("Turn", "GRun();\r\nChangeState('Patrol');");

        Assert.DoesNotContain(
            derived.Links,
            l => derived.FindById(l.End)?.Type == "TState" && derived.FindById(l.Begin)?.Type == "Top"
        );
    }

    [Fact]
    public void AnUnrecognisedShapeStaysOpaque()
    {
        int baseline = Count(Derive(ScrStructureTests.Quest()), "Top");

        Assert.Equal(baseline + 1, Count(DeriveWith("Turn", "switch (a) {\r\n  case 1: b=1;\r\n}"), "Top"));
    }
}
