using Darkraise.Imaging.Editor.Controls;
using Darkraise.Imaging.Editor.Dialogs;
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

    [Theory]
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
}
