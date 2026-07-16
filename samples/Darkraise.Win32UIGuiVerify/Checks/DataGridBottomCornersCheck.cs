namespace Darkraise.Win32UIGuiVerify.Checks;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;

/// <summary>
/// The DataGrid's bottom outline is a rounded clip, not a square one (8.5a, live).
///
/// The proof is a contrast along the bottom edge row: at mid-width the outline border is solidly
/// present, while at the same row's extreme corners the background shows through. That rules out the
/// degenerate explanation ("the corner is background because the grid drew no outline at all").
/// </summary>
internal sealed class DataGridBottomCornersCheck : IGuiCheck
{
    public string Name => "datagrid-bottom-corners";

    private const int Tolerance = 8;

    public void Run(GuiCheckContext ctx)
    {
        ThemeManager.SetTheme(AppTheme.Dark);
        ctx.PumpFor(80);

        var grid = new DataGrid { Width = 420, Height = 160 };
        grid.Columns.Add(DataGridColumn.Text<Row>("Name", r => r.Name, (r, v) => r.Name = v));
        grid.Columns.Add(DataGridColumn.Text<Row>("Role", r => r.Role, (r, v) => r.Role = v));
        grid.ItemsSource = new List<Row>
        {
            new() { Name = "Ada", Role = "Engineer" },
            new() { Name = "Grace", Role = "Admiral" },
            new() { Name = "Alan", Role = "Analyst" },
        };

        var host = new Panel { Padding = new Padding(40), Layout = new StackLayout(Orientation.Vertical, 24) };
        host.Add(grid);
        ctx.Mount(host);
        ctx.PumpFor(400);

        var gr = GuiCheckContext.ControlScreenRect(grid);
        var border = ScreenColor.FromToken(ThemeManager.Current.Border);
        var background = ctx.SamplePixel(gr.Left + 40, gr.Top - 20);
        Verify.Discriminable(background, border, Tolerance, "host background vs DataGrid outline border");

        // The outline IS drawn on the bottom edge at mid-width.
        var bottomMid = ctx.SamplePixel((gr.Left + gr.Right) / 2, gr.Bottom - 1);
        Verify.ColorNear(bottomMid, border, Tolerance, "DataGrid bottom edge at mid-width should be the outline border");

        // ...but its extreme corners are clipped away by the rounding.
        foreach (
            var (name, x, y) in new (string, int, int)[]
            {
                ("bottom-left", gr.Left, gr.Bottom - 1),
                ("bottom-right", gr.Right - 1, gr.Bottom - 1),
            }
        )
        {
            var corner = ctx.SamplePixel(x, y);
            Verify.Nearer(
                corner,
                background,
                border,
                $"DataGrid {name} corner should be clipped by the rounded outline, not the border"
            );
            Verify.ColorNear(corner, background, Tolerance, $"DataGrid {name} corner should show the host background");
        }
    }

    private sealed class Row
    {
        public string Name { get; set; } = "";
        public string Role { get; set; } = "";
    }
}
