using System.Xml.Linq;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Win32UI.Tests.Diagnostics;

[Collection("ThemeManager")]
public class DiagnosticsDocumentationTests
{
    private const string FrameTimingsId = "T:Darkraise.Win32UI.Diagnostics.FrameTimings";

    [Theory]
    [InlineData(FrameTimingsId)]
    [InlineData("E:Darkraise.Win32UI.Controls.Window.FrameTimed")]
    [InlineData("P:Darkraise.Win32UI.Theming.MotionSettings.Override")]
    public void NewPublicApi_IsDocumented(string id)
    {
        var path = Path.ChangeExtension(typeof(Window).Assembly.Location, ".xml");
        var member = XDocument
            .Load(path)
            .Descendants("member")
            .SingleOrDefault(candidate => (string?)candidate.Attribute("name") == id);

        Assert.NotNull(member);
        Assert.False(string.IsNullOrWhiteSpace(member.Element("summary")?.Value));
        if (id == FrameTimingsId)
        {
            string[] expected = ["FrameNumber", "Layout", "LayoutPasses", "Record", "Paint", "Present", "IsPartial"];
            var documented = member
                .Elements("param")
                .Where(parameter => !string.IsNullOrWhiteSpace(parameter.Value))
                .Select(parameter => (string?)parameter.Attribute("name"));
            Assert.Equal(expected, documented);
        }
    }
}
