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

    [Fact]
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

    [Theory]
    [MemberData(nameof(Dialogs))]
    public void EveryIconOnlyButtonInADialogIsSquare(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);

        AssertSquare(name, dialog);
    }

    [Fact]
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
