using Darkraise.Win32UI.Builder;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Mvvm;
using Darkraise.Win32UI.Theming;
using Darkraise.Win32UIDemo.ViewModels;

namespace Darkraise.Win32UIDemo.Views;

public class DataView : ViewBase<DataViewModel>
{
    protected override Control BuildView(DataViewModel vm)
    {
        var sampleData = new List<SamplePerson>
        {
            new("Alice", "Engineering", "Senior Developer", 92000),
            new("Bob", "Marketing", "Marketing Manager", 78000),
            new("Charlie", "Engineering", "Tech Lead", 115000),
            new("Diana", "Design", "UX Designer", 85000),
            new("Eve", "Engineering", "Junior Developer", 62000),
            new("Frank", "Sales", "Account Executive", 71000),
            new("Grace", "Design", "Art Director", 98000),
            new("Henry", "Marketing", "Content Writer", 55000),
        };

        return View.ScrollViewer(
            View.Stack(Orientation.Vertical, 16,
                View.Label("Data").FontSize(FontSize.Xl).Bold(),
                View.Label("Controls for displaying structured and hierarchical data.").Muted(),

                View.Divider(),

                // DataGrid
                View.Label("DataGrid").FontSize(FontSize.Lg).Bold(),
                View.Label("Sortable, scrollable data grid with typed columns.").Muted(),
                View.DataGrid()
                    .Columns(
                        Column.Flex("Name", o => ((SamplePerson)o).Name),
                        Column.Text("Department", o => ((SamplePerson)o).Department, 140),
                        Column.Flex("Title", o => ((SamplePerson)o).Title),
                        Column.Text("Salary", o => ((SamplePerson)o).Salary.ToString("C0"), 120)
                    )
                    .Source(sampleData)
                    .Sortable()
                    .RowHeight(32)
                    .HeaderHeight(36)
                    .Height(300),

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
                    .IndentSize(20)
                    .NodeHeight(28)
                    .Height(250),

                View.Spacer(16)
            ).Padding(24)
        );
    }

    private sealed record SamplePerson(string Name, string Department, string Title, int Salary);
}
