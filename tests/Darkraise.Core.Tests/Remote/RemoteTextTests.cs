using System.Globalization;
using System.Text;
using Darkraise.Remote;

namespace Darkraise.Tests.Remote;

public sealed class RemoteTextTests
{
    // The cases of the database drivers' LogTextTests, whose rules these are.
    [Theory]
    [InlineData("a\\b", @"a\\b")]
    [InlineData("a\rb", @"a\rb")]
    [InlineData("a\nb", @"a\nb")]
    [InlineData("a\tb", @"a\tb")]
    [InlineData("\u0001", @"\u0001")]
    [InlineData("\u007f", @"\u007F")]
    [InlineData("\u0085", @"\u0085")]
    [InlineData("\u2028", @"\u2028")]
    [InlineData("\u2029", @"\u2029")]
    [InlineData("\u202A", @"\u202A")]
    [InlineData("\u202E", @"\u202E")]
    [InlineData("\u2066", @"\u2066")]
    [InlineData("\u2069", @"\u2069")]
    [InlineData("\u061C", @"\u061C")]
    [InlineData("\u200B", @"\u200B")]
    [InlineData("\u200D", @"\u200D")]
    [InlineData("\u200E", @"\u200E")]
    [InlineData("\u200F", @"\u200F")]
    [InlineData("\u2060", @"\u2060")]
    [InlineData("\uFEFF", @"\uFEFF")]
    [InlineData("it's", "it's")]
    [InlineData("café 中", "café 中")]
    // U+009B alone starts a terminal sequence, as ESC [ does.
    [InlineData("\u009B31m", @"\u009B31m")]
    [InlineData("\u001B[31mroot\u001B[0m", @"\u001B[31mroot\u001B[0m")]
    [InlineData("", "")]
    public void Escapes_line_breaks_controls_and_bidi_marks(string value, string expected)
    {
        Assert.Equal(expected, RemoteText.Escape(value));
        Assert.Equal(expected, RemoteText.EscapeShort(Encoding.UTF8.GetBytes(value)));
    }

    [Fact]
    public void Caps_without_splitting_a_surrogate_pair()
    {
        Assert.Equal(new string('x', 256) + "…(+9744 chars)", RemoteText.Escape(new string('x', 10_000), 256));
        Assert.Equal(new string('x', 255) + "…(+2 chars)", RemoteText.Escape(new string('x', 255) + "😀", 256));
        Assert.Equal(new string('x', 254) + "😀", RemoteText.Escape(new string('x', 254) + "😀", 256));
        Assert.Equal(@"a\n…(+3 chars)", RemoteText.Escape("a\nbcd", 2));
    }

    // The end of a path is the name of its file, and deep paths look alike without it.
    [Fact]
    public void A_text_is_whole_when_no_length_is_given()
    {
        string folders = string.Concat(Enumerable.Repeat("folder/", 1_000));

        Assert.Equal(folders + @"report\u202Efdp.exe", RemoteText.Escape(folders + "report\u202Efdp.exe"));
        Assert.Equal(folders + "report.pdf", RemoteText.Escape(folders + "report.pdf"));
        Assert.Equal(folders + "\n" + @"\u0001", RemoteText.Escape(folders + "\n\u0001", keepLineBreaks: true));
    }

    // What the module puts into its own lines and messages.
    [Fact]
    public void The_modules_own_quotes_are_cut_at_256_characters_and_split_none()
    {
        (string Text, string Expected)[] rows =
        [
            (new string('x', 256), new string('x', 256)),
            (new string('x', 257), new string('x', 256) + "…(+1 chars)"),
            (new string('x', 255) + "😀", new string('x', 255) + "…(+2 chars)"),
            (new string('x', 254) + "😀", new string('x', 254) + "😀"),
            (new string('\n', 300), string.Concat(Enumerable.Repeat(@"\n", 256)) + "…(+44 chars)"),
        ];
        foreach ((string text, string expected) in rows)
        {
            Assert.Equal(expected, RemoteText.EscapeShort(text));
            Assert.Equal(expected, RemoteText.EscapeShort(Encoding.UTF8.GetBytes(text)));
        }
    }

    // For a text that is shown in lines. A carriage return stays only as a part of a line break: alone it takes a terminal back
    // to the start of the line, and what follows writes over it.
    [Theory]
    [InlineData("a\nb\tc\r\nd\r\n", "a\nb\tc\r\nd\r\n")]
    [InlineData("a\rb", @"a\rb")]
    [InlineData("a\r\r\nb", "a\\r\r\nb")]
    [InlineData("a\n\rb", "a\n\\rb")]
    [InlineData("a\r", @"a\r")]
    [InlineData("\u001B[2J\r\n\\\u202E\u2028", "\\u001B[2J\r\n\\\\\\u202E\\u2028")]
    [InlineData("", "")]
    public void Keeps_line_breaks_and_tabs_when_it_is_asked_to(string value, string expected) =>
        Assert.Equal(expected, RemoteText.Escape(value, keepLineBreaks: true));

