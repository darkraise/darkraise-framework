using Darkraise.Imaging;

namespace Darkraise.Imaging.Editor.Dialogs;

using Darkraise.Imaging.Editor;

/// <summary>
/// FR-FILE-10's Export As dialog, including saved presets.
/// </summary>
public static partial class ExportAsDialog
{
    /// <summary>
    /// Runs one export from a configured view-model: pick a path, write, report. Separated from the view
    /// so every outcome — cancel, warnings, failure — is testable without a message loop.
    ///
    /// <para>
    /// The write itself is <see cref="ExportAsViewModel.ExportAsync"/>, which already builds the
    /// <c>ExportSettings</c> and, for a <c>CodecUnavailableException</c>, degrades to
    /// <see langword="false"/> with <see cref="ExportAsViewModel.Message"/> set rather than throwing. Any
    /// other failure (for instance a disk-full <see cref="IOException"/> from the destination) is not
    /// caught there and is caught here instead, so both failure shapes reach <paramref name="report"/>
    /// the same way.
    /// </para>
    /// </summary>
    public static Task<bool> ExportAsync(
        ExportAsViewModel vm,
        Func<string?, CancellationToken, Task<string?>> pickPath,
        Action<string> report,
        CancellationToken ct
    ) => ExportAsync(vm, pickPath, report, operations: null, ct);

    /// <inheritdoc cref="ExportAsync(ExportAsViewModel, Func{string?, CancellationToken, Task{string?}}, Action{string}, CancellationToken)"/>
    /// <param name="operations">Shows the export in the status bar's progress cell when it runs long (v0.32, B1).</param>
    /// <param name="vm">The Export As view-model the dialog edits.</param>
    /// <param name="pickPath">Asks for the destination path, given the suggested one, and returns null when cancelled.</param>
    /// <param name="report">Where a failure is reported.</param>
    /// <param name="ct">Cancels the dialog and any export it started.</param>
    public static async Task<bool> ExportAsync(
        ExportAsViewModel vm,
        Func<string?, CancellationToken, Task<string?>> pickPath,
        Action<string> report,
        OperationTracker? operations,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(vm);
        ArgumentNullException.ThrowIfNull(pickPath);
        ArgumentNullException.ThrowIfNull(report);

        string? path = await pickPath(DefaultFileName(vm), ct).ConfigureAwait(true);
        if (path is null)
            return false;

        try
        {
            // Begun short: the status cell shows only an export that runs past the reveal delay (v0.32, B1).
            using var scope = operations?.Begin("Exporting " + Path.GetFileName(path));
            bool wrote = await vm.ExportAsync(path, scope?.Progress, ct).ConfigureAwait(true);
            if (!wrote)
            {
                report($"Couldn't export \"{path}\": {vm.Message}");
                return false;
            }
            // vm.ExportAsync sets Message to the destination's first dropped-metadata warning (or ""
            // when there was none) — surface it rather than let a successful write imply everything the
            // settings asked for was honoured.
            if (vm.Message.Length > 0)
                report($"Exported \"{path}\", with notes: {vm.Message}");
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception ex)
        {
            report($"Couldn't export \"{path}\": {ex.Message}");
            return false;
        }
    }

    private static string DefaultFileName(ExportAsViewModel vm) => $"export{vm.SelectedOption.Extension}";
}
