using System.Text.RegularExpressions;
using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Input;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Editor.Tests.Tools;
using Darkraise.Imaging.Editor.Tools;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>
/// The consistency rules every editor dialog follows: a number field is a stepped <see cref="ValueField"/>, and an
/// input fills the field column unless it shares a row through <see cref="FormLayout.Pair"/>.
/// </summary>
[Collection("ThemeManager")]
public sealed partial class EditorSurfaceConsistencyTests
{
    public static TheoryData<string> Dialogs => DialogFixtures.All;

    private static readonly Type[] InputKinds =
    [
        typeof(NumberInput),
        typeof(TextBox),
        typeof(ComboBox),
        typeof(ColorPicker),
        typeof(AngleSlider),
    ];

    [EditorTheory]
    [MemberData(nameof(Dialogs))]
    public void EveryNumberIsASteppedValueFieldAndNoInputSetsItsOwnWidth(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);
        AssertInputs(name, dialog);

        // Export As builds a different options pane per format: every one is checked.
        if (name == "Export As")
        {
            var format = (ComboBox)
                DialogFixtures.Descendants(dialog.Content!).OfType<Field>().Single(f => f.Label == "Format").Input!;
            for (int i = 0; i < format.Items.Count; i++)
            {
                format.SelectedIndex = i;
                AssertInputs($"{name} ({format.Items[i]})", dialog);
            }
        }
    }

    private static void AssertInputs(string where, ModalDialog dialog)
    {
        int checkedInputs = 0;
        foreach (var field in DialogFixtures.Descendants(dialog.Content!).Prepend(dialog.Content!).OfType<Field>())
        {
            if (field.Input is null)
                continue;
            foreach (var (input, inPair) in Inputs(field.Input, inPair: false))
            {
                checkedInputs++;
                if (input is NumberInput number)
                    Assert.True(
                        number is ValueField { ShowStepper: true },
                        $"{where}: '{field.Label}' is a {number.GetType().Name} with ShowStepper {number.ShowStepper}"
                    );
                if (!inPair)
                    Assert.False(
                        input.HasExplicitWidth,
                        $"{where}: '{field.Label}' sets its {input.GetType().Name} {input.Width} px wide outside a pair"
                    );
            }
        }
        Assert.True(checkedInputs > 0, $"{where}: no input was found to check");
    }

    // Inputs are leaves: a NumberInput's own stepper and a ColorPicker's parts carry fixed widths of their own.
    private static IEnumerable<(Control Input, bool InPair)> Inputs(Control control, bool inPair)
    {
        if (InputKinds.Any(kind => kind.IsInstanceOfType(control)))
        {
            yield return (control, inPair);
            yield break;
        }
        if (control is not ContainerControl container)
            yield break;
        bool pair = inPair || control.Name == FormLayout.PairName;
        foreach (var child in container.Children)
        foreach (var found in Inputs(child, pair))
            yield return found;
    }

    [GeneratedRegex(@"\((?:%|px|pt|ppi|°|degrees?|rrggbb|in|cm)\)", RegexOptions.IgnoreCase)]
    private static partial Regex BracketedUnit();

    [EditorTheory]
    [MemberData(nameof(Dialogs))]
    public void NoDialogStringSaysColourOrBracketsAUnit(string name)
    {
        using var window = new Window();
        var dialog = DialogFixtures.Open(window, name);

        AssertStrings(name, dialog);
    }

    [EditorFact]
    public void NoStripStringSaysColourOrBracketsAUnit()
    {
        var manager = new ToolManager(new CommandDispatcher(), ToolContextTests.EmptyContext());
        manager.Attach();
        var bar = ToolOptionsBarView.Build(manager, fonts: new FakeFontCatalog("Arial"), editGradient: _ => { });

        foreach (var id in Enum.GetValues<ToolId>())
        {
            manager.Select(id);
            AssertStrings($"the {id} strip", bar.Root);
        }
    }

    [EditorFact]
    public async Task NoPanelStringSaysColourOrBracketsAUnit()
    {
        await using var host = new EditorTestHost();
        var workspace = host.AddWorkspace();

        int seen = AssertStrings("the panels", workspace.Panels.Groups);
        Assert.True(seen > 0, "the panels: no visible string was found to check");
    }

    [EditorFact]
    public void TheSurroundColorDialog_SaysColorAndBracketsNoUnit()
    {
        using var window = new Window();
        _ = Darkraise.Imaging.Editor.Canvas.CanvasSurroundMenu.PickCustomAsync(
            window,
            new Darkraise.Win32UI.Graphics.Color(0x80, 0x80, 0x80)
        );
        var dialog = Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);

        // The title is painted by the dialog, not held as a child, so the walk below never reads it.
        Assert.DoesNotContain("colour", dialog.Title, StringComparison.OrdinalIgnoreCase);
        AssertStrings("Surround Color", dialog);
        var strings = VisibleStrings(dialog).ToList();
        Assert.Contains("OK", strings);
        Assert.Contains("Cancel", strings);
    }

    private static int AssertStrings(string where, Control root)
    {
        int seen = 0;
        foreach (var text in VisibleStrings(root))
        {
            seen++;
            Assert.DoesNotContain("colour", text, StringComparison.OrdinalIgnoreCase);
            Assert.False(BracketedUnit().IsMatch(text), $"{where}: '{text}' carries its unit in brackets");
        }

        return seen;
    }

    private static IEnumerable<string> VisibleStrings(Control root)
    {
        foreach (var control in DialogFixtures.Descendants(root).Prepend(root))
        {
            switch (control)
            {
                case Field field:
                    yield return field.Label;
                    break;
                case Label label:
                    yield return label.Text;
                    break;
                case CheckBox box:
                    yield return box.Text;
                    break;
                case Button button:
                    yield return button.Text;
                    break;
                case ComboBox combo:
                    foreach (var item in combo.Items)
                        yield return item;
                    break;
                case SegmentedControl segmented:
                    foreach (var item in segmented.Items)
                        yield return item;
                    break;
            }
        }
    }
}
