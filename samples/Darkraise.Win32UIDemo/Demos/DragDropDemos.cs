namespace Darkraise.Win32UIDemo.Demos;

using Darkraise.Git.Graph;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;
using Darkraise.Win32UI.Input;
using Darkraise.Win32UI.Layout;
using Darkraise.Win32UI.Theming;
using static Darkraise.Win32UIDemo.ComponentDemos;

internal static class DragDropDemos
{
    private const string SessionCode = """
        // A source starts the session from its own mouse move once the drag threshold is passed.
        protected override void OnMouseMove(int x, int y)
        {
            if (IsPressed && !DragSession.IsActive && Math.Abs(y - _pressY) + Math.Abs(x - _pressX) > 4)
                DragSession.Begin(this, new DragData("demo/branch", Branch), DragEffects.Move | DragEffects.Copy | DragEffects.Link, Branch);
        }

        // A tree takes drops by subclassing it: NodeAt finds the row, DropHighlightNode outlines it.
        sealed class BranchTree : TreeView, IDropTarget
        {
            public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
            {
                DropHighlightNode = data.Format == "demo/branch" ? NodeAt(position.X, position.Y) : null;
                return DropHighlightNode is null ? DragEffects.None : DragEffects.Move | DragEffects.Copy;
            }
            public void OnDragLeave() => DropHighlightNode = null;
            public void OnDrop(DragData data, Point position, DragEffects effect) { /* act, then */ DropHighlightNode = null; }
        }
        """;

    private const string GraphCode = """
        // CommitGraph stays sealed: it raises DragStarted past the drag threshold, and the handler starts the session.
        graph.DragStarted += (_, e) =>
        {
            var row = graph.Rows[e.Row];
            if (e.Badge >= 0)
                DragSession.Begin(graph, new DragData("demo/branch", row.Refs[e.Badge].Text), DragEffects.Move | DragEffects.Copy | DragEffects.Link, row.Refs[e.Badge].Text);
            else
                DragSession.Begin(graph, new DragData("demo/commit", row.ShortSha), DragEffects.Copy | DragEffects.Link, row.Subject);
        };
        """;

    private const string FeedbackCode = """
        tree.DropHighlightNode = tree.Nodes[1];   // the "drop into" outline a target shows while hovered
        grid.DropHighlightIndex = 1;               // an ItemsSource index; follows sorting
        graph.DropHighlightRow = 1;                // set by an ancestor IDropTarget from graph.RowIndexAt
        """;

    public static IEnumerable<Entry> Entries()
    {
        yield return new Entry(
            "Drag and drop",
            IconKind.Move,
            () =>
                Page(
                    "Drag and drop",
                    "DragSession carries a drag from one control to another inside a window. Drag a branch chip onto a "
                        + "tree node or a grid row: Ctrl copies, Shift moves, Alt links, Escape cancels.",
                    BuildFeedback(),
                    BuildSession(),
                    BuildGraph()
                )
        );
    }

    private static Control BuildSession()
    {
        var status = new Label { Text = "Drop a branch to see what happened.", TextColor = ThemeColor.Muted };
        var chips = Row(new DragChip("feature/login"), new DragChip("fix/crash"), new DragChip("release/1.2"));
        var tree = BranchTree.Create(drop => status.Text = drop);
        var grid = TaskGrid.Create(drop => status.Text = drop);
        return Section("Branches onto a tree and a grid", SessionCode, chips, Row(tree, grid), status);
    }

