using System.Runtime.InteropServices;
using Darkraise.Win32UI.Automation.Elements;
using Darkraise.Win32UI.Automation.Interop;

namespace Darkraise.Win32UI.Tests.Automation.Elements;

public class ElementRoleNamesTests
{
    const int LangEnglish = 0x09;

    static readonly string[] Canonical =
    [
        "title bar",
        "menu bar",
        "scroll bar",
        "grip",
        "sound",
        "cursor",
        "caret",
        "alert",
        "window",
        "client",
        "popup menu",
        "menu item",
        "tool tip",
        "application",
        "document",
        "pane",
        "chart",
        "dialog",
        "border",
        "grouping",
        "separator",
        "tool bar",
        "status bar",
        "table",
        "column header",
        "row header",
        "column",
        "row",
        "cell",
        "link",
        "help balloon",
        "character",
        "list",
        "list item",
        "outline",
        "outline item",
        "page tab",
        "property page",
        "indicator",
        "graphic",
        "text",
        "editable text",
        "push button",
        "check box",
        "radio button",
        "combo box",
        "drop down",
        "progress bar",
        "dial",
        "hot key field",
        "slider",
        "spin box",
        "diagram",
        "animation",
        "equation",
        "drop down button",
        "menu button",
        "grid drop down button",
        "white space",
        "page tab list",
        "clock",
        "split button",
        "IP address",
        "outline button",
    ];

    static IEnumerable<ElementRole> Roles => Enum.GetValues<ElementRole>().Where(role => role != ElementRole.None);

    [Fact]
    public void All_IsTheCanonicalListInRoleOrder() => Assert.Equal(Canonical, ElementRoleNames.All);

    [Fact]
    public void EveryRole_RoundTripsThroughItsName()
    {
        Assert.Equal(64, Roles.Count());
        foreach (var role in Roles)
        {
            var name = ElementRoleNames.Name(role);
            Assert.NotNull(name);
            Assert.True(ElementRoleNames.TryParse(name, out var parsed), name);
            Assert.Equal(role, parsed);
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x41)]
    [InlineData(-1)]
    public void Name_OfNoneOrAnUnlistedValue_IsNull(int value) => Assert.Null(ElementRoleNames.Name((ElementRole)value));

    [Theory]
    [InlineData("Push Button")]
    [InlineData("PUSH BUTTON")]
    [InlineData("push button ")]
    [InlineData("pushbutton")]
    [InlineData("")]
    public void TryParse_IsOrdinalAndCaseSensitive(string name)
    {
        Assert.False(ElementRoleNames.TryParse(name, out var role));
        Assert.Equal(ElementRole.None, role);
    }

    [Fact]
    public void TheTextRoles_AreNamedAsMsaaNamesThem()
    {
        Assert.Equal("text", ElementRoleNames.Name(ElementRole.StaticText));
        Assert.Equal("editable text", ElementRoleNames.Name(ElementRole.Text));
        Assert.Equal("push button", ElementRoleNames.Name(ElementRole.PushButton));
    }

    [Fact]
    public void OnAnEnglishSystem_GetRoleTextAgreesWithEveryName()
    {
        Assert.SkipUnless((GetUserDefaultUILanguage() & 0x3FF) == LangEnglish, "The display language is not English.");
        foreach (var role in Roles)
        {
            var buffer = new char[256];
            var length = NativeMethods.GetRoleTextW((uint)role, buffer, (uint)buffer.Length);
            Assert.Equal(ElementRoleNames.Name(role), new string(buffer, 0, length));
        }
    }

    [DllImport("kernel32.dll")]
    static extern ushort GetUserDefaultUILanguage();
}
