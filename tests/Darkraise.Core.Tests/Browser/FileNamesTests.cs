using Darkraise.Browser.Model;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class FileNamesTests
{
    [Theory]
    [InlineData("a.txt", "a.txt")]
    [InlineData("..\\..\\a.exe", "a.exe")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("C:\\Windows\\a.txt", "a.txt")]
    [InlineData("a.txt:x", "a.txt_x")]
    [InlineData("a?<b>|\"*.txt", "a__b____.txt")]
    [InlineData("a.txt. . ", "a.txt")]
    [InlineData("invoice\u202Efdp.exe", "invoicefdp.exe")]
    [InlineData("a\r\n\0b.txt", "a b.txt")]
    [InlineData("invoice.pdf          .exe", "invoice.pdf.exe")]
    [InlineData("", "download")]
    [InlineData("..", "download")]
    [InlineData("a/", "download")]
    [InlineData("\u202E.txt", "download.txt")]
    [InlineData(".htaccess", ".htaccess")]
    [InlineData("CON", "_CON")]
    [InlineData("con.txt", "_con.txt")]
    [InlineData("nul .tar.gz", "_nul .tar.gz")]
    [InlineData("COM1.log", "_COM1.log")]
    [InlineData("lpt².log", "_lpt².log")]
    [InlineData("COM10.log", "COM10.log")]
    [InlineData("Desktop.ini", "_Desktop.ini")]
    [InlineData("a.txt.{3050F4D8-98B5-11CF-BB82-00AA00BDCE0B}", "a.txt.3050F4D8-98B5-11CF-BB82-00AA00BDCE0B")]
    [InlineData("a.txt.{3050f4d8-98b5-11cf-bb82-00aa00bdce0b} . ", "a.txt.3050f4d8-98b5-11cf-bb82-00aa00bdce0b")]
    [InlineData("a {b}.txt", "a {b}.txt")]
    public void A_name_is_that_of_a_common_file(string name, string safe) => Assert.Equal(safe, FileNames.Safe(name));

    [Fact]
    public void A_long_name_keeps_its_extension()
    {
        Assert.Equal(new string('a', 146) + ".exe", FileNames.Safe(new string('a', 300) + ".exe"));
        Assert.Equal(new string('a', 150), FileNames.Safe(new string('a', 1_000_000)));
        // Not half of a character.
        Assert.Equal(new string('a', 145) + ".txt", FileNames.Safe(new string('a', 145) + "😀.txt"));
    }

    [Theory]
    [InlineData("a.txt", "a.txt|a (1).txt|a (2).txt")]
    [InlineData("a", "a|a (1)|a (2)")]
    [InlineData("a.b.tar.gz", "a.b.tar.gz|a.b (1).tar.gz|a.b (2).tar.gz")]
    [InlineData(".htaccess", ".htaccess|.htaccess (1)|.htaccess (2)")]
    public void A_name_that_is_taken_gets_a_number(string name, string names) =>
        Assert.Equal(names, string.Join('|', FileNames.Free(name).Take(3)));

    [Theory]
    [InlineData("a.exe", true)]
    [InlineData("a.pdf.LNK", true)]
    [InlineData("a.js", true)]
    [InlineData("a.iso", true)]
    [InlineData("a.url", true)]
    [InlineData("a.docm", true)]
    [InlineData("a.msi", true)]
    [InlineData("a.pdf", false)]
    [InlineData("a.zip", false)]
    [InlineData("exe", false)]
    [InlineData("a.exe.txt", false)]
    [InlineData("a.txt.{3050F4D8-98B5-11CF-BB82-00AA00BDCE0B}", true)]
    [InlineData("a.onepkg", true)]
    [InlineData("a.wsb", true)]
    [InlineData("a.MHTML", true)]
    [InlineData("a.exe. ", true)]
    public void What_runs_is_known_by_its_extension(string name, bool isProgram) =>
        Assert.Equal(
            isProgram,
            new DownloadItem
            {
                Address = "",
                Path = "/x/" + name,
                Started = default,
            }.IsProgram
        );

    [Theory]
    [InlineData("a.pdf", true)]
    [InlineData("a.TAR.GZ", true)]
    [InlineData("readme", true)]
    [InlineData("a.exe", false)]
    [InlineData("a.somethingnew", false)]
    [InlineData("a.txt.{3050F4D8-98B5-11CF-BB82-00AA00BDCE0B}", false)]
    public void Only_what_is_known_to_be_harmless_opens_without_a_question(string name, bool isDocument) =>
        Assert.Equal(isDocument, FileNames.IsDocument(name));

    [Fact]
    public void No_extension_is_a_program_and_a_document_at_once() =>
        Assert.All(
            "mht one js svg html xml docx docm zip iso".Split(' '),
            kind => Assert.False(FileNames.IsProgram("a." + kind) && FileNames.IsDocument("a." + kind))
        );
}
