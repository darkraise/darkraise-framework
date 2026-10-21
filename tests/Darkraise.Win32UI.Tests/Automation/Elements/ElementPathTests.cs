using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Tests.Automation.Support;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

public class ElementPathTests
{
    [Theory]
    [InlineData(ElementRole.PushButton, "Save", 1, @"push button ""Save""")]
    [InlineData(ElementRole.PushButton, "Save", 2, @"push button ""Save""#2")]
    [InlineData(ElementRole.List, "", 1, "list")]
    [InlineData(ElementRole.List, "", 3, "list#3")]
    [InlineData(ElementRole.Text, @"Say ""hi""\now", 1, @"editable text ""Say \""hi\""\\now""")]
    [InlineData(ElementRole.Window, "a/b#c", 1, @"window ""a/b#c""")]
    [InlineData(ElementRole.PushButton, "Lưu tệp", 1, "push button \"Lưu tệp\"")]
    [InlineData(ElementRole.PushButton, "保存 \U0001F600", 2, "push button \"保存 \U0001F600\"#2")]
    public void Append_ToTheRoot_WritesOneSegment(ElementRole role, string name, int occurrence, string expected) =>
        Assert.Equal(expected, ElementPath.Append("", role, name, occurrence));

    [Fact]
    public void Append_ToAParent_JoinsWithASlash() =>
        Assert.Equal(
            @"window ""Save""/push button ""Save""#2",
            ElementPath.Append(@"window ""Save""", ElementRole.PushButton, "Save", 2)
        );

    [Fact]
    public void Append_WithoutAParentPathOrARoleName_GivesNoPath()
    {
        Assert.Null(ElementPath.Append(null, ElementRole.PushButton, "Save", 1));
        Assert.Null(ElementPath.Append("", ElementRole.None, "Save", 1));
        Assert.Null(ElementPath.Append("", (ElementRole)0x99, "Save", 1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Append_WithAnOccurrenceBelowOne_Throws(int occurrence) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ElementPath.Append("", ElementRole.PushButton, "Save", occurrence));

    [Theory]
    [InlineData(@"push button ""Save""")]
    [InlineData(@"window ""Save""#2/push button ""Save""")]
    [InlineData("list#3/list item")]
    [InlineData(@"editable text ""Say \""hi\""\\now""")]
    [InlineData(@"window ""a/b#c""/title bar")]
    [InlineData("window \"Tệp\"/push button \"保存 \U0001F600\"#2")]
    public void Parse_ThenAppend_RoundTrips(string path)
    {
        var segments = ElementPath.Parse(path);
        Assert.NotNull(segments);
        string? rebuilt = "";
        foreach (var segment in segments)
            rebuilt = ElementPath.Append(rebuilt, segment.Role, segment.Name, segment.Occurrence);
        Assert.Equal(path, rebuilt);
    }

    [Fact]
    public void Parse_ReadsRoleNameAndOccurrence() =>
        Assert.Equal(
            [
                new ElementPath.Segment(ElementRole.Window, "Save", 2),
                new ElementPath.Segment(ElementRole.PushButton, @"Say ""hi""", 1),
            ],
            ElementPath.Parse(@"window ""Save""#2/push button ""Say \""hi\""""")
        );

    [Fact]
    public void Parse_OfTheEmptyPath_HasNoSegment()
    {
        var segments = ElementPath.Parse("");
        Assert.NotNull(segments);
        Assert.Empty(segments);
    }

    [Fact]
    public void Parse_AcceptsAnExplicitFirstOccurrence() =>
        Assert.Equal([new ElementPath.Segment(ElementRole.PushButton, "Save", 1)], ElementPath.Parse(@"push button ""Save""#1"));

    [Fact]
    public void Parse_ReadsTheLargestOccurrence() =>
        Assert.Equal(
            [new ElementPath.Segment(ElementRole.PushButton, "Save", int.MaxValue)],
            ElementPath.Parse(@"push button ""Save""#2147483647")
        );

    [Theory]
    [InlineData("pushbutton")]
    [InlineData("Push button")]
    [InlineData(@"push button ""Save")]
    [InlineData(@"push button ""Save""x")]
    [InlineData(@"push button """"")]
    [InlineData(@"push button ""a\b""")]
    [InlineData("push button#0")]
    [InlineData("push button#")]
    [InlineData("push button#x")]
    [InlineData("push button#00")]
    [InlineData("push button#01")]
    [InlineData("push button#02")]
    [InlineData("push button#2147483648")]
    [InlineData("push button#4294967297")]
    [InlineData("push button#٢")]
    [InlineData("push button/")]
    [InlineData("/push button")]
    [InlineData("list//list item")]
    [InlineData(@" push button ""Save""")]
    public void Parse_OfAMalformedPath_IsNull(string path) => Assert.Null(ElementPath.Parse(path));

    [Fact]
    public void AnElementOutsideAFinder_HasNoPath()
    {
        using var element = new FakeAccessible("x").ToElement();
        Assert.Null(element.Path);
    }
}
