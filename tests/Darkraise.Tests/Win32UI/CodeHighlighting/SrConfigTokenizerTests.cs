namespace Darkraise.Tests.Win32UI.CodeHighlighting;

using Darkraise.Win32UI.Controls.CodeHighlighting;

public class SrConfigTokenizerTests
{
    private const CodeLanguage Lang = CodeLanguage.SrConfig;

    // "Hull" appears in no other SrConfig assertion (TokenizerSemanticTests uses Desc, Priority and
    // ABMap), so this process-wide registration cannot recolour another class's expectations.
    static SrConfigTokenizerTests() =>
        SyntaxTokenizers.RegisterKnownNames(
            Lang,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Hull" },
            StringComparer.OrdinalIgnoreCase
        );

    [Fact]
    public void A_registered_key_is_a_builtin() => Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "Hull=120", "Hull"));

    [Fact]
    public void A_registered_key_matches_case_insensitively() =>
        Assert.Equal(TokenKind.Builtin, Tok.KindOf(Lang, "hull=120", "hull"));

    [Fact]
    public void An_unregistered_key_is_a_property() => Assert.Equal(TokenKind.Property, Tok.KindOf(Lang, "Speed=120", "Speed"));

    [Fact]
    public void A_registered_name_used_as_a_section_is_still_a_type() =>
        Assert.Equal(TokenKind.Type, Tok.KindOf(Lang, "Hull ^{", "Hull"));

    [Fact]
    public void A_bonus_marker_is_still_an_annotation() =>
        Assert.Equal(TokenKind.Annotation, Tok.KindOf(Lang, "Desc=gives <bonHull> and more", "<bonHull>"));

    [Fact]
    public void The_equals_sign_and_the_value_are_unchanged()
    {
        Assert.Equal(TokenKind.Operator, Tok.KindOf(Lang, "Hull=120", "="));
        Assert.Equal(TokenKind.Number, Tok.KindOf(Lang, "Hull=120", "120"));
    }

    [Fact]
    public void Every_character_is_still_covered() =>
        Tok.AssertInvariants(Lang, "Hull=120\nSpeed=<clr>fast<clrEnd>\nABMap ^{\n}\n");
}
