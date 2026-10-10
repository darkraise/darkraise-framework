using Darkraise.Text.Html.Collections;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests.Text.Html;

public class HtmlCollectionConcurrencyTests
{
    [Fact]
    public async Task ChildNodeList_ConcurrentAppendsAndReads_KeepsEveryNode()
    {
        var doc = HtmlParser.Parse("<html><body></body></html>");
        var list = new HtmlChildNodeList(doc.CreateElement("div"));
        var spans = Enumerable
            .Range(0, 8)
            .Select(_ => Enumerable.Range(0, 200).Select(_ => doc.CreateElement("span")).ToArray())
            .ToArray();

        var workers = spans.Select(batch =>
            Task.Run(() =>
            {
                foreach (var span in batch)
                {
                    list.Append(span);
                    _ = list.Count;
                    foreach (var _ in list) { }
                }
            })
        );
        await Task.WhenAll(workers);

        Assert.Equal(1600, list.Count);
    }
}
