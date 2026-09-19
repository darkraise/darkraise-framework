namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Draml;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class MenuCheckedItemTests
{
    public MenuCheckedItemTests() => ThemeManager.Initialize();

    [Fact]
    public void RowIcon_CheckedRow_IsTheCheckGlyph() =>
        Assert.Equal(
            IconKind.Check,
            MenuRendering.RowIcon(
                new MenuItem
                {
                    Text = "Wrap",
                    Icon = IconKind.Folder,
                    IsChecked = true,
                }
            )
        );

    [Fact]
    public void RowIcon_UncheckedRow_IsItsOwnIcon() =>
        Assert.Equal(IconKind.Folder, MenuRendering.RowIcon(new MenuItem { Text = "Open", Icon = IconKind.Folder }));

    [Fact]
    public void Paint_CheckedRow_SkipsTheCustomIcon()
    {
        bool customPainted = false;
        var item = new MenuItem
        {
            Text = "Wrap",
            IsChecked = true,
            CustomIcon = (_, _, _, _, _) => customPainted = true,
        };

        MenuRendering.Paint(new RecordingDrawingContext(), [item], 200, 0, -1, SurfaceLevel.Surface3);

        Assert.False(customPainted);
    }

    [Fact]
    public void Paint_UncheckedRow_PaintsTheCustomIcon()
    {
        bool customPainted = false;
        var item = new MenuItem { Text = "Wrap", CustomIcon = (_, _, _, _, _) => customPainted = true };

        MenuRendering.Paint(new RecordingDrawingContext(), [item], 200, 0, -1, SurfaceLevel.Surface3);

        Assert.True(customPainted);
    }

    [Fact]
    public void Draml_Menu_ParsesItemStyleAndIsChecked()
    {
        var view = DramlView.Parse(
            """
            <View>
              <Menu ItemStyle="Ghost">
                <Item Text="View">
                  <Item Text="Word Wrap" IsChecked="true" />
                  <Item Text="Minimap" />
                </Item>
              </Menu>
            </View>
            """
        );

        var menu = Assert.IsType<Menu>(view.Root);
        Assert.Equal(MenuItemStyle.Ghost, menu.ItemStyle);
        var viewItem = Assert.Single(menu.Items);
        Assert.True(viewItem.Children[0].IsChecked);
        Assert.False(viewItem.Children[1].IsChecked);
    }

    [Fact]
    public void Draml_DropdownMenu_AcceptsIsChecked()
    {
        var view = DramlView.Parse(
            """
            <View>
              <DropdownMenu>
                <Item Text="By Name" IsChecked="true" />
                <Item Text="By Date" />
              </DropdownMenu>
            </View>
            """
        );

        var menu = Assert.IsType<DropdownMenu>(view.Root);
        Assert.True(menu.ItemsForTest[0].IsChecked);
        Assert.False(menu.ItemsForTest[1].IsChecked);
    }

    [Fact]
    public void Paint_CheckedRowWithAnIcon_DrawsTheCheckGlyphNotItsIcon()
    {
        static List<int> PathsOf(MenuItem item)
        {
            var ctx = new RecordingDrawingContext();
            MenuRendering.Paint(ctx, [item], 200, 0, -1, SurfaceLevel.Surface3);
            return ctx.PathPointCounts;
        }

        var checkedFolder = PathsOf(
            new MenuItem
            {
                Text = "Wrap",
                Icon = IconKind.Folder,
                IsChecked = true,
            }
        );
        var plainCheck = PathsOf(new MenuItem { Text = "Wrap", Icon = IconKind.Check });
        var plainFolder = PathsOf(new MenuItem { Text = "Wrap", Icon = IconKind.Folder });

        Assert.NotEmpty(plainCheck);
        Assert.Equal(plainCheck, checkedFolder);
        Assert.NotEqual(plainFolder, checkedFolder);
    }
}
