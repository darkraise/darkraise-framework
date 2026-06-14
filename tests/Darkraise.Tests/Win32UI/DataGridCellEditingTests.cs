namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

[Collection("ThemeManager")]
public class DataGridCellEditingTests
{
    public DataGridCellEditingTests() => ThemeManager.Initialize();

    private sealed class Person
    {
        public string Name { get; set; } = "";
        public double Age { get; set; }
    }

    [Fact]
    public void Column_IsEditable_OnlyWithKindAndSetter()
    {
        var readOnly = new DataGridColumn { Header = "Name", ValueGetter = o => ((Person)o!).Name };
        Assert.False(readOnly.Editable);

        var noSetter = new DataGridColumn
        {
            Header = "Name",
            Editor = EditorKind.Text,
            ValueGetter = o => ((Person)o!).Name,
        };
        Assert.False(noSetter.Editable);

        var editable = new DataGridColumn
        {
            Header = "Name",
            Editor = EditorKind.Text,
            ValueGetter = o => ((Person)o!).Name,
            GetEditValue = o => ((Person)o!).Name,
            SetValue = (o, v) => ((Person)o!).Name = (string)v!,
        };
        Assert.True(editable.Editable);

        editable.TemplateFactory = _ => new Label();
        Assert.False(editable.Editable); // template columns are never editable
    }
}