    private static Control BuildGraph()
    {
        var status = new Label { Text = "Drag a commit or one of its ref chips.", TextColor = ThemeColor.Muted };
        var graph = SampleGraph();
        graph.DragStarted += (_, e) =>
        {
            var row = graph.Rows[e.Row];
            if (e.Badge >= 0)
            {
                var name = row.Refs[e.Badge].Text;
                DragSession.Begin(
                    graph,
                    new DragData("demo/branch", name),
                    DragEffects.Move | DragEffects.Copy | DragEffects.Link,
                    name
                );
            }
            else
            {
                DragSession.Begin(
                    graph,
                    new DragData("demo/commit", row.ShortSha),
                    DragEffects.Copy | DragEffects.Link,
                    row.Subject
                );
            }
        };
        var tree = BranchTree.Create(drop => status.Text = drop);
        var grid = TaskGrid.Create(drop => status.Text = drop);
        // A focused native text box takes Ctrl and Shift, so the caption catches up only when the pointer moves.
        var focusProbe = new TextBox { Placeholder = "Click here, then drag and press Ctrl", Width = 280 };
        return Section("Commits and ref chips from a graph", GraphCode, graph, Row(tree, grid), focusProbe, status);
    }

    private static Control BuildFeedback()
    {
        var tree = BranchTree.Create(_ => { }, height: 140);
        tree.DropHighlightNode = tree.Nodes[1];
        var grid = TaskGrid.Create(_ => { }, height: 152);
        grid.DropHighlightIndex = 1;
        var graph = SampleGraph();
        graph.DropHighlightRow = 1;
        return Section("Drop feedback on a tree node, a grid row and a graph row", FeedbackCode, Row(tree, grid), graph);
    }

    private static CommitGraph SampleGraph()
    {
        (string Sha, string Subject, RefBadge[] Refs)[] commits =
        [
            ("4f1c2a9e", "feat(search): rank exact matches first", [new RefBadge("feature/search", RefBadgeKind.LocalBranch, 0)]),
            ("9b07de31", "fix(log): keep the real parents", [new RefBadge("develop", RefBadgeKind.CurrentBranch, 0)]),
            ("1e5f8c02", "docs: describe drag sessions", []),
            ("c3a94b7d", "chore: release 1.1", [new RefBadge("v1.1", RefBadgeKind.Tag, -1)]),
        ];
        var layout = LaneLayoutBuilder.Compute(
            commits.Select(
                (commit, i) => (commit.Sha, (IReadOnlyList<string>)(i + 1 < commits.Length ? [commits[i + 1].Sha] : []))
            )
        );
        var start = new DateTimeOffset(2026, 10, 5, 18, 0, 0, TimeSpan.FromHours(7));
        return new CommitGraph
        {
            Width = 580,
            Height = 92,
            Rows = commits
                .Select(
                    (commit, i) =>
                        new CommitGraphRow(
                            commit.Sha,
                            commit.Sha,
                            commit.Subject,
                            "Grace Hopper",
                            start.AddHours(-i),
                            layout[i],
                            commit.Refs,
                            IsHead: i == 1
                        )
                )
                .ToArray(),
        };
    }

    // A pill that starts a DragSession once the pointer moves 4 units with the button down.
    private sealed class DragChip(string branch) : Control
    {
        private const int Threshold = 4;
        private const int IconSize = 14;

        private int _pressX;
        private int _pressY;

        public override Size MeasureOverride(Size available)
        {
            var tokens = ThemeManager.Current;
            var text = ThemeRenderer.MeasureText(branch, tokens.FontSizeSm);
            return new Size(
                tokens.SpacingSm * 2 + IconSize + tokens.SpacingXs + (int)MathF.Ceiling(text.Width),
                tokens.ControlHeightSm
            );
        }

        protected override void OnPaintContent(IDrawingContext ctx, Rectangle contentArea)
        {
            var tokens = ThemeManager.Current;
            var fill = IsHovered ? tokens.Surface3 : tokens.Surface2;
            ctx.FillRoundedRectWithBorder(0, 0, Width, Height, tokens.RadiusMd, fill, tokens.Border);
            float iconY = (Height - IconSize) / 2f;
            ListBoxItemContext.DrawIcon(ctx, IconKind.GitBranch, tokens.SpacingSm, iconY, IconSize, tokens.ForegroundMuted);
            int textX = tokens.SpacingSm + IconSize + tokens.SpacingXs;
            ThemeRenderer.DrawText(
                ctx,
                branch,
                tokens.Foreground,
                textX,
                0,
                Width - textX - tokens.SpacingSm,
                Height,
                tokens.FontSizeSm,
                vAlign: 1
            );
        }

