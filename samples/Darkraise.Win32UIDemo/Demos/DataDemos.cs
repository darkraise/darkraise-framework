namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class DataDemos
{
    private sealed record GridUser(string Name, string Email, string Role, string Status, string Joined);

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry("DataGrid", IconKind.Table, () => Page("DataGrid", "Sortable tabular data with selection.", BuildDataGrid()));
        yield return new Entry("TreeView", IconKind.ListTree, () => Page("TreeView", "Hierarchical, expandable node tree.", BuildTreeView()));
        yield return new Entry("JsonTreeView", IconKind.Braces, () => Page("JsonTreeView", "Monospace JSON document viewer.", BuildJsonTreeView()));
        yield return new Entry("Chart", IconKind.BarChart3, () => Page("Chart", "Line, Area, and Bar plots.", BuildChart()));
    }

    private static List<GridUser> SampleUsers() =>
        [
            new("Ada Lovelace", "ada@darkraise.dev", "Admin", "Active", "2021-03-14"),
            new("Alan Turing", "alan@darkraise.dev", "Owner", "Active", "2019-06-23"),
            new("Grace Hopper", "grace@darkraise.dev", "Editor", "Invited", "2022-11-02"),
            new("Linus Torvalds", "linus@darkraise.dev", "Viewer", "Suspended", "2020-08-19"),
            new("Margaret Hamilton", "maggie@darkraise.dev", "Editor", "Active", "2018-01-30"),
            new("Dennis Ritchie", "dennis@darkraise.dev", "Admin", "Active", "2017-09-09"),
            new("Barbara Liskov", "barbara@darkraise.dev", "Owner", "Invited", "2023-04-12"),
            new("Edsger Dijkstra", "edsger@darkraise.dev", "Viewer", "Active", "2016-05-27"),
        ];

    private static DataGrid NamesRolesGrid(int width, int height, bool sortable = true, bool enabled = true)
    {
        var dg = new DataGrid
        {
            Width = width,
            Height = height,
            IsSortable = sortable,
            Enabled = enabled,
        };
        dg.Columns.Add(new DataGridColumn { Header = "Name", Flex = 2, ValueGetter = o => ((GridUser)o).Name });
        dg.Columns.Add(new DataGridColumn { Header = "Role", Flex = 1, ValueGetter = o => ((GridUser)o).Role });
        dg.ItemsSource = SampleUsers();
        return dg;
    }

    private static Control BuildDataGrid()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var full = new DataGrid { Width = 560, Height = 220 };
        full.Columns.Add(new DataGridColumn { Header = "Name", Width = 170, ValueGetter = o => ((GridUser)o).Name });
        full.Columns.Add(new DataGridColumn { Header = "Email", Flex = 1, ValueGetter = o => ((GridUser)o).Email });
        full.Columns.Add(new DataGridColumn { Header = "Role", Width = 90, ValueGetter = o => ((GridUser)o).Role });
        full.Columns.Add(new DataGridColumn { Header = "Status", Width = 100, ValueGetter = o => ((GridUser)o).Status });
        full.ItemsSource = SampleUsers();
        stack.Add(Section("Columns (fixed + flex widths)", full));

        var preselected = NamesRolesGrid(360, 180);
        preselected.SelectedIndex = 1;
        stack.Add(Section("Selection (SelectedIndex = 1)", preselected));

        var compact = NamesRolesGrid(360, 160);
        compact.RowHeight = 28;
        compact.HeaderHeight = 28;
        var roomy = NamesRolesGrid(360, 220);
        roomy.RowHeight = 48;
        roomy.HeaderHeight = 44;
        stack.Add(Section("Row metrics (compact 28px vs roomy 48px)", WrapRow(compact, roomy)));

        stack.Add(
            Section(
                "Sorting on vs off",
                WrapRow(NamesRolesGrid(280, 160, sortable: true), NamesRolesGrid(280, 160, sortable: false))
            )
        );

        stack.Add(Section("Disabled (Enabled = false)", NamesRolesGrid(360, 160, enabled: false)));

        var card = new Card { Width = 580 };
        card.Add(new Label { Text = "Team members", FontSizeKind = FontSize.Lg, FontWeight = 600 });
        card.Add(new Label { Text = "Click a header to sort, click a row to select.", TextColor = ThemeColor.Muted });
        var inCard = new DataGrid { Height = 200 };
        inCard.Columns.Add(new DataGridColumn { Header = "Name", Flex = 2, ValueGetter = o => ((GridUser)o).Name });
        inCard.Columns.Add(new DataGridColumn { Header = "Role", Flex = 1, ValueGetter = o => ((GridUser)o).Role });
        inCard.Columns.Add(new DataGridColumn { Header = "Joined", Flex = 1, Sortable = false, ValueGetter = o => ((GridUser)o).Joined });
        inCard.ItemsSource = SampleUsers();
        card.Add(inCard);
        stack.Add(Section("In context (inside a Card)", card));

        return stack;
    }

    private static TreeNode Node(string text, bool expanded = false, params TreeNode[] children)
    {
        var node = new TreeNode { Text = text, IsExpanded = expanded };
        foreach (var child in children)
            node.Children.Add(child);
        return node;
    }

    private static Control BuildTreeView()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var collapsed = new TreeView { Width = 300, Height = 200 };
        collapsed.Nodes.Add(Node("Documents", false, Node("Resume.pdf"), Node("Notes.txt")));
        collapsed.Nodes.Add(Node("Pictures", false, Node("Vacation"), Node("Family")));
        collapsed.Nodes.Add(Node("Music"));
        stack.Add(Section("Collapsed roots", collapsed));

        var expanded = new TreeView { Width = 320, Height = 280 };
        expanded.Nodes.Add(
            Node(
                "src",
                true,
                Node("Controls", true, Node("DataGrid.cs"), Node("TreeView.cs"), Node("Chart.cs")),
                Node("Layout", false, Node("StackLayout.cs"), Node("GridLayout.cs"))
            )
        );
        expanded.Nodes.Add(Node("tests", false, Node("DataGridTests.cs")));
        stack.Add(Section("Expanded with nested children", expanded));

        var preselected = new TreeView { Width = 300, Height = 220 };
        var settings = Node("Settings", true, Node("General"), Node("Appearance"), Node("Privacy"));
        preselected.Nodes.Add(settings);
        preselected.Nodes.Add(Node("Account", false, Node("Profile"), Node("Billing")));
        preselected.RefreshNodes();
        preselected.SelectedNode = settings.Children[1];
        stack.Add(Section("Pre-selected node (Appearance)", preselected));

        var spaced = new TreeView
        {
            Width = 300,
            Height = 240,
            IndentSize = 32,
            NodeHeight = 40,
        };
        spaced.Nodes.Add(Node("Workspace", true, Node("Project Alpha", true, Node("README.md"), Node("Tasks")), Node("Project Beta")));
        stack.Add(Section("Custom IndentSize (32) and NodeHeight (40)", spaced));

        var disabled = new TreeView { Width = 280, Height = 160, Enabled = false };
        disabled.Nodes.Add(Node("Archived", true, Node("2023"), Node("2024")));
        stack.Add(Section("Disabled (Enabled = false)", disabled));

        var card = new Card { Width = 360 };
        card.Add(new Label { Text = "Explorer", FontSizeKind = FontSize.Lg, FontWeight = 600 });
        var inCard = new TreeView { Height = 240 };
        inCard.Nodes.Add(
            Node(
                "Repository",
                true,
                Node("Branches", true, Node("main"), Node("feat/win32ui-framework")),
                Node("Tags", false, Node("v1.0.0"), Node("v1.1.0"))
            )
        );
        card.Add(inCard);
        stack.Add(Section("In context (inside a Card)", card));

        return stack;
    }

    private static Control BuildJsonTreeView()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var simple = new JsonTreeView
        {
            Width = 480,
            Height = 110,
            Json = "{\n  \"name\": \"Darkraise\",\n  \"version\": \"1.0.0\"\n}",
        };
        stack.Add(Section("Flat object", simple));

        var nested = new JsonTreeView
        {
            Width = 520,
            Height = 360,
            Json = """
            {
              "id": 42,
              "active": true,
              "theme": {
                "mode": "dark",
                "accent": "blue",
                "radius": 8
              },
              "tags": ["ui", "win32", "direct2d"],
              "members": [
                { "name": "Ada", "role": "Admin", "online": true },
                { "name": "Alan", "role": "Owner", "online": false }
              ],
              "metadata": null
            }
            """,
        };
        stack.Add(Section("Nested object with arrays", nested));

        var empty = new JsonTreeView { Width = 320, Height = 90, Json = "{}" };
        stack.Add(Section("Empty document", empty));

        return stack;
    }

    private static Chart MakeChart(Chart.ChartKind kind, double[] series, int width = 360, int height = 160)
    {
        return new Chart
        {
            Kind = kind,
            Series = series,
            Width = width,
            Height = height,
        };
    }

    private static Control BuildChart()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        double[] trend = [12, 18, 14, 22, 28, 24, 32, 38, 30, 42, 48, 44];
        double[] revenue = [40, 35, 50, 48, 60, 72, 68, 80, 95, 88, 102, 120];
        double[] usage = [5, 9, 7, 12, 10, 15, 18, 14, 20, 25, 22, 28];

        stack.Add(
            Section(
                "Kinds (Line / Area / Bar)",
                WrapRow(
                    MakeChart(Chart.ChartKind.Line, trend),
                    MakeChart(Chart.ChartKind.Area, trend),
                    MakeChart(Chart.ChartKind.Bar, trend)
                )
            )
        );

        stack.Add(
            Section(
                "Different series",
                WrapRow(MakeChart(Chart.ChartKind.Line, revenue), MakeChart(Chart.ChartKind.Bar, usage))
            )
        );

        stack.Add(
            Section(
                "Sizes (small / wide)",
                WrapRow(
                    MakeChart(Chart.ChartKind.Area, usage, width: 220, height: 120),
                    MakeChart(Chart.ChartKind.Line, trend, width: 560, height: 200)
                )
            )
        );

        var card = new Card { Width = 580 };
        card.Add(new Label { Text = "Monthly revenue", FontSizeKind = FontSize.Lg, FontWeight = 600 });
        card.Add(new Label { Text = "USD thousands, trailing 12 months.", TextColor = ThemeColor.Muted });
        card.Add(MakeChart(Chart.ChartKind.Area, revenue, width: 540, height: 200));
        stack.Add(Section("In context (KPI card)", card));

        return stack;
    }
}
