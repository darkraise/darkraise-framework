namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.Charting;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;
using LPC = Darkraise.Win32UI.Controls.LayoutPrimitives;

internal static class DataDemos
{
    private sealed record GridUser(string Name, string Email, string Role, string Status, string Joined);

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "DataGrid",
            IconKind.Table,
            () => Page("DataGrid", "Sortable tabular data with selection.", BuildDataGrid())
        );
        yield return new Entry(
            "TreeView",
            IconKind.ListTree,
            () => Page("TreeView", "Hierarchical, expandable node tree.", BuildTreeView())
        );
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

    // Inline cell editing writes back to the bound item, so the editable demo needs a mutable model
    // (the read-only GridUser record above cannot be edited in place).
    private sealed class EditableRow
    {
        public string Name { get; set; } = "";
        public double Age { get; set; }
        public bool Active { get; set; }
        public string Role { get; set; } = "Viewer";
        public DateTime Due { get; set; }
    }

    private static readonly string[] RoleOptions = ["Admin", "Editor", "Viewer"];

    private sealed class RichRow
    {
        public string Name { get; set; } = "";
        public string Status { get; set; } = "";
        public double Progress { get; set; } // 0..1
    }

    private static List<RichRow> RichRows() =>
        [
            new()
            {
                Name = "Build pipeline",
                Status = "Active",
                Progress = 0.72,
            },
            new()
            {
                Name = "Nightly backup",
                Status = "Invited",
                Progress = 0.30,
            },
            new()
            {
                Name = "Index rebuild",
                Status = "Suspended",
                Progress = 0.10,
            },
            new()
            {
                Name = "Cache warm-up",
                Status = "Active",
                Progress = 0.95,
            },
        ];

    private static ColorSet StatusColors(ThemeTokens t, string status) =>
        status switch
        {
            "Active" => t.Success,
            "Invited" => t.Info,
            "Suspended" => t.Destructive,
            _ => t.Warning,
        };

    private static DataGrid BuildCustomHeaderGrid()
    {
        var grid = new DataGrid { Width = 560, Height = 220 };
        bool allChecked = false;
        bool activeOnly = false;

        // Column 0: a select-all checkbox header (non-sortable; click toggles, Handled = no sort).
        var check = new DataGridColumn
        {
            Header = "",
            Width = 44,
            Sortable = false,
            ValueGetter = _ => "",
        };
        check.WithCustomHeader(
            paint: c =>
            {
                const int s = 16;
                int bx = c.Bounds.X + (c.Bounds.Width - s) / 2;
                int by = c.Bounds.Y + (c.Bounds.Height - s) / 2;
                if (allChecked)
                {
                    c.Context.FillRoundedRect(bx, by, s, s, 4, c.Tokens.Primary.Base);
                    c.Context.DrawLine(bx + 4, by + 8.5f, bx + 7, by + 11.5f, c.Tokens.Primary.Foreground, 1.6f);
                    c.Context.DrawLine(bx + 7, by + 11.5f, bx + 12, by + 5, c.Tokens.Primary.Foreground, 1.6f);
                }
                else
                {
                    c.Context.DrawRoundedRect(bx + 0.5f, by + 0.5f, s - 1, s - 1, 4, c.Tokens.BorderHover, 1.5f);
                }
            },
            onClick: c =>
            {
                allChecked = !allChecked;
                c.Handled = true; // toggle only — don't sort
            }
        );
        grid.Columns.Add(check);

        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 2,
                ValueGetter = o => ((GridUser)o).Name,
            }
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Email",
                Flex = 2,
                ValueGetter = o => ((GridUser)o).Email,
            }
        );

        // A button-style header pill that highlights on hover (via MousePosition) and toggles on click.
        var status = new DataGridColumn
        {
            Header = "Status",
            Flex = 1,
            ValueGetter = o => ((GridUser)o).Status,
        };
        status.WithCustomHeader(
            paint: c =>
            {
                const int h = 22;
                int w = System.Math.Min(96, c.Bounds.Width - c.Padding * 2);
                int bx = c.Bounds.X + c.Padding;
                int by = c.Bounds.Y + (c.Bounds.Height - h) / 2;
                bool hot = c.MousePosition is not null;
                var bg =
                    activeOnly ? c.Tokens.Primary.Base
                    : hot ? c.Tokens.Surface3
                    : c.Tokens.Surface2;
                var fg = activeOnly ? c.Tokens.Primary.Foreground : c.Tokens.Foreground;
                c.Context.FillRoundedRect(bx, by, w, h, 6, bg);
                c.Renderer.DrawText(
                    c.Context,
                    "Active only",
                    fg,
                    bx,
                    by,
                    w,
                    h,
                    c.Tokens.FontSizeSm,
                    c.Tokens.FontWeightMedium,
                    hAlign: 1,
                    vAlign: 1
                );
            },
            onClick: c =>
            {
                activeOnly = !activeOnly;
                c.Handled = true;
            }
        );
        grid.Columns.Add(status);

        grid.ItemsSource = SampleUsers();
        return grid;
    }

    private static DataGrid BuildRichCellGrid()
    {
        var rows = RichRows();
        var grid = new DataGrid { Width = 580, Height = 200 };

        grid.Columns.Add(
            DataGridColumn.Custom<RichRow>(
                "Task",
                text: r => r.Name,
                paint: c =>
                {
                    var r = (RichRow)c.RowItem;
                    c.Renderer.DrawText(
                        c.Context,
                        r.Name,
                        c.Tokens.Foreground,
                        c.Bounds.X + c.Padding,
                        c.Bounds.Y,
                        c.Bounds.Width - c.Padding * 2,
                        c.Bounds.Height,
                        c.Tokens.FontSizeMd,
                        c.Tokens.FontWeightNormal,
                        hAlign: 0,
                        vAlign: 1
                    );
                },
                flex: 2
            )
        );

        grid.Columns.Add(
            DataGridColumn.Custom<RichRow>(
                "Status",
                text: r => r.Status,
                width: 120,
                paint: c =>
                {
                    var r = (RichRow)c.RowItem;
                    var set = StatusColors(c.Tokens, r.Status);
                    int h = 22;
                    int y = c.Bounds.Y + (c.Bounds.Height - h) / 2;
                    int w = c.Bounds.Width - c.Padding * 2;
                    c.Context.FillRoundedRect(c.Bounds.X + c.Padding, y, w, h, 11, set.Base);
                    c.Renderer.DrawText(
                        c.Context,
                        r.Status,
                        set.Foreground,
                        c.Bounds.X + c.Padding,
                        y,
                        w,
                        h,
                        c.Tokens.FontSizeSm,
                        c.Tokens.FontWeightMedium,
                        hAlign: 1,
                        vAlign: 1
                    );
                }
            )
        );

        grid.Columns.Add(
            DataGridColumn.Custom<RichRow>(
                "Progress",
                width: 160,
                paint: c =>
                {
                    var r = (RichRow)c.RowItem;
                    int h = 8;
                    int y = c.Bounds.Y + (c.Bounds.Height - h) / 2;
                    int w = c.Bounds.Width - c.Padding * 2;
                    c.Context.FillRoundedRect(c.Bounds.X + c.Padding, y, w, h, 4, c.Tokens.Surface2);
                    int fill = (int)(w * System.Math.Clamp(r.Progress, 0, 1));
                    if (fill > 0)
                        c.Context.FillRoundedRect(c.Bounds.X + c.Padding, y, fill, h, 4, c.Tokens.Primary.Base);
                }
            )
        );

        grid.Columns.Add(
            DataGridColumn.Custom<RichRow>(
                "",
                width: 90,
                sortable: false,
                paint: c =>
                {
                    int w = 64,
                        h = 24;
                    int x = c.Bounds.X + (c.Bounds.Width - w) / 2;
                    int y = c.Bounds.Y + (c.Bounds.Height - h) / 2;
                    bool hot =
                        c.MousePosition is { } m
                        && m.X >= x - c.Bounds.X
                        && m.X <= x - c.Bounds.X + w
                        && m.Y >= y - c.Bounds.Y
                        && m.Y <= y - c.Bounds.Y + h;
                    var bg = hot ? c.Tokens.Destructive.Base : c.Tokens.Surface2;
                    var fg = hot ? c.Tokens.Destructive.Foreground : c.Tokens.Foreground;
                    c.Context.FillRoundedRect(x, y, w, h, 6, bg);
                    c.Renderer.DrawText(
                        c.Context,
                        "Remove",
                        fg,
                        x,
                        y,
                        w,
                        h,
                        c.Tokens.FontSizeSm,
                        c.Tokens.FontWeightMedium,
                        hAlign: 1,
                        vAlign: 1
                    );
                },
                onClick: c =>
                {
                    if (c.RowItem is RichRow r)
                    {
                        rows.Remove(r);
                        c.Grid.ItemsSource = new List<object>(rows); // new ref forces a re-render
                        c.Handled = true; // don't also select the row
                    }
                }
            )
        );

        grid.ItemsSource = new List<object>(rows);
        return grid;
    }

    private static List<EditableRow> EditableRows() =>
        [
            new()
            {
                Name = "Ada Lovelace",
                Age = 36,
                Active = true,
                Role = "Admin",
                Due = new DateTime(2026, 7, 1),
            },
            new()
            {
                Name = "Alan Turing",
                Age = 41,
                Active = true,
                Role = "Editor",
                Due = new DateTime(2026, 8, 15),
            },
            new()
            {
                Name = "Grace Hopper",
                Age = 45,
                Active = false,
                Role = "Viewer",
                Due = new DateTime(2026, 6, 30),
            },
        ];

    // Builds a grid wired with all five typed editor columns over a fresh, mutable row set.
    private static DataGrid EditableGrid(int width = 580, int height = 200)
    {
        var grid = new DataGrid { Width = width, Height = height };
        grid.Columns.Add(DataGridColumn.Text<EditableRow>("Name", r => r.Name, (r, v) => r.Name = v, flex: 2));
        grid.Columns.Add(
            DataGridColumn.Number<EditableRow>("Age", r => r.Age, (r, v) => r.Age = v, decimals: 0, min: 0, max: 120)
        );
        grid.Columns.Add(DataGridColumn.Checkbox<EditableRow>("Active", r => r.Active, (r, v) => r.Active = v));
        grid.Columns.Add(DataGridColumn.Combo<EditableRow, string>("Role", r => r.Role, (r, v) => r.Role = v, RoleOptions));
        grid.Columns.Add(DataGridColumn.Date<EditableRow>("Due", r => r.Due, (r, v) => r.Due = v));
        grid.ItemsSource = EditableRows();
        return grid;
    }

    private static DataGrid NamesRolesGrid(int width, int height, bool sortable = true, bool enabled = true)
    {
        var dg = new DataGrid
        {
            Width = width,
            Height = height,
            IsSortable = sortable,
            Enabled = enabled,
        };
        dg.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 2,
                ValueGetter = o => ((GridUser)o).Name,
            }
        );
        dg.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((GridUser)o).Role,
            }
        );
        dg.ItemsSource = SampleUsers();
        return dg;
    }

    private static Control Labeled(string label, Control content)
    {
        var s = new LPC.Stack { Gap = LPC.StackGap.Sm };
        s.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        s.Add(content);
        return s;
    }

    private static Control BuildDataGrid()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };

        var full = new DataGrid { Width = 560, Height = 220 };
        full.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Width = 170,
                ValueGetter = o => ((GridUser)o).Name,
            }
        );
        full.Columns.Add(
            new DataGridColumn
            {
                Header = "Email",
                Flex = 1,
                ValueGetter = o => ((GridUser)o).Email,
            }
        );
        full.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Width = 90,
                ValueGetter = o => ((GridUser)o).Role,
            }
        );
        full.Columns.Add(
            new DataGridColumn
            {
                Header = "Status",
                Width = 100,
                ValueGetter = o => ((GridUser)o).Status,
            }
        );
        full.ItemsSource = SampleUsers();
        stack.Add(
            Section(
                "Columns (fixed + flex widths)",
                """
                var grid = new DataGrid { Width = 560, Height = 220 };
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Name",
                    Width = 170,
                    ValueGetter = o => ((GridUser)o).Name,
                });
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Email",
                    Flex = 1,
                    ValueGetter = o => ((GridUser)o).Email,
                });
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Role",
                    Width = 90,
                    ValueGetter = o => ((GridUser)o).Role,
                });
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Status",
                    Width = 100,
                    ValueGetter = o => ((GridUser)o).Status,
                });
                grid.ItemsSource = SampleUsers();
                """,
                full
            )
        );

        var preselected = NamesRolesGrid(360, 180);
        preselected.SelectedIndex = 1;
        stack.Add(
            Section(
                "Selection (SelectedIndex = 1)",
                """
                var grid = new DataGrid { Width = 360, Height = 180 };
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Name",
                    Flex = 2,
                    ValueGetter = o => ((GridUser)o).Name,
                });
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Role",
                    Flex = 1,
                    ValueGetter = o => ((GridUser)o).Role,
                });
                grid.ItemsSource = SampleUsers();
                grid.SelectedIndex = 1;
                """,
                preselected
            )
        );

        var multiRows = NamesRolesGrid(280, 220);
        multiRows.SelectionMode = DataGridSelectionMode.Multiple;
        multiRows.SelectRows(1, 2, 4);

        var cellSel = NamesRolesGrid(280, 220);
        cellSel.SelectionUnit = DataGridSelectionUnit.Cell;
        cellSel.FocusCell(2, 0); // selects + focuses, showing the cell-shaped highlight outline

        var colSel = NamesRolesGrid(280, 220);
        colSel.SelectionUnit = DataGridSelectionUnit.Column;
        colSel.FocusCell(0, 1); // column-shaped highlight outline

        stack.Add(
            Section(
                "Selection mode & unit",
                """
                // Multiple = Ctrl/Shift+click; SelectionUnit changes what a click selects:
                grid.SelectionMode = DataGridSelectionMode.Multiple;
                grid.SelectionUnit = DataGridSelectionUnit.Cell; // or .Column / .Row
                grid.SelectRows(1, 2, 4);                        // programmatic selection
                """,
                WrapRow(Labeled("Multiple rows", multiRows), Labeled("Cell", cellSel), Labeled("Column", colSel))
            )
        );

        var striped = NamesRolesGrid(280, 200); // AlternativeMode defaults to true
        var flat = NamesRolesGrid(280, 200);
        flat.AlternativeMode = false;
        stack.Add(
            Section(
                "Alternating rows (AlternativeMode)",
                """
                new DataGrid { AlternativeMode = true }   // striped (default)
                new DataGrid { AlternativeMode = false }  // flat, no zebra stripe
                """,
                WrapRow(Labeled("On (default)", striped), Labeled("Off", flat))
            )
        );

        var ctxGrid = NamesRolesGrid(560, 220);
        ctxGrid.CellContextMenu = ctx =>
        {
            var menu = new ContextMenu();
            menu.Items.Add(
                new MenuItem { Text = $"Copy \"{ctx.CellValue}\"", Command = new Darkraise.Mvvm.RelayCommand(() => { }) }
            );
            menu.Items.Add(
                new MenuItem
                {
                    Text = $"Edit {(ctx.RowItem as GridUser)?.Name}",
                    Command = new Darkraise.Mvvm.RelayCommand(() => { }),
                }
            );
            menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(new MenuItem { Text = $"Column: {ctx.Column?.Header}", IsEnabled = false });
            menu.Items.Add(new MenuItem { Text = $"Row {ctx.RowIndex + 1} of {ctx.Items.Count}", IsEnabled = false });
            return menu;
        };
        stack.Add(
            Section(
                "Cell context menu (right-click a cell)",
                """
                grid.CellContextMenu = ctx =>
                {
                    // ctx carries the cell, row, column AND the entire grid data:
                    var menu = new ContextMenu();
                    menu.Items.Add(new MenuItem { Text = $"Copy \"{ctx.CellValue}\"", Command = ... });
                    menu.Items.Add(new MenuItem { Text = $"Edit {(ctx.RowItem as GridUser)?.Name}", Command = ... });
                    menu.Items.Add(new MenuItem { Text = $"Column: {ctx.Column?.Header}", IsEnabled = false });
                    menu.Items.Add(new MenuItem { Text = $"Row {ctx.RowIndex + 1} of {ctx.Items.Count}", IsEnabled = false });
                    return menu; // shown at the cursor
                };
                """,
                ctxGrid
            )
        );

        var compact = NamesRolesGrid(360, 160);
        compact.RowHeight = 28;
        compact.HeaderHeight = 28;
        var roomy = NamesRolesGrid(360, 220);
        roomy.RowHeight = 48;
        roomy.HeaderHeight = 44;
        stack.Add(
            Section(
                "Row metrics (compact 28px vs roomy 48px)",
                """
                var compact = NamesRolesGrid(360, 160);
                compact.RowHeight = 28;
                compact.HeaderHeight = 28;

                var roomy = NamesRolesGrid(360, 220);
                roomy.RowHeight = 48;
                roomy.HeaderHeight = 44;
                """,
                WrapRow(compact, roomy)
            )
        );

        stack.Add(
            Section(
                "Sorting on vs off",
                """
                new DataGrid { IsSortable = true }
                new DataGrid { IsSortable = false }
                """,
                WrapRow(NamesRolesGrid(280, 160, sortable: true), NamesRolesGrid(280, 160, sortable: false))
            )
        );

        stack.Add(
            Section(
                "Disabled (Enabled = false)",
                """
                new DataGrid { Width = 360, Height = 160, Enabled = false }
                """,
                NamesRolesGrid(360, 160, enabled: false)
            )
        );

        var card = new Card { Width = 580 };
        card.Add(
            new Label
            {
                Text = "Team members",
                FontSizeKind = FontSize.Lg,
                FontWeight = 600,
            }
        );
        card.Add(new Label { Text = "Click a header to sort, click a row to select.", TextColor = ThemeColor.Muted });
        var inCard = new DataGrid { Height = 200 };
        inCard.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 2,
                ValueGetter = o => ((GridUser)o).Name,
            }
        );
        inCard.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((GridUser)o).Role,
            }
        );
        inCard.Columns.Add(
            new DataGridColumn
            {
                Header = "Joined",
                Flex = 1,
                Sortable = false,
                ValueGetter = o => ((GridUser)o).Joined,
            }
        );
        inCard.ItemsSource = SampleUsers();
        card.Add(inCard);
        stack.Add(
            Section(
                "In context (inside a Card)",
                """
                var card = new Card { Width = 580 };
                card.Add(new Label
                {
                    Text = "Team members",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 600,
                });
                card.Add(new Label
                {
                    Text = "Click a header to sort, click a row to select.",
                    TextColor = ThemeColor.Muted,
                });

                var grid = new DataGrid { Height = 200 };
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Name",
                    Flex = 2,
                    ValueGetter = o => ((GridUser)o).Name,
                });
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Role",
                    Flex = 1,
                    ValueGetter = o => ((GridUser)o).Role,
                });
                grid.Columns.Add(new DataGridColumn
                {
                    Header = "Joined",
                    Flex = 1,
                    Sortable = false,
                    ValueGetter = o => ((GridUser)o).Joined,
                });
                grid.ItemsSource = SampleUsers();
                card.Add(grid);
                """,
                card
            )
        );

        var editable = EditableGrid();

        var editArea = new LPC.Stack { Gap = LPC.StackGap.Sm };
        editArea.Add(
            new Label
            {
                Text =
                    "Double-click, F2, or Enter to edit. Text/number cells open a real text field — double-click selects a word, right-click for cut/copy/paste. Space toggles a checkbox. Click a dropdown option to commit; Esc cancels.",
                TextColor = ThemeColor.Muted,
            }
        );
        editArea.Add(editable);

        stack.Add(
            Section(
                "Inline cell editing (Text / Number / Checkbox / Combo / Date)",
                """
                var grid = new DataGrid { Width = 580, Height = 200 };
                grid.Columns.Add(DataGridColumn.Text<EditableRow>("Name", r => r.Name, (r, v) => r.Name = v, flex: 2));
                grid.Columns.Add(DataGridColumn.Number<EditableRow>("Age", r => r.Age, (r, v) => r.Age = v, decimals: 0, min: 0, max: 120));
                grid.Columns.Add(DataGridColumn.Checkbox<EditableRow>("Active", r => r.Active, (r, v) => r.Active = v));
                grid.Columns.Add(DataGridColumn.Combo<EditableRow, string>("Role", r => r.Role, (r, v) => r.Role = v, RoleOptions));
                grid.Columns.Add(DataGridColumn.Date<EditableRow>("Due", r => r.Due, (r, v) => r.Due = v));
                grid.ItemsSource = rows;

                // Veto or react to edits:
                grid.CellEditCommitting += (_, e) => { if (e.NewValue is "") e.Cancel = true; };
                grid.CellEdited += (_, e) => Console.WriteLine($"row {e.RowIndex} col {e.ColumnIndex} = {e.NewValue}");
                """,
                editArea
            )
        );

        var locked = EditableGrid();
        locked.IsReadOnly = true;
        var lockedArea = new LPC.Stack { Gap = LPC.StackGap.Sm };
        lockedArea.Add(
            new Label
            {
                Text = "The grid-level IsReadOnly locks every cell. Rows still select and headers still sort.",
                TextColor = ThemeColor.Muted,
            }
        );
        lockedArea.Add(locked);
        stack.Add(
            Section(
                "Read-only grid (IsReadOnly = true)",
                """
                var grid = EditableGrid();   // same five typed editor columns
                grid.IsReadOnly = true;      // no cell can enter edit mode
                """,
                lockedArea
            )
        );

        var perColumn = EditableGrid();
        perColumn.Columns[1].IsReadOnly = true; // Age
        perColumn.Columns[3].IsReadOnly = true; // Role
        var perColumnArea = new LPC.Stack { Gap = LPC.StackGap.Sm };
        perColumnArea.Add(
            new Label
            {
                Text = "Name, Active and Due stay editable; Age and Role are locked per-column.",
                TextColor = ThemeColor.Muted,
            }
        );
        perColumnArea.Add(perColumn);
        stack.Add(
            Section(
                "Per-column read-only (column.IsReadOnly)",
                """
                var grid = EditableGrid();
                grid.Columns[1].IsReadOnly = true; // lock the Age column
                grid.Columns[3].IsReadOnly = true; // lock the Role column
                // Tab navigation and double-click skip the locked columns.
                """,
                perColumnArea
            )
        );

        stack.Add(
            Section(
                "Custom cells (status badge, progress bar, action button)",
                """
                grid.Columns.Add(DataGridColumn.Custom<RichRow>("Status", text: r => r.Status, paint: c =>
                {
                    var r = (RichRow)c.RowItem;
                    var set = StatusColors(c.Tokens, r.Status);
                    c.Context.FillRoundedRect(c.Bounds.X + c.Padding, /* ... */, set.Base);
                    c.Renderer.DrawText(c.Context, r.Status, set.Foreground, /* ... */);
                }));
                grid.Columns.Add(DataGridColumn.Custom<RichRow>("", sortable: false,
                    paint: c => { /* draw a Remove pill, highlight via c.MousePosition */ },
                    onClick: c => { /* mutate rows, reassign ItemsSource, c.Handled = true */ }));
                """,
                BuildRichCellGrid()
            )
        );

        stack.Add(
            Section(
                "Custom headers (select-all checkbox, button)",
                """
                // Any column can host custom header content via WithCustomHeader(paint, onClick).
                var check = new DataGridColumn { Width = 44, Sortable = false };
                check.WithCustomHeader(
                    paint: c => { /* draw a checkbox glyph reflecting allChecked */ },
                    onClick: c => { allChecked = !allChecked; c.Handled = true; }); // Handled = don't sort

                status.WithCustomHeader(
                    paint: c => { /* draw a button pill; highlight via c.MousePosition */ },
                    onClick: c => { activeOnly = !activeOnly; c.Handled = true; });
                """,
                BuildCustomHeaderGrid()
            )
        );

        var toggleable = EditableGrid();
        var readOnlyToggle = new ToggleSwitch { Label = "Read-only", IsOn = false };
        readOnlyToggle.Toggled += on => toggleable.IsReadOnly = on;
        var toggleArea = new LPC.Stack { Gap = LPC.StackGap.Sm };
        toggleArea.Add(readOnlyToggle);
        toggleArea.Add(toggleable);
        stack.Add(
            Section(
                "Toggle read-only at runtime",
                """
                var grid = EditableGrid();
                var toggle = new ToggleSwitch { Label = "Read-only" };
                toggle.Toggled += on => grid.IsReadOnly = on;
                """,
                toggleArea
            )
        );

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
        stack.Add(
            Section(
                "Collapsed roots",
                """
                var tree = new TreeView { Width = 300, Height = 200 };
                tree.Nodes.Add(Node("Documents", false, Node("Resume.pdf"), Node("Notes.txt")));
                tree.Nodes.Add(Node("Pictures", false, Node("Vacation"), Node("Family")));
                tree.Nodes.Add(Node("Music"));
                """,
                collapsed
            )
        );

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
        stack.Add(
            Section(
                "Expanded with nested children",
                """
                var tree = new TreeView { Width = 320, Height = 280 };
                tree.Nodes.Add(
                    Node(
                        "src",
                        true,
                        Node(
                            "Controls",
                            true,
                            Node("DataGrid.cs"),
                            Node("TreeView.cs"),
                            Node("Chart.cs")
                        ),
                        Node("Layout", false, Node("StackLayout.cs"), Node("GridLayout.cs"))
                    )
                );
                tree.Nodes.Add(Node("tests", false, Node("DataGridTests.cs")));
                """,
                expanded
            )
        );

        var preselected = new TreeView { Width = 300, Height = 220 };
        var settings = Node("Settings", true, Node("General"), Node("Appearance"), Node("Privacy"));
        preselected.Nodes.Add(settings);
        preselected.Nodes.Add(Node("Account", false, Node("Profile"), Node("Billing")));
        preselected.RefreshNodes();
        preselected.SelectedNode = settings.Children[1];
        stack.Add(
            Section(
                "Pre-selected node (Appearance)",
                """
                var tree = new TreeView { Width = 300, Height = 220 };
                var settings = Node(
                    "Settings",
                    true,
                    Node("General"),
                    Node("Appearance"),
                    Node("Privacy")
                );
                tree.Nodes.Add(settings);
                tree.Nodes.Add(Node("Account", false, Node("Profile"), Node("Billing")));
                tree.RefreshNodes();
                tree.SelectedNode = settings.Children[1];
                """,
                preselected
            )
        );

        var spaced = new TreeView
        {
            Width = 300,
            Height = 240,
            IndentSize = 32,
            NodeHeight = 40,
        };
        spaced.Nodes.Add(
            Node("Workspace", true, Node("Project Alpha", true, Node("README.md"), Node("Tasks")), Node("Project Beta"))
        );
        stack.Add(
            Section(
                "Custom IndentSize (32) and NodeHeight (40)",
                """
                var tree = new TreeView
                {
                    Width = 300,
                    Height = 240,
                    IndentSize = 32,
                    NodeHeight = 40,
                };
                tree.Nodes.Add(
                    Node(
                        "Workspace",
                        true,
                        Node(
                            "Project Alpha",
                            true,
                            Node("README.md"),
                            Node("Tasks")
                        ),
                        Node("Project Beta")
                    )
                );
                """,
                spaced
            )
        );

        var disabled = new TreeView
        {
            Width = 280,
            Height = 160,
            Enabled = false,
        };
        disabled.Nodes.Add(Node("Archived", true, Node("2023"), Node("2024")));
        stack.Add(
            Section(
                "Disabled (Enabled = false)",
                """
                var tree = new TreeView { Width = 280, Height = 160, Enabled = false };
                tree.Nodes.Add(Node("Archived", true, Node("2023"), Node("2024")));
                """,
                disabled
            )
        );

        var card = new Card { Width = 360 };
        card.Add(
            new Label
            {
                Text = "Explorer",
                FontSizeKind = FontSize.Lg,
                FontWeight = 600,
            }
        );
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
        stack.Add(
            Section(
                "In context (inside a Card)",
                """
                var card = new Card { Width = 360 };
                card.Add(new Label
                {
                    Text = "Explorer",
                    FontSizeKind = FontSize.Lg,
                    FontWeight = 600,
                });

                var tree = new TreeView { Height = 240 };
                tree.Nodes.Add(
                    Node(
                        "Repository",
                        true,
                        Node("Branches", true, Node("main"), Node("feat/win32ui-framework")),
                        Node("Tags", false, Node("v1.0.0"), Node("v1.1.0"))
                    )
                );
                card.Add(tree);
                """,
                card
            )
        );

        return stack;
    }

    private static Chart MakeChart(Action<Chart> configure, int width = 360, int height = 200)
    {
        var c = new Chart { Width = width, Height = height };
        configure(c);
        return c;
    }

    private static Control BuildChart()
    {
        var stack = new LPC.Stack { Gap = LPC.StackGap.Lg };
        string[] months = ["Jan", "Feb", "Mar", "Apr", "May", "Jun"];
        double[] revenue = [42, 38, 55, 48, 62, 75];
        double[] costs = [28, 25, 31, 30, 36, 41];
        double[] profit = [14, 13, 24, 18, 26, 34];

        stack.Add(
            Section(
                "Line — multi-series, smooth, points",
                """
                var c = new Chart { Kind = Chart.ChartKind.Line, Labels = months, Smooth = true, ShowPoints = true };
                c.AddSeries(new ChartSeries("Revenue", revenue));
                c.AddSeries(new ChartSeries("Costs", costs));
                """,
                WrapRow(
                    MakeChart(c =>
                    {
                        c.Kind = Chart.ChartKind.Line;
                        c.Labels = months;
                        c.AddSeries(new ChartSeries("Revenue", revenue));
                        c.AddSeries(new ChartSeries("Costs", costs));
                    }),
                    MakeChart(c =>
                    {
                        c.Kind = Chart.ChartKind.Line;
                        c.Labels = months;
                        c.Smooth = true;
                        c.ShowPoints = true;
                        c.AddSeries(new ChartSeries("Revenue", revenue));
                        c.AddSeries(new ChartSeries("Costs", costs));
                    })
                )
            )
        );

        stack.Add(
            Section(
                "Area — plain and stacked",
                """
                var c = new Chart { Kind = Chart.ChartKind.Area, Labels = months, Stacked = true, Smooth = true };
                c.AddSeries(new ChartSeries("Costs", costs));
                c.AddSeries(new ChartSeries("Profit", profit));
                """,
                WrapRow(
                    MakeChart(c =>
                    {
                        c.Kind = Chart.ChartKind.Area;
                        c.Labels = months;
                        c.AddSeries(new ChartSeries("Revenue", revenue));
                    }),
                    MakeChart(c =>
                    {
                        c.Kind = Chart.ChartKind.Area;
                        c.Labels = months;
                        c.Stacked = true;
                        c.Smooth = true;
                        c.AddSeries(new ChartSeries("Costs", costs));
                        c.AddSeries(new ChartSeries("Profit", profit));
                    })
                )
            )
        );

        stack.Add(
            Section(
                "Bars — grouped, stacked, horizontal",
                """
                var c = new Chart { Kind = Chart.ChartKind.Bar, Labels = months, Stacked = true };
                c.AddSeries(new ChartSeries("Costs", costs));
                c.AddSeries(new ChartSeries("Profit", profit));
                // Horizontal = true flips the category axis vertical
                """,
                WrapRow(
                    MakeChart(c =>
                    {
                        c.Kind = Chart.ChartKind.Bar;
                        c.Labels = months;
                        c.AddSeries(new ChartSeries("Costs", costs));
                        c.AddSeries(new ChartSeries("Profit", profit));
                    }),
                    MakeChart(c =>
                    {
                        c.Kind = Chart.ChartKind.Bar;
                        c.Labels = months;
                        c.Stacked = true;
                        c.AddSeries(new ChartSeries("Costs", costs));
                        c.AddSeries(new ChartSeries("Profit", profit));
                    }),
                    MakeChart(c =>
                    {
                        c.Kind = Chart.ChartKind.Bar;
                        c.Labels = months;
                        c.Horizontal = true;
                        c.AddSeries(new ChartSeries("Revenue", revenue));
                        c.AddSeries(new ChartSeries("Costs", costs));
                    })
                )
            )
        );

        stack.Add(
            Section(
                "Pie and Donut",
                """
                var c = new Chart { Kind = Chart.ChartKind.Donut, Labels = ["Desktop", "Mobile", "Tablet", "Other"] };
                c.AddSeries(new ChartSeries("", [44, 32, 15, 9]));
                """,
                WrapRow(
                    MakeChart(
                        c =>
                        {
                            c.Kind = Chart.ChartKind.Pie;
                            c.Labels = ["Desktop", "Mobile", "Tablet", "Other"];
                            c.AddSeries(new ChartSeries("", [44, 32, 15, 9]));
                        },
                        300,
                        220
                    ),
                    MakeChart(
                        c =>
                        {
                            c.Kind = Chart.ChartKind.Donut;
                            c.Labels = ["Desktop", "Mobile", "Tablet", "Other"];
                            c.AddSeries(new ChartSeries("", [44, 32, 15, 9]));
                        },
                        300,
                        220
                    )
                )
            )
        );

        stack.Add(
            Section(
                "Scatter",
                """
                var c = new Chart { Kind = Chart.ChartKind.Scatter };
                c.AddSeries(new ChartSeries("Sample A", [(1.0, 4.2), (2.5, 5.8), (3.1, 3.9), (4.8, 7.4), (6.0, 6.1)]));
                c.AddSeries(new ChartSeries("Sample B", [(1.4, 2.1), (2.2, 3.2), (3.9, 2.8), (5.1, 4.4), (6.4, 3.6)]));
                """,
                MakeChart(c =>
                {
                    c.Kind = Chart.ChartKind.Scatter;
                    c.AddSeries(new ChartSeries("Sample A", [(1.0, 4.2), (2.5, 5.8), (3.1, 3.9), (4.8, 7.4), (6.0, 6.1)]));
                    c.AddSeries(new ChartSeries("Sample B", [(1.4, 2.1), (2.2, 3.2), (3.9, 2.8), (5.1, 4.4), (6.4, 3.6)]));
                })
            )
        );

        stack.Add(
            Section(
                "Mixed — bars with a line overlay",
                """
                var c = new Chart { Kind = Chart.ChartKind.Bar, Labels = months };
                c.AddSeries(new ChartSeries("Revenue", revenue));
                c.AddSeries(new ChartSeries("Profit", profit) { Kind = Chart.ChartKind.Line });
                """,
                MakeChart(
                    c =>
                    {
                        c.Kind = Chart.ChartKind.Bar;
                        c.Labels = months;
                        c.AddSeries(new ChartSeries("Revenue", revenue));
                        c.AddSeries(new ChartSeries("Profit", profit) { Kind = Chart.ChartKind.Line });
                    },
                    520,
                    220
                )
            )
        );

        stack.Add(
            Section(
                "Interactive — hover for tooltips, click legend entries to toggle",
                """
                // Hovering a category shows a crosshair + tooltip; clicking a
                // legend entry hides/shows that series (at least one stays on).
                var c = new Chart { Kind = Chart.ChartKind.Line, Labels = months, ShowPoints = true };
                c.AddSeries(new ChartSeries("Revenue", revenue));
                c.AddSeries(new ChartSeries("Costs", costs));
                c.AddSeries(new ChartSeries("Profit", profit));
                """,
                MakeChart(
                    c =>
                    {
                        c.Kind = Chart.ChartKind.Line;
                        c.Labels = months;
                        c.ShowPoints = true;
                        c.AddSeries(new ChartSeries("Revenue", revenue));
                        c.AddSeries(new ChartSeries("Costs", costs));
                        c.AddSeries(new ChartSeries("Profit", profit));
                    },
                    520,
                    240
                )
            )
        );

        return stack;
    }
}
