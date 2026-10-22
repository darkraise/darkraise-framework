namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;
using Xunit;

/// <summary>The signature context names the call's '(' and reads the document, and a table constructor is one
/// argument rather than the end of the call.</summary>
[Collection("ThemeManager")]
public class CodeDisplaySignatureContextTests
{
    private const int End = 0x23;

    public CodeDisplaySignatureContextTests() =>
        ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private sealed class Capture : ISignatureHelpProvider
    {
        public SignatureHelpContext? Last { get; private set; }

        public SignatureHelp? GetSignatureHelp(SignatureHelpContext c)
        {
            Last = c;
            return c.FunctionName is "f" or "SetMaxHealth"
                ? new SignatureHelp
                {
                    Label = c.FunctionName + "(a, b)",
                    Parameters = [new SignatureParameter { Label = "a" }, new SignatureParameter { Label = "b" }],
                }
                : null;
        }
    }

    private static (CodeDisplay Editor, Capture Capture) Editor(string code, CodeLanguage language = CodeLanguage.PlainText)
    {
        var cd = new CodeDisplay
        {
            Code = code,
            Language = language,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };
        var capture = new Capture();
        cd.AddSignatureHelpProvider(capture);
        cd.GoToLine(int.MaxValue);
        cd.HandleKey(End, false, false);
        return (cd, capture);
    }

    [Fact]
    public void Context_NamesTheCallsParenthesis_AndReadsTheDocument()
    {
        var (cd, capture) = Editor("x = 1\ny = f");
        cd.OnChar('(');
        Assert.True(cd.DebugSignatureActive);
        Assert.NotNull(capture.Last);
        Assert.Equal(1, capture.Last.CallLine);
        Assert.Equal(5, capture.Last.CallColumn);
        Assert.Equal(2, capture.Last.LineCount);
        Assert.Equal("x = 1", capture.Last.GetLine(0));
    }

    [Fact]
    public void TableArgument_InANestedCall_DoesNotEndTheCall()
    {
        var (cd, _) = Editor("f(g({ 1, 2 })");
        cd.OnChar(',');
        Assert.True(cd.DebugSignatureActive);
        Assert.Equal("f(a, b)", cd.DebugSignatureLabel);
        Assert.Equal(1, cd.DebugSignatureActiveParam);
    }

    [Fact]
    public void CSharp_AfterAClosedBlock_BehavesAsBefore()
    {
        var (call, capture) = Editor("if (ok) { g(1, 2); }\nf", CodeLanguage.CSharp);
        call.OnChar('(');
        Assert.True(call.DebugSignatureActive);
        Assert.Equal(1, capture.Last?.CallLine);
        Assert.Equal(0, call.DebugSignatureActiveParam);

        var (noCall, _) = Editor("if (ok) { g(1, 2); }\nx = 1", CodeLanguage.CSharp);
        noCall.OnChar(',');
        Assert.False(noCall.DebugSignatureActive);
    }

    [Fact]
    public void Lua_TableInAnEarlierCall_KeepsTheHint()
    {
        var (cd, capture) = Editor("inst.components.health:SetMaxHealth(math.max(unpack({ 1, 2 }))", CodeLanguage.Lua);
        cd.OnChar(',');
        Assert.Equal("SetMaxHealth", capture.Last?.FunctionName);
        Assert.True(cd.DebugSignatureActive);
        Assert.Equal(1, cd.DebugSignatureActiveParam);
    }

    [Fact]
    public void Lua_InsideACallbackBody_ThereIsNoCall()
    {
        var (body, _) = Editor("f(1, function(x)\n    local y = 1", CodeLanguage.Lua);
        body.ShowSignatureHelp();
        Assert.False(body.DebugSignatureActive);

        var (nested, _) = Editor("f(1, function(x)\n    if x then y() end\n    local y = 1", CodeLanguage.Lua);
        nested.ShowSignatureHelp();
        Assert.False(nested.DebugSignatureActive);
    }

    [Fact]
    public void Lua_AfterAClosedFunctionArgument_KeepsTheHint()
    {
        var (cd, _) = Editor("f(function(x)\n    if x then return 1 end\nend", CodeLanguage.Lua);
        cd.OnChar(',');
        Assert.True(cd.DebugSignatureActive);
        Assert.Equal("f(a, b)", cd.DebugSignatureLabel);
        Assert.Equal(1, cd.DebugSignatureActiveParam);
    }

    [Fact]
    public void PlainText_FunctionWord_BehavesAsBefore()
    {
        var (cd, _) = Editor("f(1, function(x)\n    local y = 1");
        cd.ShowSignatureHelp();
        Assert.True(cd.DebugSignatureActive);
        Assert.Equal(1, cd.DebugSignatureActiveParam);
    }

    [Fact]
    public void InsideATableConstructor_ThereIsNoCall()
    {
        var (cd, _) = Editor("f({ a = 1");
        cd.OnChar(',');
        Assert.False(cd.DebugSignatureActive);
    }
}
