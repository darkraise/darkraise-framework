using Darkraise.Text;
using Darkraise.Text.Structured.Builders;

namespace Darkraise.Tests.Text.Structured;

public class StructuredTextReaderTests
{
    [Fact]
    public void ReadFromText_UnclosedBlockAfterClosedBlock_IgnoresTheUnclosedBlock()
    {
        var reader = TextServiceFactory.GetBuilder().HasBlock(b => b.AsDefault()).Build();

        var blocks = reader.ReadFromText("a {\n}\n b {").ToList();

        var block = Assert.Single(blocks);
        Assert.Equal(0, block.StartIndex);
        Assert.Equal(0, block.Level);
        Assert.Equal("a {\n}", block.Content);
    }
}
