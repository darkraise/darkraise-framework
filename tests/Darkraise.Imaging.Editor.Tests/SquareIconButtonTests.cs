using Darkraise.Imaging.Editor.Tests.Dialogs;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Controls.LayoutPrimitives;
using Darkraise.Win32UI.Layout;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests;

/// <summary>Owner ruling R4 (spec §4.2): every icon-only button the editor builds is square.</summary>
[Collection("ThemeManager")]
public sealed class SquareIconButtonTests
{
    public static TheoryData<string> Dialogs => DialogFixtures.All;

    [EditorFact]
    public async Task EveryIconOnlyButtonInTheWorkspaceIsSquare()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var view = workspace.CreateView();

        Assert.NotEmpty(IconOnly(view));
        AssertSquare("workspace", view);

        foreach (var id in Enum.GetValues<ToolId>())
        {
            if (!EditorFeatureMap.IsEnabled(id, EditorFeatures.All))
                continue;

            workspace.Tools.Select(id);

            var chip = DialogFixtures
                .Descendants(view)
                .OfType<Inline>()
                .SingleOrDefault(c => c.Name == ToolOptionsBarView.ToolChipName);
            Assert.NotNull(chip);
            Assert.Contains(chip.Children.OfType<Label>(), l => l.Text == ToolRailView.ToolNameFor(id));
            AssertSquare($"workspace/{id}", view);
        }
    }

    [EditorTheory]
    [MemberData(nameof(Dialogs))]
    public void EveryIconOnlyButtonInADialogIsSquare(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);

        AssertSquare(name, dialog);
    }

    [EditorFact]
    public void TheRuleReportsANonSquareIconButton()
    {
        var host = new Panel();
        host.Add(
            new Button
            {
                Icon = IconKind.Plus,
                Width = 40,
                Height = 24,
            }
        );
        host.Add(new Button { Icon = IconKind.Plus, Text = "Add" });

        Assert.Single(NonSquare(host));
    }

    [EditorFact]
    public void TheRuleReportsANonSquareIconToggleAndCustomIconButton_AndSkipsLabelledOnes()
    {
        var host = new Panel();
        var toggle = new Toggle
        {
            Icon = IconKind.Bold,
            Width = 40,
            Height = 24,
        };
        var custom = new Button
        {
            CustomIcon = EditorGlyphs.Dodge,
            Width = 40,
            Height = 24,
        };
        host.Add(toggle);
        host.Add(custom);
        host.Add(
            new Toggle
            {
                Icon = IconKind.Bold,
                Text = "Bold",
                Width = 40,
                Height = 24,
            }
        );
        host.Add(
            new Toggle
            {
                Icon = IconKind.Bold,
                Content = new Label { Text = "B" },
                Width = 40,
                Height = 24,
            }
        );
        host.Add(
            new Button
            {
                CustomIcon = EditorGlyphs.Dodge,
                Text = "Dodge",
                Width = 40,
                Height = 24,
            }
        );

        Assert.Equal(new Control[] { toggle, custom }, NonSquare(host).ToArray());
    }

    [EditorFact]
    public async Task TheScanReachesAHiddenTab_AndThePopoversBuiltOnOpen()
    {
        await using var h = new EditorTestHost();
        var workspace = h.AddWorkspace();
        var view = workspace.CreateView();
        // The Layers panel, whose footer holds icon-only buttons, is attached only while a document is open.
        await h.OpenAsync(MinimalHostTests.Fixture());
        workspace.Panels.LayersTabs!.Select(PanelRegionView.HistoryPanelId);

        Assert.False(workspace.Panels.LayersHost.Visible);
        Assert.Contains(IconOnly(view), c => IsUnder(c, workspace.Panels.LayersHost));
        AssertSquare("workspace with the History tab shown", view);

        var picker = BrushPickerView.Build(new BrushOptionsViewModel());
        using (picker.Attachment)
            AssertSquare("brush picker", picker.Root);

        var flyouts = new List<Popover>();
        var rail = ToolRailView.Build(workspace.Tools, null, flyouts.Add);
        using (rail.Subscription)
        {
            var grouped = workspace.Tools.Rail.Where(g => g.Variants.Length > 1).ToList();
            foreach (var group in grouped)
            {
                // One popover is re-filled per slot, so each content is scanned before the next slot replaces it.
                ToolRailView.RightClickSlotForTest(rail, group.Key);
                AssertSquare($"rail flyout {group.Key}", flyouts[^1].Content!);
            }
            Assert.Equal(grouped.Count, flyouts.Count);
        }
    }

    private static bool IsUnder(Control control, Control ancestor)
    {
        for (var c = control.Parent; c is not null; c = c.Parent)
            if (ReferenceEquals(c, ancestor))
                return true;
        return false;
    }

    private static void AssertSquare(string where, Control root)
    {
        var offenders = NonSquare(root).ToList();
        Assert.True(
            offenders.Count == 0,
            $"{where}: icon-only buttons must be square (R4): "
                + string.Join(
                    ", ",
                    offenders.Select(c => $"{c.GetType().Name} '{c.Name}' {Measured(c).Width}x{Measured(c).Height}")
                )
        );
    }

    internal static IEnumerable<Control> NonSquare(Control root) =>
        IconOnly(root).Where(c => Measured(c).Width != Measured(c).Height);

    internal static IEnumerable<Control> IconOnly(Control root) =>
        DialogFixtures
            .Descendants(root)
            .Prepend(root)
            .Where(c =>
                c switch
                {
                    Button b => string.IsNullOrEmpty(b.Text) && (b.Icon is not null || b.CustomIcon is not null),
                    Toggle t => string.IsNullOrEmpty(t.Text) && t.Icon is not null && t.Content is null,
                    _ => false,
                }
            );

    private static Size Measured(Control control) => control.Measure(new Size(1000, 1000));
}
