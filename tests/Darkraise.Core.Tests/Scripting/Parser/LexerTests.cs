using Darkraise.Scripting.Parsing;

namespace Darkraise.Tests.Scripting.Parser;

[Trait("Category", "Webview")]
public sealed class LexerTests
{
    private static List<Token> Tokens(string source)
    {
        var lexer = new Lexer(source, CancellationToken.None);
        List<Token> tokens = [];
        while (true)
        {
            Token token = lexer.Next();
            if (token.Kind == TokenKind.EndOfInput)
                return tokens;
            tokens.Add(token);
        }
    }

    private static double Number(string source) => Assert.Single(Tokens(source)).Number;

    private static string Str(string source) => Assert.Single(Tokens(source)).Value!;

    [Theory]
    [InlineData("0", 0)]
    [InlineData("42", 42)]
    [InlineData("1.5", 1.5)]
    [InlineData(".5", 0.5)]
    [InlineData("5.", 5)]
    [InlineData("1e3", 1000)]
    [InlineData("2.5E-1", 0.25)]
    [InlineData("0x1F", 31)]
    [InlineData("0XFF", 255)]
    [InlineData("0o17", 15)]
    [InlineData("0b101", 5)]
    [InlineData("017", 15)]
    [InlineData("019", 19)]
    [InlineData("08.5", 8.5)]
    [InlineData("1e400", double.PositiveInfinity)]
    [InlineData("0.1", 0.1)]
    public void Numbers_read_their_value(string source, double value)
    {
        Assert.Equal(value, Number(source));
    }

    [Fact]
    public void A_radix_literal_past_two_to_the_53_rounds_to_nearest_even()
    {
        // 2^53 + 1 is a tie between 2^53 and 2^53 + 2: even wins. 2^53 + 3 rounds up to 2^53 + 4.
        Assert.Equal(9007199254740992d, Number("0x20000000000001"));
        Assert.Equal(9007199254740996d, Number("0x20000000000003"));
        Assert.Equal(18446744073709551616d, Number("0xFFFFFFFFFFFFFFFF"));
        Assert.Equal(1.2676506002282294e30, Number("0b1" + new string('0', 100)));
    }

    [Fact]
    public void Legacy_octal_numbers_and_escapes_are_marked_for_strict_code()
    {
        Assert.True(Assert.Single(Tokens("010")).LegacyOctal);
        Assert.True(Assert.Single(Tokens("09")).LegacyOctal);
        Assert.False(Assert.Single(Tokens("0.9")).LegacyOctal);
        Assert.True(Assert.Single(Tokens("'\\1'")).LegacyOctal);
        Assert.False(Assert.Single(Tokens("'\\0'")).LegacyOctal);
    }

    [Theory]
    [InlineData(@"'a\nb'", "a\nb")]
    [InlineData(@"""\t\r\b\f\v\0""", "\t\r\b\f\v\0")]
    [InlineData(@"'\x41\u0042\u{43}\u{1F600}'", "ABC\U0001F600")]
    [InlineData(@"'\101\7\08'", "A\a\08")]
    [InlineData(@"'\q\'\""'", "q'\"")]
    [InlineData("'a\\\nb'", "ab")]
    [InlineData("'a\\\r\nb'", "ab")]
    [InlineData("'\u2028'", "\u2028")]
    [InlineData(@"'\uD83D\uDE00'", "\U0001F600")]
    public void Strings_read_their_escapes(string source, string value)
    {
        Assert.Equal(value, Str(source));
    }

    [Fact]
    public void A_template_part_normalizes_line_ends_and_stops_at_a_substitution()
    {
        Token whole = Assert.Single(Tokens("`a\r\nb\rc\\n`"));
        Assert.Equal(TokenKind.Template, whole.Kind);
        Assert.True(whole.TemplateTail);
        Assert.Equal("a\nb\nc\n", whole.Value);

        Token head = new Lexer("`x${y}z`", CancellationToken.None).Next();
        Assert.False(head.TemplateTail);
        Assert.Equal("x", head.Value);
    }

    [Theory]
    [InlineData("caf\u00e9", "caf\u00e9")]
    [InlineData("\\u0061b", "ab")]
    [InlineData("a\\u{62}", "ab")]
    [InlineData("$_x1", "$_x1")]
    [InlineData("\U0001D400x", "\U0001D400x")]
    [InlineData("a\u200Db", "a\u200Db")]
    public void Identifiers_read_unicode_and_escapes(string source, string name)
    {
        Token token = Assert.Single(Tokens(source));
        Assert.Equal(TokenKind.Identifier, token.Kind);
        Assert.Equal(name, token.Value);
        Assert.Equal(source.Contains('\\'), token.Escaped);
    }

    [Fact]
    public void Keywords_are_their_own_kinds_and_contextual_words_are_identifiers()
    {
        Assert.Equal(
            [TokenKind.Function, TokenKind.Identifier, TokenKind.Identifier, TokenKind.Typeof, TokenKind.Identifier],
            Tokens("function let async typeof of").Select(t => t.Kind)
        );
    }