        protected override void OnMouseEnter()
        {
            base.OnMouseEnter();
            Invalidate();
        }

        protected override void OnMouseLeave()
        {
            base.OnMouseLeave();
            Invalidate();
        }

        protected override void OnMouseDown(MouseButton button, int x, int y)
        {
            _pressX = x;
            _pressY = y;
        }

        protected override void OnMouseMove(int x, int y)
        {
            if (IsPressed && !DragSession.IsActive && Math.Abs(x - _pressX) + Math.Abs(y - _pressY) > Threshold)
                DragSession.Begin(
                    this,
                    new DragData("demo/branch", branch),
                    DragEffects.Move | DragEffects.Copy | DragEffects.Link,
                    branch
                );
        }
    }

    private sealed class BranchTree : TreeView, IDropTarget
    {
        private Action<string> _dropped = _ => { };

        public static BranchTree Create(Action<string> dropped, int height = 180)
        {
            var tree = new BranchTree
            {
                Width = 240,
                Height = height,
                _dropped = dropped,
            };
            foreach (var name in new[] { "main", "develop", "feature/search", "hotfix/1.1.1" })
                tree.Nodes.Add(new TreeNode { Text = name, Icon = IconKind.GitBranch });
            tree.RefreshNodes();
            return tree;
        }

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
        {
            DropHighlightNode = data.Format is "demo/branch" or "demo/commit" ? NodeAt(position.X, position.Y) : null;
            return DropHighlightNode is null ? DragEffects.None : DragEffects.Move | DragEffects.Copy;
        }

        public void OnDragLeave() => DropHighlightNode = null;

        public void OnDrop(DragData data, Point position, DragEffects effect)
        {
            _dropped($"{data.Payload} onto branch {NodeAt(position.X, position.Y)?.Text} ({effect})");
            DropHighlightNode = null;
        }
    }

    private sealed class TaskGrid : DataGrid, IDropTarget
    {
        private sealed record WorkItem(string Key, string Title);

        private Action<string> _dropped = _ => { };

        public static TaskGrid Create(Action<string> dropped, int height = 180)
        {
            var grid = new TaskGrid
            {
                Width = 320,
                Height = height,
                _dropped = dropped,
            };
            grid.Columns.Add(
                new DataGridColumn
                {
                    Header = "Task",
                    Width = 80,
                    ValueGetter = o => ((WorkItem)o).Key,
                }
            );
            grid.Columns.Add(
                new DataGridColumn
                {
                    Header = "Title",
                    Flex = 1,
                    ValueGetter = o => ((WorkItem)o).Title,
                }
            );
            grid.ItemsSource = new List<object>
            {
                new WorkItem("SRC-12", "Sign in with a passkey"),
                new WorkItem("SRC-15", "Crash on empty repository"),
                new WorkItem("SRC-21", "Ship 1.2"),
            };
            return grid;
        }

        public DragEffects OnDragOver(DragData data, Point position, KeyModifiers modifiers)
        {
            DropHighlightIndex = data.Format is "demo/branch" or "demo/commit" ? RowIndexAt(position.X, position.Y) : -1;
            return DropHighlightIndex < 0 ? DragEffects.None : DragEffects.Link;
        }

        public void OnDragLeave() => DropHighlightIndex = -1;

        public void OnDrop(DragData data, Point position, DragEffects effect)
        {
            if (RowIndexAt(position.X, position.Y) is >= 0 and var row)
            {
                var item = (WorkItem)ItemsSource![row]!;
                _dropped($"{data.Payload} linked to {item.Key} ({effect})");
            }
            DropHighlightIndex = -1;
        }
    }
}
