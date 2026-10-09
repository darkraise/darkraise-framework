namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlTierCG4Tests
{
    public DramlTierCG4Tests() => ThemeManager.Initialize();

    [Fact]
    public void Animate_ScalarProperties_AndChildSlot_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Animate Type="Bounce" IsActive="false">
                <Child>
                  <Icon Kind="Heart" />
                </Child>
              </Animate>
            </View>
            """
        );

        var animate = Assert.IsType<Animate>(view.Root);
        Assert.Equal(AnimationType.Bounce, animate.Type);
        Assert.False(animate.IsActive);
        Assert.NotNull(animate.Child);
        Assert.IsType<Icon>(animate.Child);
    }

    [Fact]
    public void Transition_ScalarProperties_AndChildSlot_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Transition Type="Slide" Direction="Left" Distance="30" Show="false">
                <Child>
                  <Label Text="content" />
                </Child>
              </Transition>
            </View>
            """
        );

        var transition = Assert.IsType<Transition>(view.Root);
        Assert.Equal(TransitionType.Slide, transition.Type);
        Assert.Equal(TransitionDirection.Left, transition.Direction);
        Assert.Equal(30f, transition.Distance);
        Assert.False(transition.Show);
        Assert.NotNull(transition.Child);
    }

    [Fact]
    public void Swap_ScalarProperties_AndContentSlots_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Swap Animation="Rotate" Variant="Filled" IsOn="true">
                <OnContent>
                  <Icon Kind="Sun" />
                </OnContent>
                <OffContent>
                  <Icon Kind="Moon" />
                </OffContent>
              </Swap>
            </View>
            """
        );

        var swap = Assert.IsType<Swap>(view.Root);
        Assert.Equal(SwapAnimation.Rotate, swap.Animation);
        Assert.Equal(SwapVariant.Filled, swap.Variant);
        Assert.True(swap.IsOn);
        Assert.NotNull(swap.OnContent);
        Assert.NotNull(swap.OffContent);
    }

    [Fact]
    public void Swap_IsOn_BindsTwoWay()
    {
        var vm = new ToggleVm();
        var view = DramlView.Parse("""<View><Swap Name="s" IsOn="{Bind On}" /></View>""", vm);
        var swap = view.Find<Swap>("s");

        vm.On = true; // push in
        Assert.True(swap.IsOn);

        swap.IsOn = false; // write back via IsOnChanged
        Assert.False(vm.On);
    }

    [Fact]
    public void AppBar_ScalarProperties_AndSlots_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <AppBar Title="Inbox" Subtitle="3 unread">
                <Leading>
                  <Icon Kind="Menu" />
                </Leading>
                <Trailing>
                  <Avatar Initials="AB" />
                </Trailing>
              </AppBar>
            </View>
            """
        );

        var bar = Assert.IsType<AppBar>(view.Root);
        Assert.Equal("Inbox", bar.Title);
        Assert.Equal("3 unread", bar.Subtitle);
        Assert.NotNull(bar.Leading);
        Assert.NotNull(bar.Trailing);
    }

    [Fact]
    public void AppShell_ScalarProperty_AndTopBarSlot_Parse()
    {
        // AppShell binds its sidebar/pages imperatively via Bind(); the declarable surface is
        // ShowSidebar plus the persistent region slots. Without Bind() the layout is not built,
        // so the slot setters just store the controls (no HWND required).
        var view = DramlView.Parse(
            """
            <View>
              <AppShell ShowSidebar="false">
                <TopBar>
                  <AppBar Title="Dashboard" />
                </TopBar>
              </AppShell>
            </View>
            """
        );

        var shell = Assert.IsType<AppShell>(view.Root);
        Assert.False(shell.ShowSidebar);
        Assert.NotNull(shell.TopBar);
        Assert.IsType<AppBar>(shell.TopBar);
    }

    [Fact]
    public void StatusBar_MessageAndCellsSlot_Parse()
    {
        var view = DramlView.Parse(
            """
            <View>
              <StatusBar Message="Indexing 3,204 files…">
                <Cells>
                  <Inline>
                    <Label Text="UTF-8" />
                    <Label Text="120%" />
                  </Inline>
                </Cells>
              </StatusBar>
            </View>
            """
        );

        var bar = Assert.IsType<StatusBar>(view.Root);
        Assert.Equal("Indexing 3,204 files…", bar.Message);
        var cells = Assert.IsType<Darkraise.Win32UI.Controls.LayoutPrimitives.Inline>(Assert.Single(bar.Cells));
        Assert.Equal(2, cells.Children.Count);
    }

    [Fact]
    public void StatusBar_LeadingSlot_Parses()
    {
        var view = DramlView.Parse(
            """
            <View>
              <StatusBar>
                <Leading>
                  <Label Text="12 users" />
                </Leading>
              </StatusBar>
            </View>
            """
        );

        var bar = Assert.IsType<StatusBar>(view.Root);
        var leading = Assert.IsType<Label>(bar.Leading);
        Assert.Equal("12 users", leading.Text);
    }

    [Fact]
    public void AppShell_StatusBarSlot_Parses()
    {
        var view = DramlView.Parse(
            """
            <View>
              <AppShell>
                <StatusBar>
                  <StatusBar Message="Ready" />
                </StatusBar>
              </AppShell>
            </View>
            """
        );

        var shell = Assert.IsType<AppShell>(view.Root);
        var bar = Assert.IsType<StatusBar>(shell.StatusBar);
        Assert.Equal("Ready", bar.Message);
    }

    [Fact]
    public void ThemeSwitcher_Parses_WithSizeAndSettingsPanel()
    {
        var view = DramlView.Parse("""<View><ThemeSwitcher Width="40" /></View>""");

        var switcher = Assert.IsType<ThemeSwitcher>(view.Root);
        Assert.Equal(40, switcher.Width);
        Assert.NotNull(switcher.Settings);
    }

    [Fact]
    public void ThemeSettings_ScalarProperties_AndRows_Parse()
    {
        var view = DramlView.Parse(
            """<View><ThemeSettings Size="Lg" DiscreteEditor="Segmented" SegmentedVariant="Filled" Chromeless="true" LabelWidth="140" /></View>"""
        );

        var settings = Assert.IsType<ThemeSettings>(view.Root);
        Assert.Equal(ThemeSettingsSize.Lg, settings.Size);
        Assert.Equal(AxisEditor.Segmented, settings.DiscreteEditor);
        Assert.Equal(SegmentedVariant.Filled, settings.SegmentedVariant);
        Assert.True(settings.Chromeless);
        Assert.Equal(140, settings.LabelWidth);
        Assert.Equal(420, settings.Width); // an explicit Size keeps its preset width under Chromeless
        // The form builds its axis rows as children on construction/rebuild.
        Assert.NotEmpty(settings.Children);
    }

    private sealed class ToggleVm : Darkraise.DarkraisePropertyChangedBase
    {
        private bool _on;
        public bool On
        {
            get => _on;
            set => Set(ref _on, value);
        }
    }
}
