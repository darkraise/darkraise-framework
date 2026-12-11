using Darkraise.Games.SpaceRanger.Res;

namespace Darkraise.Tests.Games.SpaceRanger;

public sealed class ResFormatExceptionTests
{
    [Fact]
    public void ResFormatException_is_a_file_format_exception()
    {
        var inner = new InvalidDataException("short");
        Exception plain = new ResFormatException("zl01", 4, "m");
        Exception wrapping = new ResFormatException("pkg", 9, "m2", inner);

        Assert.True(plain is Darkraise.Imaging.FileFormatException);
        Assert.True(wrapping is Darkraise.Imaging.FileFormatException);

        var first = Assert.IsType<ResFormatException>(plain);
        Assert.Equal("zl01", first.FormatName);
        Assert.Equal(4, first.Offset);
        Assert.Equal("m", first.Message);
        Assert.Null(first.InnerException);

        var second = Assert.IsType<ResFormatException>(wrapping);
        Assert.Equal("pkg", second.FormatName);
        Assert.Equal(9, second.Offset);
        Assert.Equal("m2", second.Message);
        Assert.Same(inner, second.InnerException);
    }
}
