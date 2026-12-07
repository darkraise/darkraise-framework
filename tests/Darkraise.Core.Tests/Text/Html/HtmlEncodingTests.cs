using System.Text;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;

namespace Darkraise.Tests.Text.Html;

public sealed class HtmlEncodingTests : IDisposable
{
    private const string Source =
        "<html><head><script>var s = \"中\";</script></head><body><p title=\"中 😀\">中 😀</p></body></html>";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"darkraise-html-encoding-{Guid.NewGuid():N}");

    public HtmlEncodingTests() => Directory.CreateDirectory(_directory);

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private static HtmlDocument Document(Encoding encoding)
    {
        var doc = HtmlParser.Parse(Source);
        doc.Encoding = encoding;
        return doc;
    }

    private static byte[] ToStream(Action<Stream> write)
    {
        using var stream = new MemoryStream();
        write(stream);
        return stream.ToArray();
    }

    private static async Task<byte[]> ToStreamAsync(Func<Stream, Task> write)
    {
        using var stream = new MemoryStream();
        await write(stream);
        return stream.ToArray();
    }

    private async Task<byte[]> BytesOf(string path)
    {
        var file = Path.Combine(_directory, "out.html");
        switch (path)
        {
            case "Save(path)":
                Document(Encoding.Latin1).Save(file);
                return File.ReadAllBytes(file);
            case "Save(stream)":
                return ToStream(stream => Document(Encoding.Latin1).Save(stream));
            case "SaveAsync(path)":
                await Document(Encoding.Latin1).SaveAsync(file);
                return File.ReadAllBytes(file);
            case "SaveAsync(stream)":
                return await ToStreamAsync(stream => Document(Encoding.Latin1).SaveAsync(stream));
            case "WriteToStream(doc, stream)":
                return ToStream(stream => HtmlWriter.WriteToStream(Document(Encoding.Latin1), stream));
            case "WriteToStream(doc, stream, Latin1)":
                return ToStream(stream => HtmlWriter.WriteToStream(Document(Encoding.UTF8), stream, Encoding.Latin1));
            default:
                throw new ArgumentOutOfRangeException(nameof(path), path, null);
        }
    }

    [Theory]
    [InlineData("Save(path)")]
    [InlineData("Save(stream)")]
    [InlineData("SaveAsync(path)")]
    [InlineData("SaveAsync(stream)")]
    [InlineData("WriteToStream(doc, stream)")]
    [InlineData("WriteToStream(doc, stream, Latin1)")]
    public async Task Unrepresentable_characters_are_written_as_numeric_references(string path)
    {
        var text = Encoding.Latin1.GetString(await BytesOf(path));

        Assert.Contains("title=\"&#x4E2D; &#x1F600;\"", text);
        Assert.Contains(">&#x4E2D; &#x1F600;</p>", text);
        Assert.Contains("var s = \"?\";", text);
        var p = HtmlParser.Parse(text).GetElementsByTagName("p")[0];
        Assert.Equal("中 😀", p.InnerText);
        Assert.Equal("中 😀", p.GetAttribute("title"));
    }

    [Fact]
    public void Representable_characters_are_written_as_characters()
    {
        var utf8 = Encoding.UTF8.GetString(ToStream(stream => Document(Encoding.UTF8).Save(stream)));
        Assert.Contains("中 😀", utf8);
        Assert.DoesNotContain("&#x", utf8);

        var cafe = HtmlParser.Parse("<html><head></head><body><p>café ©</p></body></html>");
        cafe.Encoding = Encoding.Latin1;
        var latin1 = ToStream(stream => cafe.Save(stream));
        Assert.True(latin1.AsSpan().IndexOf(Encoding.Latin1.GetBytes("café ©")) >= 0);
        Assert.DoesNotContain("&#x", Encoding.Latin1.GetString(latin1));

        var html = Document(Encoding.Latin1).ToHtml();
        Assert.Contains("中 😀", html);
        Assert.DoesNotContain("&#x", html);
    }
}
