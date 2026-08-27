namespace Darkraise.Tests.Win32UI;

using System.Collections.Generic;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Layout.Responsive;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class EscapeHatchTests
{
    public EscapeHatchTests() => ThemeManager.Initialize();

    [Fact]
    public void ActiveCallbackRunsAndReverts()
    {
        var button = View.Button("Save")
            .At(Breakpoint.Base, b => b.Text("Save"))
            .At(Breakpoint.Lg, b => b.Text("Save changes"))
            .Build();
        button.IsVisualNode = true;

        button.ApplyResponsive(800);
        Assert.Equal("Save", button.Text);

        button.ApplyResponsive(1100);
        Assert.Equal("Save changes", button.Text);

        button.ApplyResponsive(800);
        Assert.Equal("Save", button.Text);
    }

    [Fact]
    public void CallbackFiresOnlyOnBucketTransition()
    {
        int calls = 0;
        var button = View.Button("x").At(Breakpoint.Base, _ => calls++).At(Breakpoint.Lg, _ => calls++).Build();
        button.IsVisualNode = true;

        button.ApplyResponsive(1100);
        int afterFirst = calls;

        button.ApplyResponsive(1150); // same bucket
        button.ApplyResponsive(1200); // same bucket
        Assert.Equal(afterFirst, calls);

        button.ApplyResponsive(800); // new bucket
        Assert.Equal(afterFirst + 1, calls);
    }

    [Fact]
    public void OnlyTheHighestActiveCallbackRuns()
    {
        var log = new List<string>();
        var button = View.Button("x")
            .At(Breakpoint.Base, _ => log.Add("base"))
            .At(Breakpoint.Md, _ => log.Add("md"))
            .At(Breakpoint.Xl, _ => log.Add("xl"))
            .Build();
        button.IsVisualNode = true;

        button.ApplyResponsive(900);

        Assert.Equal(["md"], log);
    }

    [Fact]
    public void CallbacksCoexistWithDeclarativeRules()
    {
        var button = View.Button("Save").At(Breakpoint.Lg, b => b.Text("Save changes")).WidthAt(Breakpoint.Lg, 200).Build();
        button.IsVisualNode = true;

        button.ApplyResponsive(1100);

        Assert.Equal("Save changes", button.Text);
        Assert.Equal(200, button.Width);
    }

    [Fact]
    public void NoCallbackRunsBelowEveryThreshold()
    {
        var log = new List<string>();
        var button = View.Button("x").At(Breakpoint.Lg, _ => log.Add("lg")).Build();
        button.IsVisualNode = true;

        button.ApplyResponsive(500);

        Assert.Empty(log);
    }
}
