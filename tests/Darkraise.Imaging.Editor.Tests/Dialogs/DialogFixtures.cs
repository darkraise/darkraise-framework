using Darkraise.Imaging.Editor.Dialogs;
using Darkraise.Imaging.Editor.Panels;
using Darkraise.Imaging.Editor.Testing.Fakes;
using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;
using Xunit;

namespace Darkraise.Imaging.Editor.Tests.Dialogs;

/// <summary>
/// Opens each editor dialog through the same static entry point the Surfaces demo page uses, on a window that is
/// never shown. Three of them build a private <see cref="ModalDialog"/> subclass, so the dialog is read back as
/// assignable rather than as the exact type.
/// </summary>
internal static class DialogFixtures
{
    internal static readonly string[] Names =
    [
        "Image Size",
        "Canvas Size",
        "Export As",
        "New Document",
        "Fill",
        "Rotate Canvas",
        "Gradient Editor",
        "Text Prompt",
    ];

    internal static TheoryData<string> All => new(Names);

    internal static ModalDialog Open(Window window, string name)
    {
        _ = Show(window, name, TestContext.Current.CancellationToken);
        return Assert.IsAssignableFrom<ModalDialog>(window.Children[^1]);
    }

    private static Task Show(Window window, string name, CancellationToken ct) =>
        name switch
        {
            "Image Size" => ImageSizeDialog.ShowAsync(
                window,
                new ImageSizeViewModel(800, 600, 72),
                new FakeLayerEditPort(),
                _ => { },
                ct
            ),
            "Canvas Size" => CanvasSizeDialog.ShowAsync(
                window,
                new CanvasSizeViewModel(800, 600),
                new FakeLayerEditPort(),
                _ => { },
                ct
            ),
            "Export As" => ExportAsDialog.ShowAsync(
                window,
                new ExportAsViewModel(new FakeExportPort(), 1_000_000, delay: (_, _) => Task.CompletedTask),
                (_, _) => Task.FromResult<string?>(null),
                _ => { },
                ct: ct
            ),
            "New Document" => NewDocumentDialog.ShowAsync(window, new NewDocumentViewModel(null, null), ct),
            "Fill" => FillDialog.AskAsync(window, true, false, ct),
            "Rotate Canvas" => RotateArbitraryDialog.AskAsync(window, ct),
            "Gradient Editor" => GradientEditorDialog.EditAsync(
                window,
                new GradientStopModel(new ColorRgba(255, 0, 0, 255), new ColorRgba(0, 0, 255, 255)),
                ct
            ),
            "Text Prompt" => TextPromptDialog.ShowAsync(
                window,
                new TextPromptDialogViewModel("Save Preset", "Name", "", _ => null)
            ),
            _ => throw new ArgumentOutOfRangeException(nameof(name), name, null),
        };

    internal static IEnumerable<Control> Descendants(Control root)
    {
        if (root is not ContainerControl container)
            yield break;
        foreach (var child in container.Children)
        {
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }
}
