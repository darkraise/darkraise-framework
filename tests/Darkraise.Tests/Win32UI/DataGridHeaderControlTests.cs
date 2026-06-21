namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using Xunit;

[Collection("ThemeManager")]
public class DataGridHeaderControlTests
{
    public DataGridHeaderControlTests() => ThemeManager.Initialize();

    [Fact]
    public void WithHeaderControl_SetsContent_AndReturnsSelf()
    {
        var col = new DataGridColumn();
        var box = new CheckBox();
        var same = col.WithHeaderControl(box);
        Assert.Same(col, same);
        Assert.Same(box, col.HeaderContent);
    }
}
