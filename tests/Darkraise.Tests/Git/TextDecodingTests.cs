using System.Globalization;
using System.Text;
using Darkraise.Git.Diff;

namespace Darkraise.Tests.Git;

public sealed class TextDecodingTests
{
    [Theory]
    [InlineData(new byte[] { 0xEF, 0xBB, 0xBF, 0x68, 0x69 }, "hi")]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x68, 0x00, 0x69, 0x00 }, "hi")]
    [InlineData(new byte[] { 0xFE, 0xFF, 0x00, 0x68, 0x00, 0x69 }, "hi")]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00, 0x68, 0x00, 0x00, 0x00 }, "h")]
    [InlineData(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x00, 0x00, 0x00, 0x68 }, "h")]
    public void A_byte_order_mark_selects_the_encoding_and_is_dropped(byte[] bytes, string expected)
    {
        Assert.Equal(expected, TextDecoding.Decode(bytes));
    }

    [Fact]
    public void Valid_utf8_is_decoded_as_utf8_whatever_the_fallback()
    {
        var bytes = Encoding.UTF8.GetBytes("tiếng Việt ✓\r\n");

        Assert.Equal("tiếng Việt ✓\r\n", TextDecoding.Decode(bytes, null, fallbackCodePage: 1251));
    }

    [Fact]
    public void Invalid_utf8_falls_back_to_the_code_page()
    {
        byte[] bytes = [0x80, 0x20, 0x41];

        Assert.Equal("€ A", TextDecoding.Decode(bytes, null, fallbackCodePage: 1252));
        Assert.Equal("Ђ A", TextDecoding.Decode(bytes, null, fallbackCodePage: 1251));
    }

    [Fact]
    public void The_working_tree_encoding_attribute_is_honoured()
    {
        Assert.Equal("hi", TextDecoding.Decode([0x68, 0x00, 0x69, 0x00], "UTF-16LE"));
        Assert.Equal("hi", TextDecoding.Decode([0x00, 0x68, 0x00, 0x69], "UTF-16BE"));
        Assert.Equal("あ", TextDecoding.Decode([0x82, 0xA0], "SHIFT-JIS"));
        Assert.Equal("é", TextDecoding.Decode([0xE9], "ISO-8859-1"));
    }

    [Fact]
    public void A_byte_order_mark_wins_over_the_attribute_and_an_unknown_attribute_is_ignored()
    {
        Assert.Equal("hi", TextDecoding.Decode([0xFF, 0xFE, 0x68, 0x00, 0x69, 0x00], "SHIFT-JIS"));
        Assert.Equal("hi", TextDecoding.Decode([0xFF, 0xFE, 0x68, 0x00, 0x69, 0x00], "UTF-16LE-BOM"));
        Assert.Equal("ok", TextDecoding.Decode("ok"u8, "no-such-encoding"));
    }

    [Fact]
    public void Empty_input_decodes_to_an_empty_string()
    {
        Assert.Equal("", TextDecoding.Decode([]));
        Assert.False(TextDecoding.LooksBinary([]));
    }

    [Fact]
    public void A_nul_byte_in_the_first_8000_bytes_means_binary()
    {
        var early = new byte[9000];
        Array.Fill(early, (byte)'a');
        early[7999] = 0;
        var late = new byte[9000];
        Array.Fill(late, (byte)'a');
        late[8000] = 0;

        Assert.True(TextDecoding.LooksBinary(early));
        Assert.False(TextDecoding.LooksBinary(late));
        Assert.False(TextDecoding.LooksBinary("plain text\n"u8));
    }

    [Fact]
    public void Utf16_text_with_a_byte_order_mark_is_not_binary()
    {
        Assert.False(TextDecoding.LooksBinary([0xFF, 0xFE, 0x68, 0x00, 0x69, 0x00]));
        Assert.True(TextDecoding.LooksBinary([0xEF, 0xBB, 0xBF, 0x68, 0x00]));
    }

    [Theory]
    [InlineData("", 1252)]
    [InlineData("vi-VN", 1258)]
    [InlineData("ru-RU", 1251)]
    [InlineData("hi-IN", 1252)]
    public void The_default_fallback_code_page_follows_the_current_culture_and_defaults_to_1252(string cultureName, int expected)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "ANSI code pages come from the Windows locale data.");
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);

            Assert.Equal(expected, TextDecoding.DefaultFallbackCodePage);
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData(-5)]
    [InlineData(54321)]
    [InlineData(99999)]
    public void A_code_page_that_cannot_be_loaded_degrades_to_latin1(int codePage)
    {
        Assert.Same(Encoding.Latin1, TextDecoding.Fallback(codePage));
    }

    [Fact]
    public void A_code_page_that_can_be_loaded_is_used()
    {
        Assert.Equal(1252, TextDecoding.Fallback(1252).CodePage);
        Assert.Equal(1258, TextDecoding.Fallback(1258).CodePage);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xFE, 0x00, 0x00, 0x68, 0x00, 0x00, 0x00 })]
    [InlineData(new byte[] { 0x00, 0x00, 0xFE, 0xFF, 0x00, 0x00, 0x00, 0x68 })]
    public void Utf32_text_with_a_byte_order_mark_is_not_binary(byte[] bytes)
    {
        Assert.False(TextDecoding.LooksBinary(bytes));
    }
}