    [Fact]
    public void A_carriage_return_at_the_cut_is_escaped()
    {
        Assert.Equal("ab\\r…(+3 chars)", RemoteText.Escape("ab\r\ncd", 3, keepLineBreaks: true));
        Assert.Equal("ab\r\n…(+2 chars)", RemoteText.Escape("ab\r\ncd", 4, keepLineBreaks: true));
    }

    [Fact]
    public void A_text_with_nothing_to_escape_is_given_back_itself()
    {
        string plain = new('x', 100);
        string lines = "a\r\n\tb\n" + plain;

        Assert.Same(plain, RemoteText.Escape(plain));
        Assert.Same(lines, RemoteText.Escape(lines, keepLineBreaks: true));
    }

    // Every character that is a character by itself, against the list it is escaped from.
    [Fact]
    public void Escapes_these_characters_and_no_other()
    {
        (int First, int Last)[] escaped =
        [
            (0x0000, 0x001F),
            ('\\', '\\'),
            (0x007F, 0x009F),
            (0x061C, 0x061C),
            (0x200B, 0x200F),
            (0x2028, 0x202E),
            (0x2060, 0x2060),
            (0x2066, 0x2069),
            (0xFEFF, 0xFEFF),
        ];
        var wrong = new List<string>();
        for (int code = 0; code <= char.MaxValue; code++)
        {
            if (char.IsSurrogate((char)code))
            {
                continue;
            }

            string text = ((char)code).ToString();
            string expected = text switch
            {
                "\\" => @"\\",
                "\r" => @"\r",
                "\n" => @"\n",
                "\t" => @"\t",
                _ => Array.Exists(escaped, range => range.First <= code && code <= range.Last)
                    ? string.Create(CultureInfo.InvariantCulture, $"\\u{code:X4}")
                    : text,
            };
            if (!string.Equals(expected, RemoteText.Escape(text), StringComparison.Ordinal))
            {
                wrong.Add($"U+{code:X4}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join(", ", wrong));
    }

    // One U+FFFD for each sequence that is broken off or cannot begin; a lone byte 9B is one, not the control character.
    [Theory]
    [InlineData("61ff62", "a\uFFFDb")]
    [InlineData("61e282", "a\uFFFD")]
    [InlineData("9b33316d", "\uFFFD31m")]
    [InlineData("c29b33316d", @"\u009B31m")]
    [InlineData("c0af", "\uFFFD\uFFFD")]
    public void Bytes_that_are_not_utf_8_are_replaced(string bytes, string expected) =>
        Assert.Equal(expected, RemoteText.EscapeShort(Convert.FromHexString(bytes)));

    [Fact]
    public void Text_and_its_bytes_give_the_same_at_every_cap()
    {
        const string Text = "a\\b\u009B😀\u202Eé中\n😀";
        byte[] utf8 = Encoding.UTF8.GetBytes(Text);
        for (int cap = 0; cap <= Text.Length + 1; cap++)
        {
            Assert.Equal(RemoteText.Escape(Text, cap), RemoteText.Escape(utf8, cap));
        }

        Assert.Equal("…(+12 chars)", RemoteText.Escape(utf8, 0));
    }

    [Fact]
    public void Long_bytes_cost_no_more_than_what_is_kept_of_them()
    {
        byte[] flood = new byte[1024 * 1024];
        flood.AsSpan().Fill((byte)'x');
        RemoteText.EscapeShort(flood.AsSpan(0, 1000));

        long before = GC.GetAllocatedBytesForCurrentThread();
        string escaped = RemoteText.EscapeShort(flood);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(new string('x', 256) + "…(+1048320 chars)", escaped);
        Assert.True(allocated < 16 * 1024, $"{allocated} bytes allocated");
        Assert.Equal(new string('x', 1000) + "…(+1047576 chars)", RemoteText.Escape(flood, 1000));
    }

    // A server chooses how many characters have to be escaped. The formatter of an interpolated text boxed each one's number
    // while the JIT had its instrumented code in use, so what a text cost depended on what else the process had run.
    [Fact]
    public void Escaping_allocates_nothing_but_the_text_it_returns()
    {
        string controls = new('\u0001', 63);
        byte[] utf8 = Encoding.UTF8.GetBytes(controls);
        long text = AllocatedBytes.Of(() => _ = new string('x', 6 * 63));

        Assert.Equal(text, AllocatedBytes.Of(() => RemoteText.Escape(controls)));
        Assert.Equal(text, AllocatedBytes.Of(() => RemoteText.EscapeShort(utf8)));
    }

    [Fact]
    public void A_null_text_and_a_negative_cap_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => RemoteText.Escape((string)null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteText.Escape("a", -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => RemoteText.Escape("a"u8, -1));
    }
}
