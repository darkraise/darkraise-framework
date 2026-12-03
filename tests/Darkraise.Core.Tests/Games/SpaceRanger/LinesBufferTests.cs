using Darkraise.Games.SpaceRanger.Readers;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class LinesBufferTests
{
    [Fact]
    public void Get_ReturnsLinesSequentially()
    {
        var buffer = new LinesBuffer(["a", "b", "c"]);

        Assert.Equal("a", buffer.Get());
        Assert.Equal("b", buffer.Get());
        Assert.Equal("c", buffer.Get());
    }

    [Fact]
    public void Get_PastEnd_ReturnsNull()
    {
        var buffer = new LinesBuffer(["only"]);

        Assert.Equal("only", buffer.Get());
        Assert.Null(buffer.Get());
        Assert.Null(buffer.Get());
    }

    [Fact]
    public void Get_EmptyArray_ReturnsNull()
    {
        var buffer = new LinesBuffer([]);
        Assert.Null(buffer.Get());
    }

    [Fact]
    public void Seek_RewindsPosition()
    {
        var buffer = new LinesBuffer(["a", "b", "c"]);

        buffer.Get(); // "a" - index 1
        buffer.Get(); // "b" - index 2
        buffer.Seek(-1); // back to index 1

        Assert.Equal("b", buffer.Get());
    }

    [Fact]
    public void Seek_ForwardAdvancesPosition()
    {
        var buffer = new LinesBuffer(["a", "b", "c"]);

        buffer.Seek(2); // skip to index 2

        Assert.Equal("c", buffer.Get());
    }

    [Fact]
    public void Seek_ReturnsNewIndex()
    {
        var buffer = new LinesBuffer(["a", "b", "c"]);

        buffer.Get(); // index becomes 1
        var newIndex = buffer.Seek(1);

        Assert.Equal(2, newIndex);
    }
}
