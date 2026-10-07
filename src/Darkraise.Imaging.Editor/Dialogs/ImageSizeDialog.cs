namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The Image Size dialog (doc 08 §Image Size &amp; resamplers). Follows the split
/// <see cref="ExportAsDialog"/> established: this file is the workflow that has nothing to do with a
/// control tree, and <c>ImageSizeDialog.View.cs</c> builds the dialog around it.
/// </summary>
public static partial class ImageSizeDialog
{
    /// <summary>
    /// Executes every command <see cref="ImageSizeViewModel.BuildCommands"/> returns, in order.
    ///
    /// <para>A combined pixel-and-PPI edit is TWO independent engine commands — the engine has no
    /// composite for "resize and set PPI in one step" — so this runs one call per command in the
    /// returned list rather than only the first, which is what keeps an accepted resolution change from
    /// being silently discarded underneath a pixel resize. Every command runs regardless of how the one
    /// before it came out: a refusal or an unexpected exception is reported and the loop continues,
    /// since the two commands are independent writes against the document's current revision, not a
    /// chain where the second depends on the first having succeeded.</para>
    ///
    /// <para>Separated from the view so the sequence is testable without a message loop, mirroring
    /// <see cref="ExportAsDialog.ExportAsync(ExportAsViewModel, Func{string?, CancellationToken, Task{string?}}, Action{string}, CancellationToken)"/>.</para>
    /// </summary>
    public static async Task ApplyAsync(ImageSizeViewModel vm, ILayerEditPort edit, Action<string> report, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(report);

        foreach (var command in vm.BuildCommands())
        {
            try
            {
                var result = await edit.ExecuteAsync(command, ct).ConfigureAwait(true);
                if (!result.Succeeded)
                    report(result.Failure?.Message ?? "The image size could not be changed.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return; // cancelled, not failed — do not attempt the remaining commands
            }
            catch (Exception ex)
            {
                report(ex.Message);
            }
        }
    }
}
