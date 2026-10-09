namespace Darkraise.Win32UI.Tests.Generators;

using System.Linq;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

// CompiledAvatarGroupView.draml is compiled by the real DruiGenerator during this project's build, so this
// exercises the emitted code rather than a string. AvatarGroup renders a private slot list and never reads
// ContainerControl.Children, so a container-shaped emit would compile, run, and paint nothing — only
// inspecting Slots catches that.
[Collection("ThemeManager")]
public class CompiledAvatarGroupTests
{
    public CompiledAvatarGroupTests() => ThemeManager.Initialize();

    private static AvatarGroup Arrange()
    {
        var view = new CompiledAvatarGroupView();
        view.Initialize(new CompiledLoginViewModel());
        return (AvatarGroup)view.Root;
    }

    [Fact]
    public void CompiledAvatarChildren_LandInSlots_NotChildren()
    {
        var group = Arrange();

        Assert.Equal(3, group.Avatars.Count);
        Assert.Empty(group.Children);
        Assert.Equal(["AB", "CD", "+1"], group.Slots.Select(s => s.Initials));
    }

    [Fact]
    public void CompiledAvatarGroup_MeasuresItsStackedFootprint()
    {
        var group = Arrange();
        int px = Avatar.PixelSize(Avatar.AvatarSize.Lg);
        int step = px - px / 3;

        var measured = group.MeasureOverride(new Size(0, 0));

        Assert.Equal(2 * step + px, measured.Width); // 3 slots: two shown + the "+1" overflow disc
        Assert.Equal(px, measured.Height);
    }

    [Fact]
    public void CompiledAvatarGroup_StampsTheGroupSizeOnEveryDisc()
    {
        var group = Arrange();

        Assert.Equal(Avatar.AvatarSize.Lg, group.Size);
        Assert.All(group.Slots, s => Assert.Equal(Avatar.AvatarSize.Lg, s.Size));
    }
}
