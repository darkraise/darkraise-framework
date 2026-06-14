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

    [Fact]
    public void TextFactory_WiresGetterSetterAndKind()
    {
        var p = new Person { Name = "Ada" };
        var col = DataGridColumn.Text<Person>("Name", x => x.Name, (x, v) => x.Name = v);

        Assert.Equal("Name", col.Header);
        Assert.Equal(EditorKind.Text, col.Editor);
        Assert.True(col.Editable);
        Assert.Equal("Ada", col.ValueGetter!(p));
        Assert.Equal("Ada", col.GetEditValue!(p));

        col.SetValue!(p, "Grace");
        Assert.Equal("Grace", p.Name);
    }

    [Fact]
    public void CellEditEventArgs_CarriesValuesAndVeto()
    {
        var p = new Person { Name = "Ada" };
        var args = new DataGridCellEditEventArgs(2, 0, new DataGridColumn { Header = "Name" }, p, "Ada", "Grace");

        Assert.Equal(2, args.RowIndex);
        Assert.Equal(0, args.ColumnIndex);
        Assert.Same(p, args.Item);
        Assert.Equal("Ada", args.OldValue);
        Assert.Equal("Grace", args.NewValue);
        Assert.False(args.Cancel);

        args.Cancel = true;
        Assert.True(args.Cancel);
    }
}
