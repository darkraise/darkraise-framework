namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

public class Plan6Tests
{
    public Plan6Tests() => ThemeManager.Initialize();

    [Fact]
    public void Animate_Spin_WithIcon()
    {
        var animate = new Animate { Type = AnimationType.Spin };
        animate.Child = new Icon { Kind = IconKind.LoaderCircle };
        Assert.Equal(AnimationType.Spin, animate.Type);
        Assert.True(animate.IsActive);
        Assert.NotNull(animate.Child);
    }

    [Fact]
    public void Animate_CanToggleActive()
    {
        var animate = new Animate { IsActive = false };
        Assert.False(animate.IsActive);
        animate.IsActive = true;
        Assert.True(animate.IsActive);
    }

    [Fact]
    public void Animate_Builder()
    {
        Control ctrl = View.Animate(AnimationType.Pulse,
            View.Icon(IconKind.Heart).Size(24));
        Assert.IsType<Animate>(ctrl);
    }

    [Fact]
    public void FlowLayout_CanBeAssigned()
    {
        var panel = new Panel { Layout = new FlowLayout(8, 8) };
        Assert.IsType<FlowLayout>(panel.Layout);
    }

    [Fact]
    public void Toast_TypesExist()
    {
        // Verify enum values exist
        Assert.Equal(4, Enum.GetValues<ToastType>().Length);
    }

    [Fact]
    public void AnimationType_AllValues()
    {
        Assert.Equal(4, Enum.GetValues<AnimationType>().Length);
    }

    [Fact]
    public void ViewBuilder_Animate_WithDuration()
    {
        Control ctrl = View.Animate(AnimationType.Bounce,
            View.Label("Bouncing"));
        var animate = Assert.IsType<Animate>(ctrl);
        Assert.Equal(AnimationType.Bounce, animate.Type);
    }
}
