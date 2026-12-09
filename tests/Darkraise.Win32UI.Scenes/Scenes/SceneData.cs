using System.Globalization;
using System.Text;

namespace Darkraise.Win32UI.Scenes;

internal sealed record GridRow(int Id, string Name, string City, int Quantity, double Price, string Status);

internal static class SceneData
{
    private const int Seed = 20261209;
    private const int SourceLength = 10_485_760;
    private const int RowCount = 100_000;

    private static readonly string[] Names =
    [
        "Alder",
        "Birch",
        "Cedar",
        "Dahlia",
        "Elm",
        "Fern",
        "Ginkgo",
        "Hazel",
        "Iris",
        "Juniper",
        "Kale",
        "Larch",
        "Maple",
        "Nettle",
        "Oak",
        "Pine",
        "Quince",
        "Rowan",
        "Sage",
        "Thyme",
        "Ulmus",
        "Violet",
        "Willow",
        "Xylia",
        "Yarrow",
        "Zinnia",
        "Aster",
        "Basil",
        "Clover",
        "Daisy",
        "Erica",
        "Flax",
    ];

    private static readonly string[] Cities =
    [
        "Amsterdam",
        "Berlin",
        "Cairo",
        "Dublin",
        "Edinburgh",
        "Florence",
        "Geneva",
        "Hanoi",
        "Istanbul",
        "Jakarta",
        "Kyoto",
        "Lisbon",
        "Madrid",
        "Nairobi",
        "Oslo",
        "Prague",
        "Quito",
        "Riga",
        "Seoul",
        "Tallinn",
        "Utrecht",
        "Vienna",
        "Warsaw",
        "Xiamen",
        "Yerevan",
        "Zagreb",
        "Athens",
        "Bergen",
        "Cork",
        "Delft",
        "Essen",
        "Faro",
    ];

    private static readonly string[] Statuses = ["Open", "Pending", "Shipped", "Closed"];

    internal static string Source()
    {
        var random = new Random(Seed);
        var text = new StringBuilder(SourceLength);
        var culture = CultureInfo.InvariantCulture;
        while (text.Length < SourceLength)
        {
            int id = random.Next(100_000);
            int number = random.Next(1_000_000);
            switch (random.Next(8))
            {
                case 0:
                    text.Append(culture, $"var value{id} = {number};");
                    break;
                case 1:
                    text.Append(culture, $"int count{id} = total{id} + {number};");
                    break;
                case 2:
                    text.Append(culture, $"if (value{id} > {number}) return;");
                    break;
                case 3:
                    text.Append(culture, $"string name{id} = \"item {number}\";");
                    break;
                case 4:
                    text.Append(culture, $"Process(item{id}, {number});");
                    break;
                case 5:
                    text.Append(culture, $"// note {number} for value{id}");
                    break;
                case 6:
                    text.Append(culture, $"total{id} += items[{number}].Count;");
                    break;
                default:
                    text.Append(culture, $"for (int i{id} = 0; i{id} < {number}; i{id}++) Step();");
                    break;
            }

            text.Append('\n');
        }

        // The line count is the number of '\n' plus one, so the text never ends on a line break.
        text.Length = SourceLength;
        if (text[SourceLength - 1] == '\n')
            text[SourceLength - 1] = ' ';
        return text.ToString();
    }

    internal static List<GridRow> Rows()
    {
        var random = new Random(Seed);
        var rows = new List<GridRow>(RowCount);
        for (int id = 1; id <= RowCount; id++)
        {
            rows.Add(
                new GridRow(
                    id,
                    Names[random.Next(Names.Length)],
                    Cities[random.Next(Cities.Length)],
                    random.Next(1000),
                    Math.Round(random.NextDouble() * 1000, 2),
                    Statuses[random.Next(Statuses.Length)]
                )
            );
        }

        return rows;
    }
}
