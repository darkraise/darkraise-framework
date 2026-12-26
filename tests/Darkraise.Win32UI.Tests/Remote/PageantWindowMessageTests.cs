using Darkraise.Win32UI.Remote;
using Darkraise.Win32UI.Tests.Automation.Windows;

namespace Darkraise.Win32UI.Tests.Remote;

// The calls themselves, on a window of the test. Its title is random and its class STATIC, so neither the user's Pageant nor a
// program that looks for one takes part.
[Collection(AutomationWindowsCollectionDefinition.Name)]
public sealed class PageantWindowMessageTests
{
    [Fact]
    public void A_window_of_this_user_is_found_by_its_class_and_its_title()
    {
        using var window = new PumpedTestWindow($"darkraise pageant test {Guid.NewGuid()}");

        Assert.Equal(window.Handle, PageantWindow.Find("STATIC", window.Title));
        Assert.Equal((nint)0, PageantWindow.Find("STATIC", window.Title + "."));
        Assert.Equal((nint)0, PageantWindow.Find("BUTTON", window.Title));
    }

    // STATIC does not know the message and answers 0, as a window does that is no Pageant.
    [Fact]
    public void A_window_that_does_not_know_the_message_has_not_answered()
    {
        using var window = new PumpedTestWindow($"darkraise pageant test {Guid.NewGuid()}");

        Assert.False(PageantWindow.Send(window.Handle, "PageantRequest" + Guid.NewGuid().ToString("N")));
    }
}
