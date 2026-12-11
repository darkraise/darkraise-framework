using System;
using System.Linq;
using Darkraise.Games.SpaceRanger.Res.Formats.Scr;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ScriptCompilerTextTests
{
    /// <summary>The message's text lives under "Msg" — WriteDialogMessages reads that key, so a
    /// document built with any other one compiles to a script with no translatable text at all.</summary>
    private static ScriptSourceDocument WithOneMessage(string scriptName, string textTableName)
    {
        var doc = new ScriptSourceDocument
        {
            FileId = 0x22334455,
            FileVersion = 8,
            ScriptName = scriptName,
            TextTableName = textTableName,
        };

        var dialog = new ScriptObject
        {
            Id = 0,
            Type = "TDialog",
            Category = "TDialog",
            Name = "d",
        };
        var message = new ScriptObject
        {
            Id = 1,
            Type = "TDialogMsg",
            Category = "TDialogMsg",
            Name = "m",
        };
        ScriptPayload.SetText(message.Payload, "Msg", "hello");

        doc.Objects.Add(dialog);
        doc.Objects.Add(message);
        return doc;
    }

    private static string AllCode(byte[] compiled)
    {
        var script = ScrReader.Read(compiled);
        return string.Join("\n", script.CodeSpans.Select(script.GetCode));
    }

    [Fact]
    public void ReferencesNameTheDocumentsTextTable()
    {
        var result = ScriptCompiler.Compile(
            WithOneMessage("Mod_Clone", "Mod_Original"),
            new ScriptCompileOptions { Version = 8 }
        );

        Assert.Contains(result.Text, e => e.Text == "hello");
        Assert.Contains("Script.Mod_Original.", AllCode(result.Script), StringComparison.Ordinal);
        Assert.DoesNotContain("Script.Mod_Clone.", AllCode(result.Script), StringComparison.Ordinal);
    }

    [Fact]
    public void AnOverrideStillWins()
    {
        var options = new ScriptCompileOptions { Version = 8, ScriptNameOverride = "Mod_Explicit" };
        var result = ScriptCompiler.Compile(WithOneMessage("Mod_Clone", "Mod_Original"), options);

        Assert.Contains("Script.Mod_Explicit.", AllCode(result.Script), StringComparison.Ordinal);
    }

    /// <summary>
    /// Mod_RefLandingCost stores its message as <c>DText(Format(CT(...),"&lt;0&gt;",counting));</c>.
    /// The row carries no positional placeholder, so the inliner cannot fold that wrapper and the
    /// arguments are real code the model has to keep beside the text and put back on compile.
    /// </summary>
    [Fact]
    public void AMessageWithFormatArgumentsKeepsItsWrapper()
    {
        var doc = WithOneMessage("Mod_Plain", "");
        var message = doc.Objects.First(o => o.Type == "TDialogMsg");
        ScriptPayload.SetText(message.Payload, "Msg.Args", "\"<0>\",counting");

        string code = AllCode(ScriptCompiler.Compile(doc, new ScriptCompileOptions { Version = 8 }).Script);

        Assert.Contains("DText(Format(", code, StringComparison.Ordinal);
        Assert.Contains("\"<0>\",counting));", code, StringComparison.Ordinal);
    }

    /// <summary>The four shapes BuildAnswerSpan writes. Mod_ExpCB stores <c>DAnswer('');</c>, which the
    /// empty-name branch used to emit double-quoted and the extractor then turned into a CT() reference
    /// to an empty string no table holds.</summary>
    [Theory]
    [InlineData("", "", "DAnswer('');\r\n")]
    [InlineData("", "hi", "DAnswer(\"hi\");\r\n")]
    [InlineData("", " ", "DAnswer(\" \");\r\n")]
    [InlineData("main", "hi", "DAnswer('main');\r\n")]
    [InlineData(" ", "", "DAnswer(' ');\r\n")]
    [InlineData("restart", "go", "DAnswer('restart~'+\"go\");\r\n")]
    public void AnswerSpansMatchTheirCorpusShapes(string name, string message, string expected) =>
        Assert.Equal(expected, ScriptCompiler.BuildAnswerSpan(name, message, ""));

    /// <summary>
    /// MS_Begin stores <c>DAnswer(Format("Can I go fight now?","&lt;0&gt;",tstr1));</c>. The row carries
    /// no placeholder, so the inliner cannot fold that wrapper and its arguments are code the answer has
    /// to keep beside its text — exactly as a DText head does.
    /// </summary>
    [Theory]
    [InlineData("", "hi", "DAnswer(Format(\"hi\",\"<0>\",tstr1));\r\n")]
    [InlineData("restart", "hi", "DAnswer('restart~'+Format(\"hi\",\"<0>\",tstr1));\r\n")]
    public void AnAnswerKeepsAFormatWrapperItCouldNotFold(string name, string message, string expected) =>
        Assert.Equal(expected, ScriptCompiler.BuildAnswerSpan(name, message, "", "\"<0>\",tstr1"));

    /// <summary>An ordinary authored source carries no table name, so nothing changes for it.</summary>
    [Fact]
    public void AnEmptyTableNameFallsBackToTheScriptName()
    {
        var result = ScriptCompiler.Compile(WithOneMessage("Mod_Plain", ""), new ScriptCompileOptions { Version = 8 });

        Assert.Contains("Script.Mod_Plain.", AllCode(result.Script), StringComparison.Ordinal);
    }

    /// <summary>A preserve-mode document's code reaches the binary untouched, and no text table is built.
    /// In inline mode the same input is mangled: the extractor has no special case for a literal that is
    /// already a CT argument, so it would extract the identifier string itself.</summary>
    [Fact]
    public void PreserveModeEmitsTheCodeItWasGiven()
    {
        var doc = WithOneMessage("Mod_X", "");
        doc.PreserveTextReferences = true;
        ScrStructureTests.CodeRoot(doc, "Turn", "DText(CT(\"Script.Mod_X.5\"));");

        var result = ScriptCompiler.Compile(doc, new ScriptCompileOptions { Version = 8 });

        Assert.Contains("DText(CT(\"Script.Mod_X.5\"));", AllCode(result.Script), StringComparison.Ordinal);
        Assert.Empty(result.Text);
    }

    [Theory]
    [InlineData("", "DAnswer(CT(\"Script.t.5\"));\r\n")]
    [InlineData("restart", "DAnswer('restart~'+CT(\"Script.t.5\"));\r\n")]
    public void AnAnswerWhoseMessageIsAReferenceEmitsItVerbatim(string name, string expected) =>
        Assert.Equal(expected, ScriptCompiler.BuildAnswerSpan(name, "", "", "", "CT(\"Script.t.5\")"));

    /// <summary>The document must be in preserve mode, or the extractor pulls the identifier string out of
    /// the reference and the head comes back as CT(CT(...)).</summary>
    [Fact]
    public void AMessageWhoseTextIsAReferenceEmitsItVerbatim()
    {
        var doc = WithOneMessage("Mod_X", "");
        doc.PreserveTextReferences = true;
        var message = doc.Objects.First(o => o.Type == "TDialogMsg");
        ScriptPayload.SetText(message.Payload, "Msg", "");
        ScriptPayload.SetText(message.Payload, "Msg.Code", "CT(\"Script.Mod_X.5\")");

        Assert.Contains(
            "DText(CT(\"Script.Mod_X.5\"));",
            AllCode(ScriptCompiler.Compile(doc, new ScriptCompileOptions { Version = 8 }).Script),
            StringComparison.Ordinal
        );
    }

    private static ScriptSourceDocument WithOneBranch(string condition)
    {
        var doc = new ScriptSourceDocument
        {
            FileId = 0x22334455,
            FileVersion = 8,
            ScriptName = "Mod_Branch",
            TextTableName = "Mod_Branch",
        };
        var root = new ScriptObject
        {
            Id = 0,
            Type = "Top",
            Category = "Statements",
            Name = "root",
            PosX = 0,
            PosY = 0,
        };
        ScriptPayload.SetText(root.Payload, "Code", "a=1");
        ScriptPayload.SetText(root.Payload, "Code.Type", "Init");
        var branch = new ScriptObject
        {
            Id = 1,
            Type = "Tif",
            Category = "Statements",
            Name = "",
            PosX = 0,
            PosY = 10,
        };
        ScriptPayload.SetText(branch.Payload, "Code", condition);
        ScriptPayload.SetText(branch.Payload, "Code.Type", "Init");
        var body = new ScriptObject
        {
            Id = 2,
            Type = "Top",
            Category = "Statements",
            Name = "",
            PosX = 0,
            PosY = 20,
        };
        ScriptPayload.SetText(body.Payload, "Code", "b=2");
        ScriptPayload.SetText(body.Payload, "Code.Type", "Init");
        doc.Objects.Add(root);
        doc.Objects.Add(branch);
        doc.Objects.Add(body);
        doc.Links.Add(
            new ScriptLink
            {
                Begin = 0,
                End = 1,
                Type = "TGraphLink",
                Arrow = true,
            }
        );
        doc.Links.Add(
            new ScriptLink
            {
                Begin = 1,
                End = 2,
                Type = "TGraphLink",
                Arrow = true,
            }
        );
        return doc;
    }

    /// <summary>RScript 4.15f folds an <c>if(1)</c> into its body at the parent's level and keeps
    /// every other spelling; the community binaries carry no <c>if(1)</c> either.</summary>
    [Theory]
    [InlineData("1", false)]
    [InlineData("1 ", true)]
    [InlineData("0", true)]
    [InlineData("true", true)]
    [InlineData("2", true)]
    public void ABareOneFoldsItsBlockAndNothingElseDoes(string condition, bool keepsWrapper)
    {
        string code = AllCode(ScriptCompiler.Compile(WithOneBranch(condition), new ScriptCompileOptions { Version = 8 }).Script);

        Assert.Contains("b=2;", code, StringComparison.Ordinal);
        Assert.Equal(keepsWrapper, code.Contains("if(" + condition + ")", StringComparison.Ordinal));
        if (!keepsWrapper)
            Assert.DoesNotContain("if(", code, StringComparison.Ordinal);
    }
}
