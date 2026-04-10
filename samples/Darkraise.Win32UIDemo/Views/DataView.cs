using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class DataView : ViewBase<DataViewModel>
{
    private static readonly List<SamplePerson> AllPeople =
    [
        new("Alice", "Engineering", "Senior Developer", 92000),
        new("Bob", "Marketing", "Marketing Manager", 78000),
        new("Charlie", "Engineering", "Tech Lead", 115000),
        new("Diana", "Design", "UX Designer", 85000),
        new("Eve", "Engineering", "Junior Developer", 62000),
        new("Frank", "Sales", "Account Executive", 71000),
        new("Grace", "Design", "Art Director", 98000),
        new("Henry", "Marketing", "Content Writer", 55000),
        new("Irene", "Engineering", "DevOps Engineer", 105000),
        new("Jack", "Design", "UI Designer", 80000),
        new("Karen", "Sales", "Sales Director", 125000),
        new("Leo", "Engineering", "Backend Developer", 88000),
        new("Mia", "Marketing", "SEO Specialist", 65000),
        new("Nathan", "Engineering", "Frontend Developer", 90000),
        new("Olivia", "Design", "Product Designer", 95000),
        new("Paul", "Sales", "Business Analyst", 82000),
        new("Quinn", "Engineering", "QA Engineer", 75000),
        new("Rachel", "Marketing", "Brand Manager", 87000),
        new("Steve", "Engineering", "Architect", 130000),
        new("Tina", "Design", "Motion Designer", 78000),
        new("Uma", "Sales", "Account Manager", 73000),
        new("Victor", "Engineering", "Data Engineer", 100000),
        new("Wendy", "Marketing", "Growth Lead", 92000),
        new("Xavier", "Engineering", "Security Engineer", 112000),
    ];

    private const int PageSize = 5;

    protected override Control BuildView(DataViewModel vm)
    {
        int totalPages = (int)Math.Ceiling((double)AllPeople.Count / PageSize);

        var grid = View.DataGrid()
            .Columns(
                Column.Flex("Name", o => ((SamplePerson)o).Name),
                Column.Text("Department", o => ((SamplePerson)o).Department, 140),
                Column.Flex("Title", o => ((SamplePerson)o).Title),
                Column.Text("Salary", o => ((SamplePerson)o).Salary.ToString("C0"), 120)
            )
            .Source(GetPage(1))
            .Sortable()
            .RowHeight(32)
            .HeaderHeight(36)
            .Height(220)
            .Build();

        var infoLabel = View.Label(PageInfo(1)).FontSize(FontSize.Sm).Muted().Build();

        var pagination = View.Pagination()
            .TotalPages(totalPages)
            .CurrentPage(1)
            .OnPageChanged(page =>
            {
                grid.ItemsSource = GetPage(page);
                infoLabel.Text = PageInfo(page);
            })
            .Build();

        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Data").FontSize(FontSize.Xl).Bold(),
                View.Label("Controls for displaying structured and hierarchical data.").Muted(),

                View.Divider(),

                // DataGrid with Pagination
                View.Label("DataGrid").FontSize(FontSize.Lg).Bold(),
                View.Label("Sortable data grid with pagination.").Muted(),
                grid,
                View.Stack(Orientation.Horizontal, 12,
                    pagination,
                    infoLabel
                ),

                View.Divider(),

                // TreeView
                View.Label("TreeView").FontSize(FontSize.Lg).Bold(),
                View.Label("Hierarchical data with expand/collapse.").Muted(),
                View.TreeView()
                    .Nodes(
                        new TreeNode
                        {
                            Text = "Solution",
                            IsExpanded = true,
                            Children =
                            {
                                new TreeNode
                                {
                                    Text = "src",
                                    IsExpanded = true,
                                    Children =
                                    {
                                        new TreeNode { Text = "Darkraise" },
                                        new TreeNode { Text = "Darkraise.Win32UI" },
                                        new TreeNode { Text = "Darkraise.WpfEx" },
                                    },
                                },
                                new TreeNode
                                {
                                    Text = "samples",
                                    Children =
                                    {
                                        new TreeNode { Text = "Darkraise.Win32UIDemo" },
                                        new TreeNode { Text = "Darkraise.ThemeDemo" },
                                    },
                                },
                                new TreeNode
                                {
                                    Text = "tests",
                                    Children =
                                    {
                                        new TreeNode { Text = "Darkraise.Tests" },
                                    },
                                },
                            },
                        }
                    )
                    .ItemTemplate(RenderTreeNode)
                    .IndentSize(20)
                    .NodeHeight(28)
                    .Height(250),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private static void RenderTreeNode(IDrawingContext ctx, TreeViewItemContext item)
    {
        var b = item.Bounds;
        var tokens = item.Tokens;
        var node = item.Node;

        var icon = node.HasChildren
            ? (node.IsExpanded ? IconKind.FolderOpen : IconKind.FolderClosed)
            : IconKind.FileCode;

        float iconSize = 16f;
        float iconY = b.Y + (b.Height - iconSize) / 2f;
        var iconColor = item.IsSelected ? tokens.Primary.Foreground
            : node.HasChildren ? tokens.Warning.Base
            : tokens.ForegroundMuted;
        item.DrawIcon(ctx, icon, b.X, iconY, iconSize, iconColor, 1.5f);

        var textColor = item.IsSelected ? tokens.Primary.Foreground : tokens.Foreground;
        float textX = b.X + iconSize + 6;
        ctx.DrawText(node.Text, tokens.FontFamily, tokens.FontSizeMd, 0, textColor,
            textX, b.Y, b.Width - iconSize - 6, b.Height, 0, 1);
    }

    private static List<SamplePerson> GetPage(int page)
    {
        int skip = (page - 1) * PageSize;
        return AllPeople.Skip(skip).Take(PageSize).ToList();
    }

    private static string PageInfo(int page)
    {
        int start = (page - 1) * PageSize + 1;
        int end = Math.Min(page * PageSize, AllPeople.Count);
        return $"Showing {start}\u2013{end} of {AllPeople.Count}";
    }

    private sealed record SamplePerson(string Name, string Department, string Title, int Salary);
}
