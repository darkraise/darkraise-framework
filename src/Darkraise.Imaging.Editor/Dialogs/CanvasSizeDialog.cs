namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Imaging.Editor.Ports;

/// <summary>
/// The Canvas Size dialog (doc 08 §Canvas Size, FR-XFRM-03). Follows the split
/// <see cref="ImageSizeDialog"/> established: this file is the workflow that has nothing to do with a
/// control tree, and <c>CanvasSizeDialog.View.cs</c> builds the dialog around it.
/// </summary>
public static partial class CanvasSizeDialog
{
    /// <summary>
    /// Executes the single <see cref="Darkraise.Imaging.Transforms.Commands.ResizeCanvasCommand"/>
    /// <see cref="CanvasSizeViewModel.BuildCommand"/> returns. Unlike
    /// <see cref="ImageSizeDialog.ApplyAsync"/>, Canvas Size is always exactly one engine command — there
    /// is no separate PPI write — so there is no list to iterate.
    /// </summary>
    public static async Task ApplyAsync(
        CanvasSizeViewModel vm,
        ILayerEditPort edit,
        Action<string> report,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(edit);
        ArgumentNullException.ThrowIfNull(report);

        try
        {
            var result = await edit.ExecuteAsync(vm.BuildCommand(), ct).ConfigureAwait(true);
            if (!result.Succeeded)
                report(result.Failure?.Message ?? "The canvas size could not be changed.");
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // cancelled, not failed
        }
        catch (Exception ex)
        {
            report(ex.Message);
        }
    }
}
