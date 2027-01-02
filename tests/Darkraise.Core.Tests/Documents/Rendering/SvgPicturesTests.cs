using System.Diagnostics;
using System.Xml.Linq;
using Darkraise.Documents.Rendering;

namespace Darkraise.Tests.Documents.Rendering;

public sealed class SvgPicturesTests
{
    [Fact]
    public void Many_drawings_of_one_picture_become_pictures_in_linear_time()
    {
        const int Count = 200_000;
        XElement body = XElement.Parse(
            $"<body>{string.Concat(Enumerable.Repeat("<b/>", Count))}"
                + $"{string.Concat(Enumerable.Repeat("a<svg><image href='a'/></svg>", Count))}</body>"
        );
        long start = Stopwatch.GetTimestamp();

        SvgPictures.Settle(body, XNamespace.None, _ => null, TestContext.Current.CancellationToken);

        Assert.True(Stopwatch.GetElapsedTime(start) < TimeSpan.FromSeconds(20));
        Assert.Equal(
            ["b", "a", "img"],
            body.Nodes().Select(node => (node as XElement)?.Name.LocalName ?? node.ToString()).Distinct()
        );
        Assert.Equal(Count, body.Elements("img").Count(one => (string?)one.Attribute("src") == "a"));
    }
}
