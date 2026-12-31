using System.Buffers;
using System.Globalization;
using System.Text;
using Darkraise.Remote.Sftp.Protocol;

namespace Darkraise.Tests.Remote.Sftp;

public sealed class SftpTextTests
{
    // The texts are those that Python gives with its error handler "surrogateescape", which has the same rule.
    private static readonly (string Bytes, string Text)[] Names =
    [
        ("", ""),
        ("6162", "ab"),
        ("c3a9", "é"),
        ("e282ac", "€"),
        ("f09f9880", "\uD83D\uDE00"),
        // U+1F480 ends in a surrogate that stands for a byte where it is alone.
        ("f09f9280", "\uD83D\uDC80"),
        ("f09f928080", "\uD83D\uDC80\uDC80"),
        ("f48fbfbf", "\uDBFF\uDFFF"),
        ("efbbbf61", "\uFEFFa"),
        ("efbfbd", "\uFFFD"),
        // Latin-1 and Shift-JIS.
        ("636166e9", "caf\uDCE9"),
        ("e961", "\uDCE9a"),
        ("8365835883672e747874", "\uDC83e\uDC83X\uDC83g.txt"),
        ("61ff62c3a963", "a\uDCFFbéc"),
        ("80", "\uDC80"),
        ("feff", "\uDCFE\uDCFF"),
        // Longer than they need to be: a slash, a NUL, U+007F.
        ("c0af", "\uDCC0\uDCAF"),
        ("e080af", "\uDCE0\uDC80\uDCAF"),
        ("f08080af", "\uDCF0\uDC80\uDC80\uDCAF"),
        ("c080", "\uDCC0\uDC80"),
        ("c1bf", "\uDCC1\uDCBF"),
        // Surrogates, alone and as a pair, and what lies above U+10FFFF.
        ("eda080", "\uDCED\uDCA0\uDC80"),
        ("edb280", "\uDCED\uDCB2\uDC80"),
        ("eda0bdedb280", "\uDCED\uDCA0\uDCBD\uDCED\uDCB2\uDC80"),
        ("f4908080", "\uDCF4\uDC90\uDC80\uDC80"),
        ("f5808080", "\uDCF5\uDC80\uDC80\uDC80"),
        // Cut short, at the end and by what follows.
        ("c3", "\uDCC3"),
        ("e282", "\uDCE2\uDC82"),
        ("f09f98", "\uDCF0\uDC9F\uDC98"),
        ("e28261", "\uDCE2\uDC82a"),
        ("e282c3a9", "\uDCE2\uDC82é"),
        ("f09f9861", "\uDCF0\uDC9F\uDC98a"),
        ("f09fe282ac", "\uDCF0\uDC9F€"),
    ];

    [Fact]
    public void A_byte_that_is_no_UTF_8_is_a_lone_surrogate_in_the_text()
    {
        var wrong = new List<string>();
        foreach ((string bytes, string text) in Names)
        {
            string decoded = SftpText.Decode(Convert.FromHexString(bytes));
            if (!string.Equals(text, decoded, StringComparison.Ordinal))
            {
                wrong.Add($"{bytes} gives {Units(decoded)}");
            }
        }

        Assert.True(wrong.Count == 0, string.Join(", ", wrong));
        Assert.Equal("a\0", SftpText.Decode([0x61, 0x00]));
    }

    // Otherwise a file with such a name could be seen and neither opened nor deleted.
    [Fact]
    public void Every_name_goes_back_to_the_server_as_it_came()
    {
        // The bytes at which the rules of UTF-8 change, and a slash and a letter.
        byte[] edges = Convert.FromHexString("2f617f808f909fa0bfc1c2e0e1edf0f4f5ff");
        var wrong = new List<string>();
        for (int first = 1; first <= byte.MaxValue; first++)
        {
            Check([(byte)first]);
            for (int second = 1; second <= byte.MaxValue; second++)
            {
                Check([(byte)first, (byte)second]);
            }
        }

        foreach (byte first in edges)
        {
            foreach (byte second in edges)
            {
                foreach (byte third in edges)
                {
                    Check([first, second, third]);
                    foreach (byte fourth in edges)
                    {
                        Check([first, second, third, fourth]);
                    }
                }
            }
        }

        Assert.True(wrong.Count == 0, string.Join(", ", wrong.Take(20)));

        void Check(ReadOnlySpan<byte> name)
        {
            string text = SftpText.Decode(name);
            if (!string.Equals(DecodeByCharacter(name), text, StringComparison.Ordinal))
            {
                wrong.Add($"{Convert.ToHexStringLower(name)} gives {Units(text)}");
            }
            else if (!name.SequenceEqual(SftpText.Encode(text, "path")))
            {
                wrong.Add($"{Convert.ToHexStringLower(name)} does not come back");
            }
        }
    }

    // A U+FFFD in their place would name another file.
    [Fact]
    public void A_text_that_stands_for_no_name_is_refused()
    {
        string[] texts =
        [
            "\uD800",
            "a\uD83D",
            "\uD83Da",
            "\uD83D\uD83D\uDE00",
            "\uDE00\uD83D",
            "\uDC00",
            "\uDC2F",
            "\uDC7F",
            "\uDD00",
            "\uDCE9\uDFFF",
            "",
            "\0",
            "a\0b",
        ];

        Assert.All(
            texts,
            text =>
            {
                ArgumentException refused = Assert.Throws<ArgumentException>(() => SftpText.Encode(text, "newPath"));
                Assert.Equal("newPath", refused.ParamName);
            }
        );
    }

    [Fact]
    public void A_null_is_refused_under_the_callers_name_for_it() =>
        Assert.Equal("target", Assert.Throws<ArgumentNullException>(() => SftpText.Encode(null!, "target")).ParamName);

    // The rule once more, one character at a time.
    private static string DecodeByCharacter(ReadOnlySpan<byte> name)
    {
        var text = new StringBuilder();
        Span<char> units = stackalloc char[2];
        while (!name.IsEmpty)
        {
            if (Rune.DecodeFromUtf8(name, out Rune character, out int length) == OperationStatus.Done)
            {
                text.Append(units[..character.EncodeToUtf16(units)]);
                name = name[length..];
            }
            else
            {
                text.Append((char)(0xDC00 + name[0]));
                name = name[1..];
            }
        }

        return text.ToString();
    }

    private static string Units(string text) =>
        string.Join(' ', text.Select(unit => ((int)unit).ToString("X4", CultureInfo.InvariantCulture)));
}
