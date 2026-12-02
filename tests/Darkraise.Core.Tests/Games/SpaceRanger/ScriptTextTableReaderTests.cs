using System.Linq;
using System.Text;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource;
using Darkraise.Games.SpaceRanger.Res.Formats.ScriptSource.Compile;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ScriptTextTableReaderTests
{
    private static byte[] Utf16(string text)
    {
        var body = Encoding.Unicode.GetBytes(text);
        var bytes = new byte[2 + body.Length];
        bytes[0] = 0xFF;
        bytes[1] = 0xFE;
        body.CopyTo(bytes, 2);
        return bytes;
    }

    [Fact]
    public void ReadsIdAndTextPairs()
    {
        var table = ScriptTextTableReader.ReadTextFile(Utf16("5=hello\r\n40=world\r\n"));

        Assert.Equal(new[] { (5, "hello"), (40, "world") }, table.Select(e => (e.Id, e.Text)));
    }

    [Fact]
    public void StripsTheUntranslatedDashPrefix()
    {
        var table = ScriptTextTableReader.ReadTextFile(Utf16("-5=hello\r\n"));

        Assert.Equal(5, Assert.Single(table).Id);
    }

    [Fact]
    public void KeepsEqualsSignsInsideTheText() =>
        Assert.Equal("a=b", Assert.Single(ScriptTextTableReader.ReadTextFile(Utf16("5=a=b\r\n"))).Text);

    [Fact]
    public void KeepsAnEmptyText() =>
        Assert.Equal(string.Empty, Assert.Single(ScriptTextTableReader.ReadTextFile(Utf16("3=\r\n"))).Text);

    [Fact]
    public void RoundTripsWhatTheWriterProduces()
    {
        ScriptTextEntry[] table = [new() { Id = 60, Text = "second" }, new() { Id = 0, Text = "first" }];

        Assert.Equal(
            table.Select(e => (e.Id, e.Text)),
            ScriptTextTableReader.ReadTextFile(ScriptTextTableWriter.Write(table)).Select(e => (e.Id, e.Text))
        );
    }

    [Fact]
    public void IgnoresALineWithNoSeparator() => Assert.Empty(ScriptTextTableReader.ReadTextFile(Utf16("not a row\r\n")));

    [Fact]
    public void IgnoresANonNumericIdentifier() => Assert.Empty(ScriptTextTableReader.ReadTextFile(Utf16("name=hello\r\n")));
}
