using Darkraise.Web;

namespace Darkraise.Tests.Web.Page;

// The name a page suggests for a file, made safe.
[Trait("Category", "Webview")]
public sealed class DownloadNameTests
{
    [Theory]
    [InlineData("report.csv", "report.csv")]
    [InlineData("bảng số liệu 2026.csv", "bảng số liệu 2026.csv")]
    [InlineData("家族👨\u200D👩.txt", "家族👨\u200D👩.txt")]
    [InlineData("../../etc/passwd", "_.._etc_passwd")]
    [InlineData("..\\..\\Windows\\x.dll", "_.._Windows_x.dll")]
    [InlineData("C:\\x\\y.txt", "C__x_y.txt")]
    [InlineData("a.txt:hidden.exe", "a.txt_hidden.exe")]
    [InlineData("a<b>|c?\"*.txt", "a_b__c___.txt")]
    [InlineData("%USERPROFILE%.txt", "_USERPROFILE_.txt")]
    [InlineData("a\0b\r\n\tc\u007F\u0085d.txt", "ab c d.txt")]
    [InlineData("photo\u202Egnp.exe", "photognp.exe")]
    [InlineData("a\u200E\u200F\u061C\u2066\u2069\uFEFF\u00ADb.txt", "ab.txt")]
    [InlineData("invoice.pdf\u00A0\u3000                    .exe", "invoice.pdf .exe")]
    [InlineData("  ..name..  ", "name")]
    [InlineData("name.txt. . .", "name.txt")]
    [InlineData("name.txt.\u200D", "name.txt")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("Aux .tar.gz", "_Aux .tar.gz")]
    [InlineData("com1", "_com1")]
    [InlineData("LPT\u00B2.log", "_LPT\u00B2.log")]
    [InlineData("COM0.x", "_COM0.x")]
    [InlineData("conin$", "_conin$")]
    [InlineData("console.txt", "console.txt")]
    [InlineData("trap.LNK", "trap.LNK.download")]
    [InlineData("site.Url", "site.Url.download")]
    [InlineData("x.website", "x.website.download")]
    [InlineData("x.library-ms", "x.library-ms.download")]
    [InlineData("x.search-ms", "x.search-ms.download")]
    [InlineData("x.searchConnector-ms", "x.searchConnector-ms.download")]
    [InlineData("x.theme", "x.theme.download")]
    [InlineData("x.themepack", "x.themepack.download")]
    [InlineData("x.deskthemepack", "x.deskthemepack.download")]
    [InlineData("x.appref-ms", "x.appref-ms.download")]
    [InlineData("x.settingcontent-ms", "x.settingcontent-ms.download")]
    [InlineData("Desktop.ini", "_Desktop.ini")]
    [InlineData("thumbs.db", "_thumbs.db")]
    [InlineData("AUTORUN.INF", "_AUTORUN.INF")]
    [InlineData("my desktop.ini", "my desktop.ini")]
    [InlineData("folder.{645FF040-5081-101B-9F08-00AA002F954E}", "folder.{645FF040-5081-101B-9F08-00AA002F954E}.download")]
    [InlineData("", "download.csv")]
    [InlineData(" . . ", "download.csv")]
    [InlineData("\u202E\uD800", "download.csv")]
    public void A_name_is_made_safe(string name, string expected) =>
        Assert.Equal(expected, DownloadName.Safe(name, "text/csv; charset=utf-8"));

    [Fact]
    public void A_long_name_keeps_its_extension()
    {
        Assert.Equal(new string('a', 115) + ".json", DownloadName.Safe(new string('a', 5_000_000) + ".json", ""));
        Assert.Equal(new string('a', 120), DownloadName.Safe(new string('a', 300) + "." + new string('b', 300), ""));
        // Not cut within a character.
        Assert.Equal(new string('a', 115) + ".txt", DownloadName.Safe(new string('a', 115) + "😀😀😀.txt", ""));
        Assert.Equal("download", DownloadName.Safe(new string('.', 10_000), "x/unknown"));
    }

    [Fact]
    public void Any_name_comes_out_safe_and_stays_as_it_is()
    {
        const string Parts = "ab.. ..//\\\\::%\u202E\u200D\u0000\t\u00A0CONnulCOM1LPT9.lnk.{}\uD83D\uDE00\uD800$¹é";
        var random = new Random(7);
        for (int i = 0; i < 20_000; i++)
        {
            char[] text = new char[random.Next(0, random.Next(0, 2) == 0 ? 12 : 300)];
            for (int c = 0; c < text.Length; c++)
                text[c] = Parts[random.Next(Parts.Length)];
            string name = DownloadName.Safe(new string(text), "");
            Assert.InRange(name.Length, 1, 120);
            Assert.DoesNotContain(name, c => c < ' ' || c is '/' or '\\' or ':' or '%' or '\u202E' or '\u00A0');
            Assert.False(name[0] is '.' or ' ' || name[^1] is '.' or ' ', name);
            Assert.DoesNotContain(
                name.Split('.')[0].TrimEnd().ToUpperInvariant(),
                (string[])["CON", "NUL", "COM1", "COM¹", "LPT9", "LPT¹"]
            );
            Assert.Equal(name, DownloadName.Safe(name, ""));
        }
    }

    [Theory]
    [InlineData("attachment; filename=\"a b.txt\"", null, "a b.txt")]
    [InlineData("attachment; filename=plain.txt; filename*=UTF-8''%e2%82%ac%20rates.txt", "link.txt", "\u20ac rates.txt")]
    [InlineData("attachment; filename=\"a\\\"b;c.txt\"", null, "a_b;c.txt")]
    [InlineData("attachment; filename=\"../../up.txt\"", null, "up.txt")]
    [InlineData("attachment; filename=\"\u00e2\u0082\u00ac.txt\"", null, "\u20ac.txt")]
    [InlineData("attachment; filename=caf\u00e9.txt", null, "caf\u00e9.txt")]
    [InlineData("attachment", "link.txt", "link.txt")]
    [InlineData(null, "", "last name.zip")]
    [InlineData("attachment; filename=\"open", null, "open")]
    [InlineData("attachment; filename", null, "last name.zip")]
    public void An_answers_file_is_named_by_its_server_its_link_or_its_address(string? header, string? link, string name) =>
        Assert.Equal(name, DownloadName.OfAnswer(header, link, "https://site.test/dir/last%20name.zip?x", "application/zip"));
}
