namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.CodeHighlighting;
using Darkraise.Win32UI.Controls.Completion;
using Darkraise.Win32UI.Theming;

/// <summary>
/// Signature help: while typing inside a call's parentheses, a provider's signature shows and the active
/// parameter advances with each comma; closing the call or leaving it dismisses the popup.
/// </summary>
[Collection("ThemeManager")]
public class CodeDisplaySignatureHelpTests
{
    private const int End = 0x23,
        Left = 0x25;

    public CodeDisplaySignatureHelpTests() => ThemeManager.Initialize(AppTheme.Dark, AccentPreset.Blue, SurfacePalette.Neutral);

    private static CodeDisplay Editor(string code) =>
        new()
        {
            Code = code,
            Width = 600,
            Height = 400,
            ReadOnly = false,
        };

    private sealed class SubstringSigProvider : ISignatureHelpProvider
    {
        public SignatureHelp? GetSignatureHelp(SignatureHelpContext c) =>
            c.FunctionName == "Substring"
                ? new SignatureHelp
                {
                    Label = "Substring(int start, int length)",
                    Parameters =
                    [
                        new SignatureParameter { Label = "int start" },
                        new SignatureParameter { Label = "int length" },
                    ],
                }
                : null;
    }

    private static CodeDisplay WithProvider(string code)
    {
        var cd = Editor(code);
        cd.AddSignatureHelpProvider(new SubstringSigProvider());
        cd.HandleKey(End, false, false);
        return cd;
    }

    [Fact]
    public void OpenParen_ShowsSignature()
    {
        var cd = WithProvider("Substring");
        cd.OnChar('(');
        Assert.True(cd.DebugSignatureActive);
        Assert.Equal("Substring(int start, int length)", cd.DebugSignatureLabel);
        Assert.Equal(0, cd.DebugSignatureActiveParam);
    }

    [Fact]
    public void Comma_AdvancesActiveParameter()
    {
        var cd = WithProvider("Substring");
        cd.OnChar('(');
        cd.OnChar('5');
        cd.OnChar(',');
        Assert.True(cd.DebugSignatureActive);
        Assert.Equal(1, cd.DebugSignatureActiveParam);
    }

    [Fact]
    public void CloseParen_Dismisses()
    {
        var cd = WithProvider("Substring");
        cd.OnChar('(');
        cd.OnChar(')');
        Assert.False(cd.DebugSignatureActive);
    }

    [Fact]
    public void CaretLeavingCall_Dismisses()
    {
        var cd = WithProvider("Substring");
        cd.OnChar('(');
        Assert.True(cd.DebugSignatureActive);
        cd.HandleKey(Left, false, false); // move before the '('
        Assert.False(cd.DebugSignatureActive);
    }

    [Fact]
    public void UnknownFunction_NoSignature()
    {
        var cd = WithProvider("foobar");
        cd.OnChar('(');
        Assert.False(cd.DebugSignatureActive);
    }

    [Fact]
    public void NoProvider_NoSignature()
    {
        var cd = Editor("Substring");
        cd.HandleKey(End, false, false);
        cd.OnChar('(');
        Assert.False(cd.DebugSignatureActive);
    }

    [Fact]
    public void ShowSignatureHelp_ManuallyRetriggers()
    {
        var cd = WithProvider("Substring");
        cd.OnChar('(');
        cd.HandleKey(0x1B, false, false); // Esc dismisses
        Assert.False(cd.DebugSignatureActive);
        cd.ShowSignatureHelp(); // caret still inside the call → re-shows
        Assert.True(cd.DebugSignatureActive);
    }

    [Fact]
    public void MultiLineCall_TracksActiveParameter()
    {
        var cd = WithProvider("Substring");
        cd.OnChar('(');
        cd.HandleKey(0x0D, false, false); // Enter — argument list continues on the next line
        cd.OnChar('5');
        cd.OnChar(',');
        Assert.True(cd.DebugSignatureActive);
        Assert.Equal("Substring(int start, int length)", cd.DebugSignatureLabel);
        Assert.Equal(1, cd.DebugSignatureActiveParam);
    }

    [Fact]
    public void ClearSignatureHelpProviders_Disables()
    {
        var cd = WithProvider("Substring");
        cd.OnChar('(');
        Assert.True(cd.DebugSignatureActive);
        cd.ClearSignatureHelpProviders();
        cd.OnChar(','); // re-trigger with no providers → dismissed
        Assert.False(cd.DebugSignatureActive);
    }

    private sealed class CollisionProvider : ISignatureHelpProvider
    {
        // The parameter text ("start") also appears as the function name — the highlight must skip the name.
        public SignatureHelp? GetSignatureHelp(SignatureHelpContext c) =>
            c.FunctionName == "start"
                ? new SignatureHelp { Label = "start(int start)", Parameters = [new SignatureParameter { Label = "int start" }] }
                : null;
    }

    [Fact]
    public void ActiveParamSpan_SkipsFunctionNameCollision()
    {
        var cd = Editor("start");
        cd.AddSignatureHelpProvider(new CollisionProvider());
        cd.HandleKey(End, false, false);
        cd.OnChar('(');
        var (s, len) = cd.DebugActiveParamSpan();
        Assert.Equal(6, s); // "int start" starts at index 6 (after "start("), not index 0 (the function name)
        Assert.Equal(9, len);
    }
}
