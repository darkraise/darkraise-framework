using System.Globalization;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;

namespace Darkraise.Win32UI.Scenes;

internal static class CardsScene
{
    private const int Cards = 50;
    private const int Rows = 9;
    private const int ChangingCard = 25;
    private const string LongValue = "Value 25.1 with a much longer text that forces a new layout.";

    private static readonly IconKind[] RowIcons =
    [
        IconKind.User,
        IconKind.Mail,
        IconKind.Phone,
        IconKind.Calendar,
        IconKind.Clock,
        IconKind.Star,
        IconKind.Heart,
        IconKind.Tag,
        IconKind.Flag,
    ];

    internal static BuiltScene Build()
    {
        var panel = new WrapPanel { HSpacing = 12, VSpacing = 12 };
        Label? changing = null;
        for (int n = 1; n <= Cards; n++)
        {
            var card = new Card { Header = string.Create(CultureInfo.InvariantCulture, $"Card {n}"), Width = 296 };
            for (int r = 1; r <= Rows; r++)
            {
                var value = new Label { Text = string.Create(CultureInfo.InvariantCulture, $"Value {n}.{r}") };
                if (n == ChangingCard && r == 1)
                    changing = value;

                var row = new Panel { Layout = new StackLayout(Orientation.Horizontal, 8) };
                row.Add(new Icon { Kind = RowIcons[r - 1] });
                row.Add(new Label { Text = string.Create(CultureInfo.InvariantCulture, $"Field {r}") });
                row.Add(value);
                card.Add(row);
            }

            panel.Add(card);
        }

        var viewer = new ScrollViewer();
        viewer.Add(panel);

        var label = changing!;
        string original = label.Text;
        return new BuiltScene(viewer, index => label.Text = index % 2 == 0 ? LongValue : original);
    }
}
