using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Scenes;

internal static class ListScrollScene
{
    private const int Rows = 2000;
    private const int ScrollStep = 120;

    internal static BuiltScene Build()
    {
        var list = new Panel { Layout = new StackLayout(Orientation.Vertical, 0) };
        for (int i = 0; i < Rows; i++)
        {
            var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, 8), Height = 32 };
            row.Add(new Icon { Kind = IconKind.File });
            row.Add(new Label { Text = string.Create(CultureInfo.InvariantCulture, $"Row {i}") });
            row.Add(new Label { Text = string.Create(CultureInfo.InvariantCulture, $"Detail {i}") });
            list.Add(row);
        }

        var viewer = new ScrollViewer();
        viewer.Add(list);

        return new BuiltScene(
            viewer,
            _ =>
            {
                int next = viewer.ScrollY + ScrollStep;
                viewer.ScrollTo(next > viewer.MaxScrollY ? 0 : next);
            }
        );
    }
}
