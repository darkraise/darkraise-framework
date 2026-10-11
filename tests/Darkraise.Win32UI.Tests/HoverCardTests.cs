namespace Darkraise.Win32UI.Tests;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class HoverCardTests
{
    public HoverCardTests() => ThemeManager.Initialize();

    // A bare text Label dropped into a vertical Stack is stretched to the full row
    // width (StackAlign.Stretch). A HoverCard anchored to it then anchors to a
    // full-width box whose centre is the window centre — so a Bottom/Top card opens
    // centred on the window instead of under the text. This reproduces the report.
    [Fact]
    public void TriggerLabelInVerticalStack_StretchesFullWidth()
    {
        var label = new Label { Text = "@octocat" };
        var stack = new StackPanel { IsVisualNode = true };
        stack.Add(label);
        stack.ArrangeOverride(new Rectangle(0, 0, 600, 200));

        var card = new HoverCard
        {
            Target = label,
            Content = new Label { Text = "profile" },
        };
        var rect = card.GetTriggerScreenRectForTest();

        Assert.Equal(600, rect.Width); // full-width box -> centre is the window centre
    }

    // The fix: wrap the trigger in a content-sized Inline (horizontal) so the label
    // hugs its text. The HoverCard then anchors to the narrow text box — under the
    // text, not centred.
    [Fact]
    public void TriggerLabelInInlineRow_IsContentSized()
    {
        var label = new Label { Text = "@octocat" };
        var row = new Inline { IsVisualNode = true };
        row.Add(label);
        row.ArrangeOverride(new Rectangle(0, 0, 600, 200));

        var card = new HoverCard
        {
            Target = label,
            Content = new Label { Text = "profile" },
        };
        var rect = card.GetTriggerScreenRectForTest();

        Assert.True(rect.Width > 0 && rect.Width < 600, $"expected a content-sized trigger, got width {rect.Width}");
    }
}
