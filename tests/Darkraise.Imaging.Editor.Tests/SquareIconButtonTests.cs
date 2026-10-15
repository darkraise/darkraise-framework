using Darkraise.Imaging.Editor.Tests.Dialogs;
using Darkraise.Win32UI.Controls;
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
        var view = h.AddWorkspace().CreateView();

        Assert.NotEmpty(IconOnly(view));
        AssertSquare("workspace", view);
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
