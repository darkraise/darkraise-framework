namespace Darkraise.Win32UI.Tests.Draml;

using Darkraise.Mvvm;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DramlHierarchyTests
{
    public DramlHierarchyTests() => ThemeManager.Initialize();

    private sealed class MenuVm
    {
        public int Executions;
        private RelayCommand? _signIn;
        public RelayCommand SignInCommand => _signIn ??= new RelayCommand(() => Executions++, () => true);
    }

    // ── TreeView ──

    [Fact]
    public void TreeView_NestedNodes_BuildToDepth()
    {
        var view = DramlView.Parse(
            """
            <View>
              <TreeView>
                <Node Text="A" IsExpanded="true">
                  <Node Text="A.1">
                    <Node Text="A.1.a" IsChecked="true" />
                  </Node>
                  <Node Text="A.2" Icon="Folder" />
                </Node>
                <Node Text="B" />
              </TreeView>
            </View>
            """
        );

        var tree = Assert.IsType<TreeView>(view.Root);
        Assert.Equal(2, tree.Nodes.Count);
        var a = tree.Nodes[0];
        Assert.True(a.IsExpanded);
        Assert.Equal(2, a.Children.Count);
        var leaf = Assert.Single(a.Children[0].Children);
        Assert.Equal("A.1.a", leaf.Text);
        Assert.True(leaf.IsChecked);
        Assert.Equal(IconKind.Folder, a.Children[1].Icon);
        Assert.Empty(tree.Nodes[1].Children);
    }

    [Fact]
    public void TreeView_DeepSingleChain_Builds()
    {
        var view = DramlView.Parse(
            """
            <View>
              <TreeView>
                <Node Text="1">
                  <Node Text="2">
                    <Node Text="3">
                      <Node Text="4">
                        <Node Text="5">
                          <Node Text="6" />
                        </Node>
                      </Node>
                    </Node>
                  </Node>
                </Node>
              </TreeView>
            </View>
            """
        );

        var node = Assert.IsType<TreeView>(view.Root).Nodes[0];
        for (var depth = 2; depth <= 6; depth++)
            node = Assert.Single(node.Children);
        Assert.Equal("6", node.Text);
    }

    [Fact]
    public void TreeView_UnknownAttributeOnDeepNode_PointsAtThatNode()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse(
                """
                <View>
                  <TreeView>
                    <Node Text="a">
                      <Node Text="a.1" Nope="x" />
                    </Node>
                  </TreeView>
                </View>
                """
            )
        );

        Assert.Contains("Nope", ex.Message);
        Assert.Equal(4, ex.Line);
    }

    [Fact]
    public void TreeView_WrongChildElement_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse(
                """
                <View>
                  <TreeView>
                    <Node Text="a">
                      <Label Text="oops" />
                    </Node>
                  </TreeView>
                </View>
                """
            )
        );

        Assert.Contains("expected <Node>", ex.Message);
        Assert.Equal(4, ex.Line);
    }

    [Fact]
    public void TreeView_MissingRequiredText_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() => DramlView.Parse("""<View><TreeView><Node /></TreeView></View>"""));
        Assert.Contains("Text", ex.Message);
    }

    // ── Menu ──

    [Fact]
    public void Menu_NestedItems_SubmenuSeparatorAndCommand()
    {
        var vm = new MenuVm();
        var view = DramlView.Parse(
            """
            <View>
              <Menu>
                <Item Text="File">
                  <Item Text="Sign in" Command="SignInCommand" ShortcutText="Ctrl+S" />
                  <Item IsSeparator="true" />
                  <Item Text="Exit" IsEnabled="false" />
                </Item>
              </Menu>
            </View>
            """,
            vm
        );

        var menu = Assert.IsType<Menu>(view.Root);
        var file = Assert.Single(menu.Items);
        Assert.Equal(3, file.Children.Count);
        Assert.Same(vm.SignInCommand, file.Children[0].Command);
        Assert.Equal("Ctrl+S", file.Children[0].ShortcutText);
        Assert.True(file.Children[1].IsSeparator);
        Assert.False(file.Children[2].IsEnabled);
    }

    [Fact]
    public void Menu_SeparatorWithChildren_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse(
                """
                <View>
                  <Menu>
                    <Item IsSeparator="true">
                      <Item Text="nope" />
                    </Item>
                  </Menu>
                </View>
                """
            )
        );
        Assert.Contains("separator", ex.Message);
    }

    [Fact]
    public void Menu_CommandOnMissingProperty_Throws()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse("""<View><Menu><Item Text="X" Command="Missing" /></Menu></View>""", new MenuVm())
        );
        Assert.Contains("Missing", ex.Message);
    }

    // ── CascadeSelect ──

    [Fact]
    public void CascadeSelect_RootsAndNestedNodes_Build()
    {
        var view = DramlView.Parse(
            """
            <View>
              <CascadeSelect Placeholder="Pick a region">
                <Node Text="Asia">
                  <Node Text="Vietnam" />
                  <Node Text="Japan" />
                </Node>
                <Node Text="Europe" />
              </CascadeSelect>
            </View>
            """
        );

        var cascade = Assert.IsType<CascadeSelect>(view.Root);
        Assert.Equal(2, cascade.Roots.Count);
        Assert.Equal(2, cascade.Roots[0].Children.Count);
        Assert.Empty(cascade.Roots[1].Children);
    }

    // ── Regression: flat item handlers unaffected by the recursive-item extension ──

    [Fact]
    public void Segment_StillRejectsChildElements()
    {
        var ex = Assert.Throws<DramlParseException>(() =>
            DramlView.Parse(
                """<View><SegmentedControl><Segment Text="A"><Label Text="no" /></Segment></SegmentedControl></View>"""
            )
        );
        Assert.Contains("does not accept child elements", ex.Message);
    }
}