    [Fact]
    public void Punctuators_take_the_longest_match()
    {
        Assert.Equal(
            [
                TokenKind.UnsignedShiftRightAssign,
                TokenKind.StrictNotEqual,
                TokenKind.StarStarAssign,
                TokenKind.Ellipsis,
                TokenKind.QuestionDot,
                TokenKind.QuestionQuestion,
                TokenKind.Arrow,
                TokenKind.Question,
                TokenKind.Number,
            ],
            Tokens(">>>= !== **= ... ?. ?? => ?.5").Select(t => t.Kind)
        );
    }

    [Fact]
    public void Comments_are_skipped_and_line_breaks_in_them_count()
    {
        List<Token> tokens = Tokens("a /* x */ b /* \n */ c // d\ne <!-- f\n--> g\nh");
        Assert.Equal(["a", "b", "c", "e", "h"], tokens.Select(t => t.Value));
        Assert.Equal([false, false, true, true, true], tokens.Select(t => t.NewlineBefore));
    }

    [Fact]
    public void Positions_count_lines_and_utf16_columns()
    {
        List<Token> tokens = Tokens("a\r\n  bc\u2028\U0001D400d;\n`x\ny` z");
        Assert.Equal((1, 1), (tokens[0].Line, tokens[0].Column));
        Assert.Equal((2, 3), (tokens[1].Line, tokens[1].Column));
        Assert.Equal(TokenKind.Identifier, tokens[1].Kind);
        Assert.Equal((4, 1), (tokens[4].Line, tokens[4].Column));
        Assert.Equal((5, 4), (tokens[5].Line, tokens[5].Column));
    }

    [Fact]
    public void The_parser_rescans_a_slash_as_a_regular_expression()
    {
        var lexer = new Lexer("/[/]\\//gi.x", CancellationToken.None);
        Token slash = lexer.Next();
        Assert.Equal(TokenKind.Slash, slash.Kind);
        Token regExp = lexer.RescanRegExp(slash);
        Assert.Equal(TokenKind.RegExp, regExp.Kind);
        Assert.Equal("[/]\\/", regExp.Value);
        Assert.Equal("gi", regExp.Flags);
        Assert.Equal(TokenKind.Dot, lexer.Next().Kind);
    }

    [Theory]
    [InlineData("'abc", "Invalid or unexpected token", 1, 1)]
    [InlineData("'a\nb'", "Invalid or unexpected token", 1, 1)]
    [InlineData("x\n  `ab", "Unterminated template literal", 2, 3)]
    [InlineData("a /* never", "Invalid or unexpected token", 1, 3)]
    [InlineData("3in", "Invalid or unexpected token", 1, 1)]
    [InlineData("0x", "Invalid or unexpected token", 1, 1)]
    [InlineData("1e+", "Invalid or unexpected token", 1, 2)]
    [InlineData("10n", "BigInt literals are not supported", 1, 1)]
    [InlineData("1__0", "Only one underscore is allowed as numeric separator", 1, 3)]
    [InlineData("1_.5", "Numeric separators are not allowed at the end of numeric literals", 1, 3)]
    [InlineData("0xf_g", "Numeric separators are not allowed at the end of numeric literals", 1, 5)]
    [InlineData("0b1_2", "Numeric separators are not allowed at the end of numeric literals", 1, 5)]
    [InlineData("1_n", "Numeric separators are not allowed at the end of numeric literals", 1, 3)]
    [InlineData("0_1", "Numeric separator can not be used after leading 0.", 1, 2)]
    [InlineData("01_0", "Invalid or unexpected token", 1, 1)]
    [InlineData("1._5", "Invalid or unexpected token", 1, 1)]
    [InlineData("0x_f", "Invalid or unexpected token", 1, 1)]
    [InlineData("1e_5", "Invalid or unexpected token", 1, 2)]
    [InlineData("a @", "Invalid or unexpected token", 1, 3)]
    [InlineData("#x", "Private names are not supported", 1, 1)]
    [InlineData("'\\x4'", "Invalid hexadecimal escape sequence", 1, 2)]
    [InlineData("'\\u{110000}'", "Undefined Unicode code-point", 1, 2)]
    [InlineData("\\u0030a", "Invalid Unicode escape sequence", 1, 1)]
    [InlineData("`\\01`", "Octal escape sequences are not allowed in template strings", 1, 2)]
    public void Malformed_tokens_fail_where_they_start(string source, string message, int line, int column)
    {
        ScriptSyntaxException error = Assert.Throws<ScriptSyntaxException>(() => Tokens(source));
        Assert.Equal(message, error.Message);
        Assert.Equal((line, column), (error.Line, error.Column));
    }

    [Fact]
    public void Lexing_stops_when_cancelled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => new Lexer("a b", cancellation.Token).Next());
    }
}
