namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Win32UI.Builder;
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
        yield return new Entry(
            "LogView",
            IconKind.ScrollText,
            () => Page("LogView", "Virtualized, append-only log lines.", BuildLogView())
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
        public double Rate { get; set; }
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
        bool activeOnly = false;

        // Column 0: a real hosted CheckBox that selects/clears all rows.
        var check = new DataGridColumn
        {
            Header = "",
            Width = 44,
            Sortable = false,
            ValueGetter = _ => "",
        };
        var selectAll = new CheckBox();
        selectAll.CheckedChanged += on =>
        {
            if (on)
            {
                var all = new int[grid.ItemsSource?.Count ?? 0];
                for (int i = 0; i < all.Length; i++)
                    all[i] = i;
                grid.SelectionMode = DataGridSelectionMode.Multiple;
                grid.SelectRows(all);
            }
            else
            {
                grid.SelectRows();
            }
        };
        check.HeaderContent = selectAll;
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
                ThemeRenderer.DrawText(
                    c.Context,
                    "Active only",
                    fg,
                    bx,
                    by,
                    w,
                    h,
                    c.Tokens.FontSizeSm,
                    c.Tokens.FontWeightBold,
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
                    ThemeRenderer.DrawText(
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
                    ThemeRenderer.DrawText(
                        c.Context,
                        r.Status,
                        set.Foreground,
                        c.Bounds.X + c.Padding,
                        y,
                        w,
                        h,
                        c.Tokens.FontSizeSm,
                        c.Tokens.FontWeightBold,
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
                    ThemeRenderer.DrawText(
                        c.Context,
                        "Remove",
                        fg,
                        x,
                        y,
                        w,
                        h,
                        c.Tokens.FontSizeSm,
                        c.Tokens.FontWeightBold,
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

    // Built-in selection column: enabling it inserts a grid-managed leftmost checkbox column (per-row
    // checkboxes + a three-state select-all header) driving its own checked set for bulk actions,
    // fully independent of row selection/highlight. Read it back via CheckedItems / IsChecked / CheckedChanged.
    private static DataGrid BuildSelectionCheckboxGrid()
    {
        var grid = new DataGrid
        {
            Width = 560,
            Height = 240,
            ShowSelectionColumn = true,
        };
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
        grid.ItemsSource = SampleUsers();
        return grid;
    }

    // ── Models + sample data for the extra alignment / hosted-control showcases ──

    private sealed record Invoice(string Item, string Status, int Qty, decimal Unit, decimal Total);

    private static List<Invoice> SampleInvoices() =>
        [
            new("Pro license", "Active", 3, 49.00m, 147.00m),
            new("Storage add-on", "Active", 1, 12.50m, 12.50m),
            new("Seat overage", "Pending", 12, 9.00m, 108.00m),
            new("Priority support", "Active", 1, 99.00m, 99.00m),
            new("API calls (10k)", "Pending", 4, 5.00m, 20.00m),
            new("Onboarding", "Refunded", 1, 250.00m, 250.00m),
        ];

    // Mutable so the interactive hosted controls (RatingGroup / Slider) can write back.
    private sealed class Feedback
    {
        public string Name { get; set; } = "";
        public double Stars { get; set; }
        public double Weight { get; set; }
    }

    private static List<Feedback> FeedbackRows() =>
        [
            new()
            {
                Name = "Search",
                Stars = 4,
                Weight = 80,
            },
            new()
            {
                Name = "Export",
                Stars = 3.5,
                Weight = 45,
            },
            new()
            {
                Name = "Theming",
                Stars = 5,
                Weight = 60,
            },
            new()
            {
                Name = "Offline mode",
                Stars = 2.5,
                Weight = 30,
            },
            new()
            {
                Name = "Notifications",
                Stars = 4.5,
                Weight = 70,
            },
        ];

    private static string Money(decimal v) => "$" + v.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

    // First letter of the first two words, uppercased (e.g. "Ada Lovelace" → "AL").
    private static string Initials(string name)
    {
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0)
            return "";
        return parts.Length == 1 ? parts[0][..1].ToUpperInvariant() : (parts[0][..1] + parts[1][..1]).ToUpperInvariant();
    }

    // A realistic invoice table: label left, status centered, numbers right (decimal points line up).
    private static DataGrid BuildNumericAlignmentGrid()
    {
        var grid = new DataGrid { Width = 600, Height = 220 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Item",
                Flex = 2,
                ValueGetter = o => ((Invoice)o).Item,
            } // Left (default)
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Status",
                Width = 100,
                ValueGetter = o => ((Invoice)o).Status,
            }.Aligned(DataGridColumnAlignment.Center)
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Qty",
                Width = 70,
                ValueGetter = o => ((Invoice)o).Qty.ToString(),
            }.Aligned(DataGridColumnAlignment.Right)
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Unit",
                Width = 100,
                ValueGetter = o => Money(((Invoice)o).Unit),
            }.Aligned(DataGridColumnAlignment.Right)
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Total",
                Width = 110,
                ValueGetter = o => Money(((Invoice)o).Total),
            }.Aligned(DataGridColumnAlignment.Right)
        );
        grid.ItemsSource = SampleInvoices();
        return grid;
    }

    // HeaderAlignment override: a header can align differently from its cells.
    private static DataGrid BuildHeaderAlignmentOverrideGrid()
    {
        var grid = new DataGrid { Width = 540, Height = 200 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Amount",
                Width = 150,
                ValueGetter = o => Money(((Invoice)o).Total),
            }.Aligned(DataGridColumnAlignment.Right, header: DataGridColumnAlignment.Left)
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Item",
                Flex = 1,
                ValueGetter = o => ((Invoice)o).Item,
            }.Aligned(DataGridColumnAlignment.Left, header: DataGridColumnAlignment.Center)
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Status",
                Width = 110,
                ValueGetter = o => ((Invoice)o).Status,
            }.Aligned(DataGridColumnAlignment.Center) // uniform: header follows cells (no override)
        );
        grid.ItemsSource = SampleInvoices();
        return grid;
    }

    // Two centered booleans: the built-in checkbox glyph (alignment centers the glyph) and a hosted
    // interactive ToggleSwitch writing back to the same field.
    private static DataGrid BuildCenteredBooleanGrid()
    {
        var rows = EditableRows();
        var grid = new DataGrid { Width = 560, Height = 200 };
        grid.Columns.Add(DataGridColumn.Text<EditableRow>("Name", r => r.Name, (r, v) => r.Name = v, flex: 2));
        grid.Columns.Add(
            DataGridColumn
                .Checkbox<EditableRow>("Active", r => r.Active, (r, v) => r.Active = v, width: 90)
                .Aligned(DataGridColumnAlignment.Center)
        );
        grid.Columns.Add(
            DataGridColumn
                .Hosted<EditableRow>(
                    "Enabled",
                    build: r =>
                    {
                        var sw = new ToggleSwitch { IsOn = r.Active };
                        sw.IsOnChanged += on => r.Active = on; // writes back to the same row field
                        return sw;
                    },
                    text: r => r.Active ? "On" : "Off",
                    width: 110
                )
                .Aligned(DataGridColumnAlignment.Center)
        );
        grid.ItemsSource = rows;
        return grid;
    }

    // A live knob over CellPadding: null (density-driven) by default; the slider sets a fixed
    // override, "Density default" resets it to null. The plain text column AND the hosted
    // ToggleSwitch column both react, since CellPadding governs every cell alike.
    private static Control BuildCellPaddingKnobGrid()
    {
        var rows = EditableRows();
        var grid = new DataGrid { Width = 400, Height = 160 };
        grid.Columns.Add(DataGridColumn.Text<EditableRow>("Name", r => r.Name, (r, v) => r.Name = v, flex: 1));
        grid.Columns.Add(
            DataGridColumn.Hosted<EditableRow>(
                "Enabled",
                build: r =>
                {
                    var sw = new ToggleSwitch { IsOn = r.Active };
                    sw.IsOnChanged += on => r.Active = on;
                    return sw;
                },
                text: r => r.Active ? "On" : "Off",
                width: 110
            )
        );
        grid.ItemsSource = rows;

        int densityDefault = ThemeManager.Current.SpacingMd;
        var label = new Label { Text = $"CellPadding: density default ({densityDefault}px)", TextColor = ThemeColor.Muted };

        var slider = new Slider
        {
            Min = 0,
            Max = 32,
            Value = densityDefault,
            Step = 2,
            Width = 220,
        };
        slider.ValueChanged += v =>
        {
            int px = (int)v;
            grid.CellPadding = px;
            label.Text = $"CellPadding: {px}px (override)";
            grid.Invalidate();
        };

        var reset = new Button { Text = "Density default", Variant = ButtonVariant.Outline };
        reset.Command = new Darkraise.Mvvm.RelayCommand(() =>
        {
            grid.CellPadding = null;
            slider.Value = densityDefault;
            label.Text = $"CellPadding: density default ({densityDefault}px)";
            grid.Invalidate();
        });

        var controls = new LPC.Inline { Gap = LPC.StackGap.Sm };
        controls.Add(slider);
        controls.Add(reset);

        var area = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        area.Add(label);
        area.Add(controls);
        area.Add(grid);
        return area;
    }

    // Interactive hosted controls that commit back into the row model: a star rating and a slider,
    // plus a right-aligned column reflecting the live committed value.
    private static DataGrid BuildInteractiveHostedGrid()
    {
        var rows = FeedbackRows();
        var grid = new DataGrid { Width = 620, Height = 220 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Feature",
                Flex = 2,
                ValueGetter = o => ((Feedback)o).Name,
            }
        );
        grid.Columns.Add(
            DataGridColumn
                .Hosted<Feedback>(
                    "Rating",
                    build: r =>
                    {
                        var rg = new RatingGroup
                        {
                            Max = 5,
                            Value = r.Stars,
                            AllowHalf = true,
                            Icon = IconKind.Star,
                            IconSize = 16,
                            Gap = 3,
                            Width = 92, // natural strip width (5*16 + 4*3) so the cell centers it
                            Height = 24,
                        };
                        rg.ValueChanged += v => r.Stars = v;
                        return rg;
                    },
                    text: r => r.Stars.ToString("0.#"),
                    width: 150
                )
                .Aligned(DataGridColumnAlignment.Center)
        );
        grid.Columns.Add(
            DataGridColumn.Hosted<Feedback>(
                "Weight",
                build: r =>
                {
                    var s = new Slider
                    {
                        Min = 0,
                        Max = 100,
                        Value = r.Weight,
                        Step = 5,
                        ThumbShape = SliderThumbShape.Circle, // Diamond mis-positions inside nested cell clipping
                        Width = 150,
                        Height = 20,
                    };
                    s.ValueChanged += v => r.Weight = v;
                    return s;
                },
                width: 180,
                sortable: false
            )
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Weight %",
                Width = 90,
                ValueGetter = o => ((Feedback)o).Weight.ToString("0"),
            }.Aligned(DataGridColumnAlignment.Right)
        );
        grid.ItemsSource = rows;
        return grid;
    }

    // Display-only hosted Avatar — non-Focusable, so clicking the avatar cell still selects the row
    // (the opposite of the interactive hosted controls, which swallow the click).
    private static DataGrid BuildAvatarIdentityGrid()
    {
        var grid = new DataGrid { Width = 560, Height = 240 };
        grid.Columns.Add(
            DataGridColumn
                .Hosted<GridUser>(
                    "",
                    build: u => new Avatar
                    {
                        Initials = Initials(u.Name),
                        Size = Avatar.AvatarSize.Md,
                        Width = 32,
                        Height = 32, // explicit size → centered in the row
                    },
                    width: 60,
                    sortable: false
                )
                .Aligned(DataGridColumnAlignment.Center)
        );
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
        grid.ItemsSource = SampleUsers();
        return grid;
    }

    // A composite hosted cell: a centered row of two icon Buttons. Mouse routing resolves the deepest
    // hit child, so each button fires its own command independently.
    private static DataGrid BuildActionButtonsGrid()
    {
        var rows = RichRows();
        var grid = new DataGrid { Width = 560, Height = 220 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Task",
                Flex = 2,
                ValueGetter = o => ((RichRow)o).Name,
            }
        );
        grid.Columns.Add(
            DataGridColumn
                .Hosted<RichRow>(
                    "Actions",
                    build: r =>
                    {
                        var actions = new LPC.Inline { Gap = LPC.StackGap.Sm, Justify = StackJustify.Center };
                        var edit = new Button
                        {
                            Icon = IconKind.Pencil,
                            Variant = ButtonVariant.Outline,
                            Width = 30,
                            Height = 28,
                        };
                        var del = new Button
                        {
                            Icon = IconKind.Trash2,
                            Variant = ButtonVariant.Destructive,
                            Width = 30,
                            Height = 28,
                        };
                        del.Click += () =>
                        {
                            rows.Remove(r);
                            grid.ItemsSource = new List<object>(rows); // new ref forces a re-render
                        };
                        actions.Add(edit);
                        actions.Add(del);
                        return actions;
                    },
                    width: 110,
                    sortable: false
                )
                .Aligned(DataGridColumnAlignment.Center)
        );
        grid.ItemsSource = new List<object>(rows);
        return grid;
    }

    private static DataGrid BuildAlignmentGrid()
    {
        var grid = new DataGrid { Width = 560, Height = 220 };
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 2,
                ValueGetter = o => ((GridUser)o).Name,
            } // Left (the default)
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((GridUser)o).Role,
            }.Aligned(DataGridColumnAlignment.Center)
        );
        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Joined",
                Flex = 1,
                ValueGetter = o => ((GridUser)o).Joined,
            }.Aligned(DataGridColumnAlignment.Right)
        );
        grid.ItemsSource = SampleUsers();
        return grid;
    }

    private static Badge.BadgeVariant BadgeVariantFor(string status) =>
        status switch
        {
            "Active" => Badge.BadgeVariant.Default,
            "Invited" => Badge.BadgeVariant.Secondary,
            "Suspended" => Badge.BadgeVariant.Destructive,
            _ => Badge.BadgeVariant.Outline,
        };

    // Same rich rows as BuildRichCellGrid, but every cell hosts a real built-in control instead of
    // hand-painted pixels — a Badge, a ProgressBar, and an interactive Button. No paint code.
    private static DataGrid BuildHostedCellGrid()
    {
        var rows = RichRows();
        var grid = new DataGrid { Width = 580, Height = 200 };

        grid.Columns.Add(
            new DataGridColumn
            {
                Header = "Task",
                Flex = 2,
                ValueGetter = o => ((RichRow)o).Name,
            }
        );

        grid.Columns.Add(
            DataGridColumn.Hosted<RichRow>(
                "Status",
                build: r => new Badge
                {
                    Text = r.Status,
                    Variant = BadgeVariantFor(r.Status),
                    Width = 96,
                    Height = 24,
                },
                text: r => r.Status,
                width: 130
            )
        );

        grid.Columns.Add(
            DataGridColumn.Hosted<RichRow>(
                "Progress",
                build: r => new ProgressBar
                {
                    Value = r.Progress * 100,
                    Width = 140,
                    Height = 8,
                },
                width: 170,
                sortable: false
            )
        );

        grid.Columns.Add(
            DataGridColumn.Hosted<RichRow>(
                "",
                build: r =>
                {
                    var btn = new Button
                    {
                        Text = "Remove",
                        Variant = ButtonVariant.Destructive,
                        Width = 84,
                        Height = 28,
                    };
                    btn.Command = new Darkraise.Mvvm.RelayCommand(() =>
                    {
                        rows.Remove(r);
                        grid.ItemsSource = new List<object>(rows); // new ref forces a re-render
                    });
                    return btn;
                },
                width: 110,
                sortable: false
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
                Rate = 72.5,
                Active = true,
                Role = "Admin",
                Due = new DateTime(2026, 7, 1),
            },
            new()
            {
                Name = "Alan Turing",
                Age = 41,
                Rate = 85.25,
                Active = true,
                Role = "Editor",
                Due = new DateTime(2026, 8, 15),
            },
            new()
            {
                Name = "Grace Hopper",
                Age = 45,
                Rate = 90,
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

    // Row menu for the inline-editing grids, so that section shows BOTH menus a right-click can
    // raise: the field's own cut/copy/paste inside an open editor, and this one everywhere else.
    private static ContextMenu EditableCellMenu(DataGridCellContext ctx)
    {
        var menu = new ContextMenu();
        menu.Items.Add(new MenuItem { Text = $"Copy \"{ctx.CellValue}\"", Command = new Darkraise.Mvvm.RelayCommand(() => { }) });
        menu.Items.Add(MenuItem.Separator());
        menu.Items.Add(new MenuItem { Text = $"Column: {ctx.Column?.Header}", IsEnabled = false });
        menu.Items.Add(new MenuItem { Text = $"Row {ctx.RowIndex + 1} of {ctx.Items.Count}", IsEnabled = false });
        return menu;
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
        var s = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        s.Add(new Label { Text = label, TextColor = ThemeColor.Muted });
        s.Add(content);
        return s;
    }

    private static Control BuildDataGrid()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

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

        stack.Add(
            Section(
                "Column alignment (Left / Center / Right)",
                """
                // Alignment aligns the header and the cells; HeaderAlignment overrides the header alone.
                grid.Columns.Add(new DataGridColumn { Header = "Name", Flex = 2, ValueGetter = ... }); // Left (default)
                grid.Columns.Add(new DataGridColumn { Header = "Role", Flex = 1, ValueGetter = ... }
                    .Aligned(DataGridColumnAlignment.Center));
                grid.Columns.Add(new DataGridColumn { Header = "Joined", Flex = 1, ValueGetter = ... }
                    .Aligned(DataGridColumnAlignment.Right));
                // Hover "Role" — the ghost sort chevron reserves its slot on both sides of a centered
                // header, so the label's centre never twitches (unlike Left/Right, which only cede
                // room on their far edge). Trade-off: a narrow centered+sortable column truncates its
                // label a little sooner, since it gives up that reserve on both sides at once.
                """,
                BuildAlignmentGrid()
            )
        );

        stack.Add(
            Section(
                "Mixed alignment — a numeric data table",
                """
                // Right-align numbers so decimal points line up; center status; leave the label left.
                grid.Columns.Add(new DataGridColumn { Header = "Item", Flex = 2, ValueGetter = ... });
                grid.Columns.Add(new DataGridColumn { Header = "Status", Width = 100, ValueGetter = ... }
                    .Aligned(DataGridColumnAlignment.Center));
                grid.Columns.Add(new DataGridColumn { Header = "Qty", Width = 70, ValueGetter = ... }
                    .Aligned(DataGridColumnAlignment.Right));
                grid.Columns.Add(new DataGridColumn { Header = "Unit", Width = 100, ValueGetter = ... }
                    .Aligned(DataGridColumnAlignment.Right));
                grid.Columns.Add(new DataGridColumn { Header = "Total", Width = 110, ValueGetter = ... }
                    .Aligned(DataGridColumnAlignment.Right));
                """,
                BuildNumericAlignmentGrid()
            )
        );

        stack.Add(
            Section(
                "Header aligned opposite to its cells (HeaderAlignment)",
                """
                // The optional second arg to Aligned sets the header alignment independently.
                grid.Columns.Add(new DataGridColumn { Header = "Amount", Width = 150, ValueGetter = ... }
                    .Aligned(DataGridColumnAlignment.Right, header: DataGridColumnAlignment.Left));
                grid.Columns.Add(new DataGridColumn { Header = "Item", Flex = 1, ValueGetter = ... }
                    .Aligned(DataGridColumnAlignment.Left, header: DataGridColumnAlignment.Center));
                // Equivalent: col.Alignment = Right; col.HeaderAlignment = Left;
                // (null HeaderAlignment → the header follows Alignment)
                """,
                BuildHeaderAlignmentOverrideGrid()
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

        var busyGrid = NamesRolesGrid(360, 180);
        busyGrid.IsBusy = true;
        var busyToggle = new ToggleSwitch { Label = "Busy", IsOn = true };
        busyToggle.IsOnChanged += on => busyGrid.IsBusy = on;
        var busyArea = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        busyArea.Add(busyToggle);
        busyArea.Add(busyGrid);
        stack.Add(
            Section(
                "Busy (skeleton rows)",
                """
                // The header stays; the body swaps to per-column Surface2 skeleton bars with the
                // Skeleton pulse (static under reduced motion). The footprint is preserved and
                // input (selection keys, row clicks, wheel scroll) is ignored while data loads —
                // the grid does not dim; busy is distinct from disabled.
                grid.IsBusy = true;
                """,
                busyArea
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
        editable.CellContextMenu = EditableCellMenu;

        var editArea = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        editArea.Add(
            new Label
            {
                Text =
                    "Double-click, F2, or Enter to edit a Text or Number cell; the Role combo is the exception — a single click opens its list instead. A Text cell opens the real framework TextBox — the same rounded, themed field you would place anywhere else — filling the cell edge to edge, with its text vertically centred and the caret starting at the end of the existing text. Clicking inside it places the caret instead of closing the session; double-click selects a word, and right-clicking inside the open editor gives the field's own cut/copy/paste menu — while right-clicking any cell outside it raises this grid's row menu instead, so the gesture belongs to whichever surface is under the cursor. Number cells host a NumberInput: Up/Down arrow keys step, typing is filtered to numeric characters. Space toggles a checkbox. The Role column already looks like a combo at rest — a bordered trigger box (down-chevron included) floating with a little vertical breathing room instead of touching the rows above and below; click an option to commit, Esc cancels. Because this grid is editable, selection reads with a dimmer fill and the focused cell keeps a crisp highlight, so it's always clear which cell an edit will land on.",
                TextColor = ThemeColor.Muted,
            }
        );
        editArea.Add(editable);

        var tallEditable = EditableGrid(height: 210);
        tallEditable.RowHeight = 56;
        tallEditable.CellContextMenu = EditableCellMenu;
        editArea.Add(
            new Label
            {
                Text =
                    "The editor takes its height from the row, never from a fixed dense-input size — so a 56px row gets a 56px field. Cell padding is deliberately ignored to give the editor the whole cell.",
                TextColor = ThemeColor.Muted,
            }
        );
        editArea.Add(tallEditable);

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

                // The inline editor fills the cell, so a taller row simply gets a taller field:
                var tall = new DataGrid { Width = 580, Height = 210, RowHeight = 56 };

                // A right-click inside an open editor reaches the field's own clipboard menu;
                // outside it, this row menu shows instead:
                grid.CellContextMenu = ctx => BuildRowMenu(ctx);
                """,
                editArea
            )
        );

        var numberGrid = new DataGrid { Width = 580, Height = 200 };
        numberGrid.Columns.Add(DataGridColumn.Text<EditableRow>("Name", r => r.Name, (r, v) => r.Name = v, flex: 2));
        numberGrid.Columns.Add(
            DataGridColumn.Number<EditableRow>("Age (int)", r => r.Age, (r, v) => r.Age = v, decimals: 0, min: 0, max: 120)
        );
        numberGrid.Columns.Add(
            DataGridColumn.Number<EditableRow>(
                "Rate (float, step 0.5)",
                r => r.Rate,
                (r, v) => r.Rate = v,
                decimals: 2,
                step: 0.5,
                min: 0,
                max: 500
            )
        );
        numberGrid.ItemsSource = EditableRows();

        var numberArea = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        numberArea.Add(
            new Label
            {
                Text =
                    "A Number cell renders the framework's own NumberInput control — the same rounded, themed field you'd place anywhere else, filling the cell edge to edge with its own border and focus ring rather than a clamped mini field, stepper column included. Up/Down step by the column's step (PageUp/PageDown by 10×), clamped to min/max, and the commit writes the control's clamped value. Typing is filtered per keystroke — the float Rate column accepts digits, a sign, and the decimal separator, so typing letters visibly no-ops; the integer Age column also rejects the separator. Backspace and clipboard chords always pass.",
                TextColor = ThemeColor.Muted,
            }
        );
        numberArea.Add(numberGrid);
        stack.Add(
            Section(
                "Number editing (NumberInput: arrow keys step, keystroke filter)",
                """
                // Integer column: digits + sign only (decimals: 0 rejects the separator per keystroke).
                grid.Columns.Add(DataGridColumn.Number<EditableRow>("Age (int)",
                    r => r.Age, (r, v) => r.Age = v, decimals: 0, min: 0, max: 120));

                // Float column: digits + sign + decimal separator; Up/Down step by 0.5, clamped 0..500.
                grid.Columns.Add(DataGridColumn.Number<EditableRow>("Rate (float, step 0.5)",
                    r => r.Rate, (r, v) => r.Rate = v, decimals: 2, step: 0.5, min: 0, max: 500));

                // Override the keystroke allowlist per column if needed:
                grid.Columns[2].EditorCharacterFilter = c => char.IsAsciiDigit(c) || c == '.';
                """,
                numberArea
            )
        );

        var locked = EditableGrid();
        locked.IsReadOnly = true;
        var lockedArea = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        lockedArea.Add(
            new Label
            {
                Text =
                    "The grid-level IsReadOnly locks every cell. Rows still select and headers still sort. The Active checkbox and Role combo now paint a calmer, muted face — dimmed border and ink, not the greyed-out DisabledOpacity look — so a locked cell reads as read-only rather than looking like a live editor with nothing wired up.",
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
        var perColumnArea = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        perColumnArea.Add(
            new Label
            {
                Text =
                    "Name, Active and Due stay editable; Age and Role are locked per-column. Compare the Role combo here against the fully-editable grid above — same options, but a muted border and chevron mark it as read-only.",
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
                    ThemeRenderer.DrawText(c.Context, r.Status, set.Foreground, /* ... */);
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
                "Hosted cell controls (reuse built-in Badge / ProgressBar / Button)",
                """
                // Host any built-in control per cell — no paint code. The grid owns one instance per
                // row and routes mouse input to it; wire the control's own events in the factory.
                grid.Columns.Add(DataGridColumn.Hosted<RichRow>("Status",
                    build: r => new Badge { Text = r.Status, Variant = BadgeVariantFor(r.Status) },
                    text: r => r.Status, width: 130));
                grid.Columns.Add(DataGridColumn.Hosted<RichRow>("Progress",
                    build: r => new ProgressBar { Value = r.Progress * 100, Width = 140 }, width: 170, sortable: false));
                grid.Columns.Add(DataGridColumn.Hosted<RichRow>("",
                    build: r =>
                    {
                        var btn = new Button { Text = "Remove", Variant = ButtonVariant.Destructive };
                        btn.Command = new RelayCommand(() => { rows.Remove(r); grid.ItemsSource = new List<object>(rows); });
                        return btn;
                    }, width: 110, sortable: false));
                """,
                BuildHostedCellGrid()
            )
        );

        stack.Add(
            Section(
                "Centered boolean — checkbox glyph + hosted ToggleSwitch",
                """
                // Alignment centers the built-in checkbox glyph, not just text:
                grid.Columns.Add(DataGridColumn.Checkbox<EditableRow>("Active", r => r.Active, (r, v) => r.Active = v)
                    .Aligned(DataGridColumnAlignment.Center));

                // A hosted ToggleSwitch writes back to the same field; being Focusable it consumes the
                // click (the row does NOT select when you toggle it):
                grid.Columns.Add(DataGridColumn.Hosted<EditableRow>("Enabled",
                    build: r => { var sw = new ToggleSwitch { IsOn = r.Active }; sw.IsOnChanged += on => r.Active = on; return sw; },
                    text: r => r.Active ? "On" : "Off", width: 110).Aligned(DataGridColumnAlignment.Center));
                """,
                BuildCenteredBooleanGrid()
            )
        );

        stack.Add(
            Section(
                "Cell padding (density-driven by default, overridable)",
                """
                // CellPadding is null by default and tracks the theme density (SpacingMd) — the same
                // gap the hosted ToggleSwitch above now gets for free. Setting it overrides the
                // density value for every cell, both hosted controls and default text alike:
                grid.CellPadding = 24; // fixed override, regardless of density
                grid.CellPadding = null; // back to density-driven (Comfortable=12, Compact=10, ...)
                """,
                BuildCellPaddingKnobGrid()
            )
        );

        stack.Add(
            Section(
                "Interactive hosted controls (RatingGroup + Slider, live values)",
                """
                // Each hosted control commits back into the row via its own event; the trailing
                // right-aligned column reflects the committed value on the next render.
                grid.Columns.Add(DataGridColumn.Hosted<Feedback>("Rating",
                    build: r => { var rg = new RatingGroup { Max = 5, Value = r.Stars, AllowHalf = true,
                        Icon = IconKind.Star, IconSize = 16, Gap = 3, Width = 92, Height = 24 };
                        rg.ValueChanged += v => r.Stars = v; return rg; },
                    text: r => r.Stars.ToString("0.#"), width: 150).Aligned(DataGridColumnAlignment.Center));
                grid.Columns.Add(DataGridColumn.Hosted<Feedback>("Weight",
                    build: r => { var s = new Slider { Min = 0, Max = 100, Value = r.Weight, Step = 5,
                        ThumbShape = SliderThumbShape.Circle, Width = 150, Height = 20 };
                        s.ValueChanged += v => r.Weight = v; return s; }, width: 180, sortable: false));
                """,
                BuildInteractiveHostedGrid()
            )
        );

        stack.Add(
            Section(
                "Display-only hosted Avatar (clicking still selects the row)",
                """
                // Avatar is not Focusable, so it does NOT consume the click — the row still selects,
                // unlike the interactive hosted controls above.
                grid.Columns.Add(DataGridColumn.Hosted<GridUser>("",
                    build: u => new Avatar { Initials = Initials(u.Name), Size = Avatar.AvatarSize.Md, Width = 32, Height = 32 },
                    width: 60, sortable: false).Aligned(DataGridColumnAlignment.Center));
                """,
                BuildAvatarIdentityGrid()
            )
        );

        stack.Add(
            Section(
                "Composite action cell — two hosted icon buttons",
                """
                // A hosted cell can be a composite container; routing resolves the deepest hit child,
                // so each button fires its own handler.
                grid.Columns.Add(DataGridColumn.Hosted<RichRow>("Actions",
                    build: r =>
                    {
                        var actions = new Inline { Gap = StackGap.Sm, Justify = StackJustify.Center };
                        var edit = new Button { Icon = IconKind.Pencil, Variant = ButtonVariant.Outline, Width = 30, Height = 28 };
                        var del = new Button { Icon = IconKind.Trash2, Variant = ButtonVariant.Destructive, Width = 30, Height = 28 };
                        del.Click += () => { rows.Remove(r); grid.ItemsSource = new List<object>(rows); };
                        actions.Add(edit); actions.Add(del);
                        return actions;
                    }, width: 110, sortable: false).Aligned(DataGridColumnAlignment.Center));
                """,
                BuildActionButtonsGrid()
            )
        );

        stack.Add(
            Section(
                "Custom headers (select-all checkbox, button)",
                """
                // Assign any Control to HeaderContent to host it in the column header.
                var check = new DataGridColumn { Width = 44, Sortable = false };
                var selectAll = new CheckBox();
                selectAll.CheckedChanged += on =>
                {
                    if (on) { grid.SelectionMode = DataGridSelectionMode.Multiple; grid.SelectRows(all); }
                    else { grid.SelectRows(); }
                };
                check.HeaderContent = selectAll;

                // WithCustomHeader(paint, onClick) is still available for fully custom painted headers.
                status.WithCustomHeader(
                    paint: c => { /* draw a button pill; highlight via c.MousePosition */ },
                    onClick: c => { activeOnly = !activeOnly; c.Handled = true; });
                """,
                BuildCustomHeaderGrid()
            )
        );

        stack.Add(
            Section(
                "Built-in checkbox selection column",
                """
                // One flag adds a grid-managed leftmost checkbox column: per-row checkboxes plus a
                // three-state select-all header, driving its own checked set for bulk actions — fully
                // independent of row selection/highlight. Read it back through CheckedItems / IsChecked
                // / CheckedChanged. Fluent equivalent on the DataGrid builder:
                // .SelectionColumn().SelectAllHeader(false)
                var grid = new DataGrid
                {
                    ShowSelectionColumn = true,
                };
                grid.Columns.Add(new DataGridColumn { Header = "Name",  Flex = 2, ValueGetter = o => ((User)o).Name });
                grid.Columns.Add(new DataGridColumn { Header = "Email", Flex = 2, ValueGetter = o => ((User)o).Email });
                grid.ItemsSource = users;
                """,
                BuildSelectionCheckboxGrid()
            )
        );

        var toggleable = EditableGrid();
        var readOnlyToggle = new ToggleSwitch { Label = "Read-only", IsOn = false };
        readOnlyToggle.IsOnChanged += on => toggleable.IsReadOnly = on;
        var toggleArea = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        toggleArea.Add(readOnlyToggle);
        toggleArea.Add(toggleable);
        stack.Add(
            Section(
                "Toggle read-only at runtime",
                """
                var grid = EditableGrid();
                var toggle = new ToggleSwitch { Label = "Read-only" };
                toggle.IsOnChanged += on => grid.IsReadOnly = on;
                """,
                toggleArea
            )
        );

        var borderOn = NamesRolesGrid(280, 180);
        var borderOff = NamesRolesGrid(280, 180);
        borderOff.ShowSelectionBorder = false;
        borderOff.SelectedIndex = 1;
        borderOn.SelectedIndex = 1;
        stack.Add(
            Section(
                "Selection outline (ShowSelectionBorder)",
                """
                // Hide the 1px BorderFocus outline while keeping the selection fill and focused-cell
                // cue visible — useful when the outline is redundant or a custom indicator is preferred.
                new DataGrid { ShowSelectionBorder = true }  // outline + fill (default)
                new DataGrid { ShowSelectionBorder = false } // fill only, no outline
                """,
                WrapRow(Labeled("Outline on", borderOn), Labeled("Outline off", borderOff))
            )
        );

        stack.Add(BorderOptionsShowcase(() => NamesRolesGrid(360, 180), null));

        var short3 = new DataGrid { Width = 420, Height = 300 };
        short3.Columns.Add(
            new DataGridColumn
            {
                Header = "Name",
                Flex = 2,
                ValueGetter = o => ((GridUser)o).Name,
            }
        );
        short3.Columns.Add(
            new DataGridColumn
            {
                Header = "Role",
                Flex = 1,
                ValueGetter = o => ((GridUser)o).Role,
            }
        );
        short3.ItemsSource = SampleUsers().Take(3).ToList();
        stack.Add(
            Section(
                "Fewer rows than the data area (column lines rule to the bottom)",
                """
                // 3 rows in a tall grid: the column separators no longer stop at the last row — they
                // continue down to the data-area bottom, so the grid still reads as fully ruled.
                var grid = new DataGrid { Width = 420, Height = 300 };
                grid.Columns.Add(new DataGridColumn { Header = "Name", Flex = 2, ValueGetter = ... });
                grid.Columns.Add(new DataGridColumn { Header = "Role", Flex = 1, ValueGetter = ... });
                grid.ItemsSource = SampleUsers().Take(3).ToList();
                """,
                short3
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

    private static TreeNode FileNode(string text, IconKind icon, Color? foreground = null, TreeDecoration? decoration = null)
    {
        var node = new TreeNode { Text = text, Icon = icon };
        if (foreground is { } fg)
            node.Foreground = fg;
        if (decoration is { } d)
            node.TrailingDecorations.Add(d);
        return node;
    }

    // A domain object for the Bind<T> data-binding showcase.
    private sealed record FsItem(string Name, IconKind Icon, FsItem[] Kids);

    // A composite row hosted inside a tree node (HostedContent replaces the whole row): label + control.
    private static Control HostedRow(string label, Control control)
    {
        var row = new LPC.Inline { Gap = LPC.StackGap.Sm, Align = StackAlign.Center };
        row.Add(new Label { Text = label });
        row.Add(control);
        return row;
    }

    private static TreeNode FolderNode(string text, IconKind icon, bool expanded, bool withActions, params TreeNode[] children)
    {
        var node = new TreeNode
        {
            Text = text,
            Icon = icon,
            ExpandedIcon = IconKind.FolderOpen,
            IsExpanded = expanded,
        };
        if (withActions)
        {
            node.Actions.Add(new TreeNodeAction { Icon = IconKind.FilePlus, Tooltip = "New File" });
            node.Actions.Add(new TreeNodeAction { Icon = IconKind.FolderPlus, Tooltip = "New Folder" });
        }
        foreach (var child in children)
            node.Children.Add(child);
        return node;
    }

    private static Control BuildTreeView()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
        var tokens = ThemeManager.Current;

        // ── VSCode-style Explorer: file icons, git-status colours + letter badges, hover actions,
        // indent guides, and a flush (borderless) surface. ──
        // No explicit Width: fill the card's padded content area (an explicit 320 would overflow
        // the 320-wide card by 2x padding and push the right-aligned badges past its edge).
        var explorer = new TreeView { Height = 300, ShowBorder = false };
        explorer.Nodes.Add(
            FolderNode(
                "src",
                IconKind.Folder,
                expanded: true,
                withActions: true,
                FolderNode(
                    "components",
                    IconKind.Folder,
                    expanded: true,
                    withActions: true,
                    FileNode(
                        "Button.tsx",
                        IconKind.FileCode,
                        tokens.Warning.Base,
                        TreeDecoration.Badge("M", SemanticVariant.Warning)
                    ),
                    FileNode("Card.tsx", IconKind.FileCode)
                ),
                FileNode("index.ts", IconKind.FileCode, tokens.Success.Base, TreeDecoration.Badge("U", SemanticVariant.Success)),
                FileNode("app.json", IconKind.FileJson)
            )
        );
        explorer.Nodes.Add(FileNode("README.md", IconKind.FileText, decoration: TreeDecoration.Muted("12 kB")));
        explorer.RefreshNodes();

        var explorerCard = new Card { Width = 320 };
        explorerCard.Add(
            new Label
            {
                Text = "EXPLORER",
                FontSizeKind = FontSize.Sm,
                FontWeight = 600,
            }
        );
        explorerCard.Add(explorer);
        stack.Add(
            Section(
                "VSCode-style Explorer (icons, git colours + badges, hover actions, indent guides)",
                """
                var tree = new TreeView { ShowBorder = false };
                tree.Nodes.Add(FolderNode("src", IconKind.Folder, expanded: true, withActions: true,
                    FileNode("Button.tsx", IconKind.FileCode, tokens.Warning.Base,
                             TreeDecoration.Badge("M", SemanticVariant.Warning)),
                    FileNode("index.ts", IconKind.FileCode, tokens.Success.Base,
                             TreeDecoration.Badge("U", SemanticVariant.Success))));
                // FolderNode adds New-File / New-Folder hover actions via node.Actions.
                """,
                explorerCard
            )
        );

        // ── Cut rows: a row whose name or description the tree's width cuts short offers both whole in a tooltip
        // when the pointer rests on it; a row shown whole offers none. ──
        var narrow = new TreeView { Width = 220, Height = 120 };
        narrow.Nodes.Add(
            new TreeNode
            {
                Text = "Painted",
                Icon = IconKind.Palette,
                Description = "Assets/Props/Crates/Materials/crate-painted.mat · Opaque",
            }
        );
        narrow.Nodes.Add(
            new TreeNode
            {
                Text = "The material 'Painted' is remapped to a GUID no file of the project has",
                Icon = IconKind.FileWarning,
            }
        );
        narrow.Nodes.Add(new TreeNode { Text = "Shown whole", Icon = IconKind.Check });
        narrow.RefreshNodes();
        stack.Add(
            Section(
                "Cut rows (hover for the whole name and description)",
                """
                var narrow = new TreeView { Width = 220 };
                narrow.Nodes.Add(new TreeNode { Text = "Painted", Description = "Assets/Props/Crates/Materials/crate-painted.mat" });
                // A row the width cuts short offers its whole name and description in a tooltip.
                """,
                narrow
            )
        );

        // ── Trimmed-label tooltips: a narrow tree whose long names end in an ellipsis show their full name on hover. ──
        var branches = new TreeView
        {
            Width = 200,
            Height = 110,
            ShowsTrimmedTooltips = true,
        };
        branches.Nodes.Add(new TreeNode { Text = "main", Icon = IconKind.GitBranch });
        branches.Nodes.Add(
            new TreeNode
            {
                Text = "feature/trimmed-node-tooltips-in-the-sidebar",
                Icon = IconKind.GitBranch,
                Tooltip = "refs/heads/feature/trimmed-node-tooltips-in-the-sidebar",
            }
        );
        branches.Nodes.Add(new TreeNode { Text = "bugfix/a-very-long-branch-name-that-trims", Icon = IconKind.GitBranch });
        branches.RefreshNodes();
        stack.Add(
            Section(
                "Trimmed-label tooltips (hover a trimmed name: its Tooltip, or else its full text)",
                """
                var tree = new TreeView { Width = 200, ShowsTrimmedTooltips = true };
                tree.Nodes.Add(new TreeNode
                {
                    Text = "feature/trimmed-node-tooltips-in-the-sidebar",
                    Tooltip = "refs/heads/feature/trimmed-node-tooltips-in-the-sidebar", // null shows Text
                });
                // Only a node whose last paint trimmed its label (IsTextTrimmed) shows a tip;
                // a PaintContent hook that trims its own text sets IsTextTrimmed itself.
                """,
                branches
            )
        );

        // ── Solution-Explorer-style: project/folder icons, multi-select, F2 rename. ──
        var solution = new TreeView
        {
            Width = 320,
            Height = 280,
            SelectionMode = TreeSelectionMode.Extended,
        };
        solution.Nodes.Add(
            new TreeNode
            {
                Text = "Solution 'Darkraise' (2 projects)",
                Icon = IconKind.Boxes,
                IsExpanded = true,
                Children =
                {
                    FolderNode(
                        "Darkraise.Win32UI",
                        IconKind.Package,
                        expanded: true,
                        withActions: false,
                        FolderNode(
                            "Controls",
                            IconKind.Folder,
                            expanded: false,
                            withActions: false,
                            FileNode("TreeView.cs", IconKind.FileCode),
                            FileNode("DataGrid.cs", IconKind.FileCode)
                        ),
                        FileNode("Win32UIRegistration.cs", IconKind.FileCode)
                    ),
                    FolderNode(
                        "Darkraise.Tests",
                        IconKind.Package,
                        expanded: false,
                        withActions: false,
                        FileNode("TreeViewSelectionTests.cs", IconKind.FileCode)
                    ),
                },
            }
        );
        solution.RefreshNodes();
        solution.NodeRenamed += (node, name) => node.Text = name;
        stack.Add(
            Section(
                "Solution Explorer (Extended multi-select with Ctrl/Shift, F2 renames in a themed inline editor)",
                """
                var tree = new TreeView { SelectionMode = TreeSelectionMode.Extended };
                // ... project/folder/file nodes ...
                tree.NodeRenamed += (node, name) => node.Text = name; // F2 opens a themed inline editor
                """,
                solution
            )
        );

        // ── File browser: lazy folders (children load on expand) + drag-and-drop reordering. ──
        var browser = new TreeView
        {
            Width = 320,
            Height = 260,
            AllowDragDrop = true,
        };
        var documents = new TreeNode
        {
            Text = "Documents",
            Icon = IconKind.Folder,
            ExpandedIcon = IconKind.FolderOpen,
            HasExpander = true,
        };
        var pictures = new TreeNode
        {
            Text = "Pictures",
            Icon = IconKind.Folder,
            ExpandedIcon = IconKind.FolderOpen,
            HasExpander = true,
        };
        browser.Nodes.Add(documents);
        browser.Nodes.Add(pictures);
        browser.NodeExpanding += node =>
        {
            if (node.Children.Count > 0)
                return;
            if (node == documents)
            {
                documents.Children.Add(FileNode("Resume.pdf", IconKind.FileText));
                documents.Children.Add(FileNode("Budget.xlsx", IconKind.File));
            }
            else if (node == pictures)
            {
                pictures.Children.Add(FileNode("Vacation.jpg", IconKind.File));
                pictures.Children.Add(FileNode("Family.png", IconKind.File));
            }
        };
        browser.NodeDropped += e =>
        {
            if (e.Dragged.Count > 0)
                browser.MoveNode(e.Dragged[0], e.Target, e.Position);
        };
        browser.RefreshNodes();
        stack.Add(
            Section(
                "File browser (lazy load on expand + drag-and-drop)",
                """
                var tree = new TreeView { AllowDragDrop = true };
                var folder = new TreeNode { Text = "Documents", Icon = IconKind.Folder,
                                            ExpandedIcon = IconKind.FolderOpen, HasExpander = true };
                tree.Nodes.Add(folder);
                tree.NodeExpanding += node => { if (node.Children.Count == 0) Populate(node); };
                tree.NodeDropped += e => tree.MoveNode(e.Dragged[0], e.Target, e.Position);
                """,
                browser
            )
        );

        // ── Data binding: build the tree from domain objects via Bind<T>. ──
        FsItem[] dataRoots =
        [
            new FsItem(
                "app",
                IconKind.Folder,
                [new FsItem("main.ts", IconKind.FileCode, []), new FsItem("styles.css", IconKind.FileText, [])]
            ),
            new FsItem("public", IconKind.Folder, [new FsItem("favicon.ico", IconKind.File, [])]),
        ];
        var bound = new TreeView { Width = 320, Height = 220 };
        bound.Bind(
            dataRoots,
            x => x.Kids,
            (node, x) =>
            {
                node.Text = x.Name;
                node.Icon = x.Icon;
                if (x.Icon == IconKind.Folder)
                {
                    node.ExpandedIcon = IconKind.FolderOpen;
                    node.IsExpanded = true;
                }
            }
        );
        stack.Add(
            Section(
                "Data binding (Bind<T> from your domain objects)",
                """
                record FsItem(string Name, IconKind Icon, FsItem[] Kids);
                tree.Bind(roots, x => x.Kids, (node, x) =>
                {
                    node.Text = x.Name;
                    node.Icon = x.Icon;             // each node's Tag is the source item
                });
                // pass lazy: true to build roots only and materialise children on expand.
                """,
                bound
            )
        );

        // ── Per-node custom painting via PaintContent (here, an inline progress bar). ──
        var painted = new TreeView { Width = 320, Height = 200 };
        var pipeline = new TreeNode
        {
            Text = "pipeline",
            Icon = IconKind.Folder,
            ExpandedIcon = IconKind.FolderOpen,
            IsExpanded = true,
        };
        foreach (var (name, pct) in new[] { ("restore", 100), ("build", 72), ("test", 35) })
        {
            var step = new TreeNode { Text = name };
            int percent = pct;
            step.PaintContent = (ctx, c) =>
            {
                ThemeRenderer.DrawText(
                    ctx,
                    c.Node.Text,
                    c.Tokens.Foreground,
                    c.Bounds.X,
                    c.Bounds.Y,
                    c.Bounds.Width - 64,
                    c.Bounds.Height,
                    c.Tokens.FontSizeMd,
                    c.Tokens.FontWeightNormal,
                    0,
                    1
                );
                int bw = 52;
                int bx = c.Bounds.X + c.Bounds.Width - bw - 4;
                int by = c.Bounds.Y + c.Bounds.Height / 2 - 3;
                ctx.FillRoundedRect(bx, by, bw, 6, 3, c.Tokens.Surface3);
                ctx.FillRoundedRect(bx, by, bw * percent / 100, 6, 3, c.Tokens.Primary.Base);
            };
            pipeline.Children.Add(step);
        }
        painted.Nodes.Add(pipeline);
        painted.RefreshNodes();
        stack.Add(
            Section(
                "Custom per-node painting (TreeNode.PaintContent)",
                """
                node.PaintContent = (ctx, c) =>
                {
                    ThemeRenderer.DrawText(ctx, c.Node.Text, c.Tokens.Foreground, c.Bounds.X, c.Bounds.Y,
                                        c.Bounds.Width - 64, c.Bounds.Height, c.Tokens.FontSizeMd,
                                        c.Tokens.FontWeightNormal, 0, 1);
                    int bx = c.Bounds.X + c.Bounds.Width - 56, by = c.Bounds.Y + c.Bounds.Height / 2 - 3;
                    ctx.FillRoundedRect(bx, by, 52, 6, 3, c.Tokens.Surface3);
                    ctx.FillRoundedRect(bx, by, 52 * percent / 100, 6, 3, c.Tokens.Primary.Base);
                };
                """,
                painted
            )
        );

        // ── Global row painter via ItemTemplate (every row), reading a secondary value from Tag. ──
        var templated = new TreeView { Width = 320, Height = 200 };
        templated.ItemTemplate = (ctx, c) =>
        {
            ThemeRenderer.DrawText(
                ctx,
                c.Node.Text,
                c.Tokens.Foreground,
                c.Bounds.X,
                c.Bounds.Y,
                c.Bounds.Width - 80,
                c.Bounds.Height,
                c.Tokens.FontSizeMd,
                c.Tokens.FontWeightNormal,
                0,
                1
            );
            if (c.Node.Tag is string secondary)
                ThemeRenderer.DrawText(
                    ctx,
                    secondary,
                    c.Tokens.ForegroundMuted,
                    c.Bounds.X,
                    c.Bounds.Y,
                    c.Bounds.Width - 6,
                    c.Bounds.Height,
                    c.Tokens.FontSizeSm,
                    c.Tokens.FontWeightNormal,
                    2,
                    1
                );
        };
        templated.Nodes.Add(
            new TreeNode
            {
                Text = "Shortcuts",
                IsExpanded = true,
                Children =
                {
                    new TreeNode { Text = "Save", Tag = "Ctrl+S" },
                    new TreeNode { Text = "Find", Tag = "Ctrl+F" },
                    new TreeNode { Text = "Rename", Tag = "F2" },
                },
            }
        );
        templated.RefreshNodes();
        stack.Add(
            Section(
                "Global row template (TreeView.ItemTemplate + TreeNode.Tag)",
                """
                tree.ItemTemplate = (ctx, c) =>
                {
                    ThemeRenderer.DrawText(ctx, c.Node.Text, c.Tokens.Foreground, /* left */ ...);
                    if (c.Node.Tag is string secondary)
                        ThemeRenderer.DrawText(ctx, secondary, c.Tokens.ForegroundMuted, /* right, hAlign 2 */ ...);
                };
                """,
                templated
            )
        );

        // ── Hosted live controls inside rows (HostedContent replaces the whole row). ──
        var hosted = new TreeView { Width = 380, Height = 220 };
        var prefs = new TreeNode
        {
            Text = "Preferences",
            Icon = IconKind.Folder,
            ExpandedIcon = IconKind.FolderOpen,
            IsExpanded = true,
            Children =
            {
                new TreeNode
                {
                    HostedContent = HostedRow(
                        "Wi-Fi",
                        new Toggle
                        {
                            IsOn = true,
                            Width = 44,
                            Height = 24,
                        }
                    ),
                },
                new TreeNode { HostedContent = HostedRow("Background sync", new Toggle { Width = 44, Height = 24 }) },
                new TreeNode { HostedContent = HostedRow("Storage used", new ProgressBar { Value = 64, Width = 140 }) },
                new TreeNode
                {
                    HostedContent = HostedRow("Plan", new Badge { Text = "Pro", Variant = Badge.BadgeVariant.Secondary }),
                },
            },
        };
        hosted.Nodes.Add(prefs);
        hosted.RefreshNodes();
        stack.Add(
            Section(
                "Hosted controls in rows (TreeNode.HostedContent — interactive)",
                """
                node.HostedContent = HostedRow("Wi-Fi", new Toggle { IsOn = true, Width = 44, Height = 24 });
                // The tree owns the control's lifecycle and routes mouse input to it; the toggle
                // is fully interactive. A hosted control replaces the entire row content.
                """,
                hosted
            )
        );

        // ── Glyph decorations and the lazy loading spinner (IsLoading). ──
        var states = new TreeView { Width = 320, Height = 200 };
        var secrets = new TreeNode { Text = "secrets.env", Icon = IconKind.FileText };
        secrets.TrailingDecorations.Add(TreeDecoration.GlyphIcon(IconKind.Lock, tokens.ForegroundMuted));
        var feature = new TreeNode { Text = "feature/login", Icon = IconKind.GitBranch };
        feature.TrailingDecorations.Add(TreeDecoration.GlyphIcon(IconKind.GitBranch, tokens.Success.Base));
        var repoRoot = new TreeNode
        {
            Text = "repository",
            Icon = IconKind.Folder,
            ExpandedIcon = IconKind.FolderOpen,
            IsExpanded = true,
            Children = { secrets, feature },
        };
        states.Nodes.Add(repoRoot);
        states.Nodes.Add(
            new TreeNode
            {
                Text = "Loading modules…",
                HasExpander = true,
                IsLoading = true,
            }
        );
        states.RefreshNodes();
        stack.Add(
            Section(
                "Glyph decorations + loading spinner (IsLoading)",
                """
                node.TrailingDecorations.Add(TreeDecoration.GlyphIcon(IconKind.Lock, tokens.ForegroundMuted));
                var loading = new TreeNode { Text = "Loading…", HasExpander = true, IsLoading = true };
                """,
                states
            )
        );

        // ── SelectionStyle: three ways to mark the current node, on top of the fill every selected
        // row always paints. Click into a column to focus it and see the cue. ──
        var styleRow = new LPC.Inline { Gap = LPC.StackGap.Md };
        foreach (var style in new[] { TreeSelectionStyle.Outlined, TreeSelectionStyle.Filled, TreeSelectionStyle.LeftIndicator })
        {
            var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
            col.Add(
                new Label
                {
                    Text = style.ToString(),
                    FontSizeKind = FontSize.Sm,
                    FontWeight = 600,
                }
            );
            var styled = new TreeView
            {
                Width = 160,
                Height = 140,
                SelectionStyle = style,
            };
            styled.Nodes.Add(new TreeNode { Text = "Alpha", Icon = IconKind.File });
            styled.Nodes.Add(new TreeNode { Text = "Beta", Icon = IconKind.File });
            styled.Nodes.Add(new TreeNode { Text = "Gamma", Icon = IconKind.File });
            styled.RefreshNodes();
            styled.SelectedNode = styled.Nodes[1];
            col.Add(styled);
            styleRow.Add(col);
        }
        stack.Add(
            Section(
                "Selection style variants (TreeSelectionStyle — click a column to focus it)",
                """
                var tree = new TreeView { SelectionStyle = TreeSelectionStyle.LeftIndicator };
                // Outlined (default): fill + 1px BorderFocus outline on the current node.
                // Filled: fill only, no outline.
                // LeftIndicator: fill + a Primary.Base bar at the pill's left edge.
                """,
                styleRow
            )
        );

        // ── SelectionVariant: recolours the fill (and, per SelectionStyle, the current-node cue) to a
        // semantic tone via the shared 14% recipe. SelectionStyle picks the cue's shape; this picks the
        // color — the two compose. ──
        var variantRow = new LPC.Inline { Gap = LPC.StackGap.Md };
        foreach (
            var variant in new[]
            {
                SemanticVariant.Accent,
                SemanticVariant.Success,
                SemanticVariant.Warning,
                SemanticVariant.Destructive,
            }
        )
        {
            var col = new LPC.StackPanel { Gap = LPC.StackGap.Xs };
            col.Add(
                new Label
                {
                    Text = variant.ToString(),
                    FontSizeKind = FontSize.Sm,
                    FontWeight = 600,
                }
            );
            var tinted = new TreeView
            {
                Width = 160,
                Height = 140,
                SelectionVariant = variant,
            };
            tinted.Nodes.Add(new TreeNode { Text = "Alpha", Icon = IconKind.File });
            tinted.Nodes.Add(new TreeNode { Text = "Beta", Icon = IconKind.File });
            tinted.Nodes.Add(new TreeNode { Text = "Gamma", Icon = IconKind.File });
            tinted.RefreshNodes();
            tinted.SelectedNode = tinted.Nodes[1];
            col.Add(tinted);
            variantRow.Add(col);
        }
        stack.Add(
            Section(
                "Selection colour variants (SelectionVariant — click a column to focus it)",
                """
                var tree = new TreeView { SelectionVariant = SemanticVariant.Success };
                // The fill and current-node cue recolour to the variant's token set via
                // ThemeTokens.SelectionFillFor — the same 14% recipe every selection fill shares.
                """,
                variantRow
            )
        );

        // ── Extended multi-select with a live SelectedNodes count via SelectionChangedMulti. ──
        var multi = new TreeView
        {
            Width = 320,
            Height = 200,
            SelectionMode = TreeSelectionMode.Extended,
        };
        multi.Nodes.Add(
            Node("Inbox", true, Node("Welcome.eml"), Node("Invoice.eml"), Node("Newsletter.eml"), Node("Receipt.eml"))
        );
        multi.RefreshNodes();
        var countLabel = new Label { Text = "0 selected — Ctrl/Shift-click to multi-select" };
        multi.SelectionChangedMulti += sel => countLabel.Text = $"{sel.Count} selected — Ctrl/Shift-click to multi-select";
        stack.Add(
            Section(
                "Multi-select read-out (SelectedNodes / SelectionChangedMulti)",
                """
                var tree = new TreeView { SelectionMode = TreeSelectionMode.Extended };
                tree.SelectionChangedMulti += sel => countLabel.Text = $"{sel.Count} selected";
                """,
                countLabel,
                multi
            )
        );

        // ── Full event surface: activation, expand/collapse, key press, a live right-click context
        // menu, and BeginRename driven by a button. ──
        var inter = new TreeView { Width = 360, Height = 220 };
        inter.Nodes.Add(
            Node("Project", true, FileNode("Program.cs", IconKind.FileCode), FileNode("appsettings.json", IconKind.FileJson))
        );
        inter.RefreshNodes();
        inter.SelectedNode = inter.Nodes[0].Children[0];
        var status = new Label { Text = "Activate · expand · press a key · right-click for a menu · rename" };
        // The rename editor is a real framework TextBox hosted on the painted path over the label
        // zone — it draws its own rounded themed box, opens with the label preselected, and owns
        // every press that lands inside it.
        var renameHint = new Label
        {
            Text =
                "F2 (or Rename) opens the built-in TextBox over the label: rounded themed box, text preselected. "
                + "Click inside it to place the caret and right-click it for the field's own clipboard menu — "
                + "neither ends the session. Enter commits, Esc cancels, a click away commits.",
            TextColor = ThemeColor.Muted,
        };
        inter.NodeActivated += n => status.Text = $"Activated: {n.Text}";
        inter.NodeExpanded += n => status.Text = $"Expanded: {n.Text}";
        inter.NodeCollapsed += n => status.Text = $"Collapsed: {n.Text}";
        inter.NodeRenaming += a => a.NewText = a.NewText.Trim(); // vetoable + coercible, before the write
        inter.NodeRenamed += (n, t) => status.Text = $"Renamed to: {t}";
        // KeyPressed surfaces any key after built-in navigation (here, Delete = 0x2E).
        inter.KeyPressed += vk =>
        {
            if (vk == 0x2E && inter.SelectedNode is { } sel)
                status.Text = $"Delete pressed on: {sel.Text}";
        };
        // A real themed popup menu at the cursor (NodeContextMenu — same hook DataGrid uses).
        inter.NodeContextMenu = node =>
        {
            if (node is null)
                return null;
            var menu = new ContextMenu();
            menu.Items.Add(
                new MenuItem
                {
                    Text = "Rename",
                    Icon = IconKind.Pencil,
                    Command = new Darkraise.Mvvm.RelayCommand(() => inter.BeginRename(node)),
                }
            );
            menu.Items.Add(
                new MenuItem
                {
                    Text = $"Open \"{node.Text}\"",
                    Icon = IconKind.FileCode,
                    Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = $"Open: {node.Text}"),
                }
            );
            menu.Items.Add(MenuItem.Separator());
            menu.Items.Add(
                new MenuItem
                {
                    Text = "Delete",
                    Icon = IconKind.Trash2,
                    Command = new Darkraise.Mvvm.RelayCommand(() => status.Text = $"Delete: {node.Text}"),
                }
            );
            return menu;
        };
        var renameButton = new Button { Text = "Rename selected (or press F2)" };
        renameButton.Click += () =>
        {
            if (inter.SelectedNode is { } sel)
                inter.BeginRename(sel);
        };
        stack.Add(
            Section(
                "Inline rename editor + events + context menu (BeginRename / NodeActivated / NodeExpanded / NodeContextMenu)",
                """
                tree.NodeActivated += n => status.Text = $"Activated: {n.Text}";
                tree.NodeExpanded  += n => status.Text = $"Expanded: {n.Text}";
                tree.KeyPressed    += vk => { if (vk == 0x2E) Delete(tree.SelectedNode); }; // Delete key
                tree.NodeContextMenu = node =>      // a real themed popup at the cursor
                {
                    var menu = new ContextMenu();
                    menu.Items.Add(new MenuItem { Text = "Rename", Icon = IconKind.Pencil,
                        Command = new RelayCommand(() => tree.BeginRename(node)) });
                    menu.Items.Add(MenuItem.Separator());
                    menu.Items.Add(new MenuItem { Text = "Delete", Icon = IconKind.Trash2, Command = ... });
                    return menu;
                };

                // F2 / BeginRename hosts a real framework TextBox over the label zone: it paints its
                // own rounded themed box, opens with the whole label selected, and consumes presses
                // that land inside it (left = caret, right = the field's clipboard menu).
                renameButton.Click += () => tree.BeginRename(tree.SelectedNode);
                tree.NodeRenaming += a => a.NewText = a.NewText.Trim();   // vetoable + coercible
                tree.NodeRenamed  += (n, t) => status.Text = $"Renamed to: {t}";
                """,
                status,
                renameHint,
                renameButton,
                inter
            )
        );

        // ── Virtualized large list: the tree keeps its own internal scrollbar and paints ONLY the
        // rows inside the viewport, so a 5,000-node list stays responsive. The realized window is
        // public via FirstVisibleIndex / LastVisibleIndex; ScrollIntoView jumps to any node in O(1). ──
        const int virtCount = 5000;
        var virt = new TreeView { Width = 340, Height = 260 };
        var eventsFolder = new TreeNode
        {
            Text = $"events ({virtCount:N0} rows)",
            Icon = IconKind.Folder,
            ExpandedIcon = IconKind.FolderOpen,
            IsExpanded = true,
        };
        for (int i = 0; i < virtCount; i++)
            eventsFolder.Children.Add(
                FileNode($"event-{i:D5}.log", IconKind.FileText, decoration: TreeDecoration.Muted($"{i * 3} ms"))
            );
        virt.Nodes.Add(eventsFolder);
        virt.RefreshNodes();

        int virtTotal = virtCount + 1; // the folder row + its children
        var virtWindow = new Label { TextColor = ThemeColor.Muted };
        void RefreshVirtWindow() =>
            virtWindow.Text =
                $"Painting rows {virt.FirstVisibleIndex}–{virt.LastVisibleIndex} of {virtTotal:N0} — only the visible window is drawn.";
        RefreshVirtWindow();

        var jumpRow = new LPC.Inline { Gap = LPC.StackGap.Sm };
        var toTop = new Button { Text = "Scroll to top", Variant = ButtonVariant.Outline };
        toTop.Click += () =>
        {
            virt.ScrollIntoView(eventsFolder);
            RefreshVirtWindow();
        };
        var toMid = new Button { Text = "Jump to row 2,500", Variant = ButtonVariant.Outline };
        toMid.Click += () =>
        {
            var target = eventsFolder.Children[2499];
            virt.SelectedNode = target; // highlight where we landed
            virt.ScrollIntoView(target);
            RefreshVirtWindow();
        };
        var toEnd = new Button { Text = "Scroll to bottom", Variant = ButtonVariant.Outline };
        toEnd.Click += () =>
        {
            virt.ScrollIntoView(eventsFolder.Children[^1]);
            RefreshVirtWindow();
        };
        jumpRow.Add(toTop);
        jumpRow.Add(toMid);
        jumpRow.Add(toEnd);

        stack.Add(
            Section(
                "Virtualized large list (5,000 rows — FirstVisibleIndex / LastVisibleIndex / ScrollIntoView)",
                """
                // The tree flattens its nodes and paints ONLY the on-screen window, so thousands of
                // rows stay responsive. Per-frame and per-keystroke cost is O(visible), not O(total).
                var tree = new TreeView { Width = 340, Height = 260 };
                for (int i = 0; i < 5000; i++)
                    folder.Children.Add(FileNode($"event-{i:D5}.log", IconKind.FileText));
                tree.RefreshNodes();

                // The realized (painted) row window is public:
                label.Text = $"Painting rows {tree.FirstVisibleIndex}–{tree.LastVisibleIndex}";

                // Jump to any node in O(1) — scrolls the minimum distance to reveal it:
                button.Click += () => tree.ScrollIntoView(folder.Children[2499]);
                """,
                virtWindow,
                jumpRow,
                virt
            )
        );

        // ── Large list inside a host ScrollViewer: MeasureToContent reports full height so the
        // OUTER ScrollViewer scrolls the whole list; edge auto-scroll also works while dragging. ──
        var bigTree = new TreeView { MeasureToContent = true, ShowBorder = false };
        var logs = new TreeNode
        {
            Text = "build-log",
            Icon = IconKind.Folder,
            ExpandedIcon = IconKind.FolderOpen,
            IsExpanded = true,
        };
        for (int i = 1; i <= 40; i++)
            logs.Children.Add(FileNode($"step-{i:D2}.log", IconKind.FileText, decoration: TreeDecoration.Muted($"{i * 7} ms")));
        bigTree.Nodes.Add(logs);
        bigTree.RefreshNodes();
        var bigScroll = new ScrollViewer { Width = 340, Height = 220 };
        bigScroll.Add(bigTree);
        stack.Add(
            Section(
                "Large list in a host ScrollViewer (MeasureToContent + smooth/auto-scroll)",
                """
                var tree = new TreeView { MeasureToContent = true, ShowBorder = false };
                // ... 40+ nodes ...
                var sv = new ScrollViewer { Width = 340, Height = 220 };
                sv.Add(tree); // tree reports full height; the host ScrollViewer scrolls it.
                // (With an internal scrollbar instead, the tree smooth-scrolls and auto-scrolls
                //  near the top/bottom edge while a drag is in progress.)
                """,
                bigScroll
            )
        );

        // ── Built declaratively with the fluent builder; indent guides turned off. ──
        var builtTree = new TreeViewBuilder()
            .Width(320)
            .Height(180)
            .ShowIndentGuides(false)
            .Nodes(Node("Workspace", true, Node("Frontend", true, Node("index.html")), Node("Backend")))
            .Build();
        stack.Add(
            Section(
                "Fluent builder + indent guides off (TreeViewBuilder / ShowIndentGuides)",
                """
                var tree = new TreeViewBuilder()
                    .Width(320).Height(180)
                    .ShowIndentGuides(false)
                    .Nodes(Node("Workspace", true, Node("Frontend", true, Node("index.html")), Node("Backend")))
                    .Build();
                """,
                builtTree
            )
        );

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

        stack.Add(
            BorderOptionsShowcase(
                () =>
                {
                    var tree = new TreeView { Width = 300, Height = 200 };
                    tree.Nodes.Add(Node("Documents", false, Node("Resume.pdf"), Node("Notes.txt")));
                    tree.Nodes.Add(Node("Pictures", false, Node("Vacation"), Node("Family")));
                    tree.Nodes.Add(Node("Music"));
                    return tree;
                },
                null
            )
        );

        // ── Checkboxes: tri-state per node, recursive parent/child propagation, tracked independently
        // of the row highlight. CheckedNodes is the result set; NodeCheckStateChanged drives a live count. ──
        var checkTree = new TreeView
        {
            Width = 320,
            Height = 240,
            ShowCheckBoxes = true,
        };
        var workspace = new TreeNode
        {
            Text = "Workspace",
            Icon = IconKind.Folder,
            ExpandedIcon = IconKind.FolderOpen,
            IsExpanded = true,
            Children =
            {
                new TreeNode
                {
                    Text = "Documents",
                    Icon = IconKind.Folder,
                    ExpandedIcon = IconKind.FolderOpen,
                    IsExpanded = true,
                    Children = { FileNode("Resume.pdf", IconKind.FileText), FileNode("Budget.xlsx", IconKind.File) },
                },
                FileNode("Notes.md", IconKind.FileText),
            },
        };
        checkTree.Nodes.Add(workspace);
        // Pre-check one leaf so its parent shows the indeterminate dash on first paint.
        workspace.Children[0].Children[0].IsChecked = true;
        checkTree.RefreshNodes();
        checkTree.RefreshCheckStates();
        var checkLabel = new Label { Text = $"{checkTree.CheckedNodes.Count} checked — tick a box; parents roll up" };
        checkTree.NodeCheckStateChanged += _ =>
            checkLabel.Text = $"{checkTree.CheckedNodes.Count} checked — tick a box; parents roll up";
        stack.Add(
            Section(
                "Checkboxes (tri-state, recursive propagation, independent of selection)",
                """
                var tree = new TreeView { ShowCheckBoxes = true };
                // ... folder / file nodes; one leaf pre-checked ...
                tree.RefreshCheckStates(); // roll partial parents up to the indeterminate dash
                tree.NodeCheckStateChanged += _ => label.Text = $"{tree.CheckedNodes.Count} checked";
                // Checking is separate from the row highlight; CheckedNodes walks the whole tree
                // (including collapsed branches) for fully-checked nodes. Space toggles the active row.
                """,
                checkLabel,
                checkTree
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

    private static Control BuildLogView()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };

        var log = new LogView { Width = 520, Height = 220 };
        for (var i = 1; i <= 40; i++)
        {
            var level =
                i % 13 == 0 ? LogViewLevel.Error
                : i % 7 == 0 ? LogViewLevel.Warning
                : LogViewLevel.Info;
            log.Append(new LogViewLine(level, $"[{level}] step {i}", i));
        }
        stack.Add(
            Section(
                "Levels, tail following and activation (scroll up, then click a line or press Enter)",
                """
                var log = new LogView { Width = 520, Height = 220 };
                log.Append(new LogViewLine(LogViewLevel.Info, "Run started."));
                log.Append(new LogViewLine(LogViewLevel.Warning, "Retrying 'Find window' (attempt 2)."));
                log.Append(new LogViewLine(LogViewLevel.Error, "'Save As' was not found within 5 s.", "n7"));
                log.LineActivated += (_, e) => Select(e.Line.Tag);
                """,
                log
            )
        );

        return stack;
    }

    private static Control BuildChart()
    {
        var stack = new LPC.StackPanel { Gap = LPC.StackGap.Lg };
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
                "Donut with legend values and center total",
                """
                var c = new Chart
                {
                    Kind = Chart.ChartKind.Donut,
                    Labels = ["Desktop", "Mobile", "Tablet", "Other"],
                    ShowLegend = true,
                    ShowLegendValues = true,
                    ShowCenterTotal = true,
                    CenterCaption = "Total",
                };
                c.AddSeries(new ChartSeries("", [44, 32, 15, 9]));
                """,
                MakeChart(
                    c =>
                    {
                        c.Kind = Chart.ChartKind.Donut;
                        c.Labels = ["Desktop", "Mobile", "Tablet", "Other"];
                        c.ShowLegend = true;
                        c.ShowLegendValues = true;
                        c.ShowCenterTotal = true;
                        c.CenterCaption = "Total";
                        c.AddSeries(new ChartSeries("", [44, 32, 15, 9]));
                    },
                    300,
                    220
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

        var busyChart = MakeChart(
            c =>
            {
                c.Kind = Chart.ChartKind.Bar;
                c.Labels = months;
                c.IsBusy = true;
                c.AddSeries(new ChartSeries("Revenue", revenue));
                c.AddSeries(new ChartSeries("Costs", costs));
            },
            520,
            220
        );
        var chartBusyToggle = new ToggleSwitch { Label = "Busy", IsOn = true };
        chartBusyToggle.IsOnChanged += on => busyChart.IsBusy = on;
        var chartBusyArea = new LPC.StackPanel { Gap = LPC.StackGap.Sm };
        chartBusyArea.Add(chartBusyToggle);
        chartBusyArea.Add(busyChart);
        stack.Add(
            Section(
                "Busy (loading skeleton)",
                """
                // The plot swaps to gridlines plus Surface2 pulse blocks where the bars/lines
                // would be, and the legend hides while the data loads. The pulse follows the
                // Skeleton curve (static under reduced motion); hover/crosshair is suppressed
                // over the skeleton.
                chart.IsBusy = true;
                """,
                chartBusyArea
            )
        );

        return stack;
    }
}
