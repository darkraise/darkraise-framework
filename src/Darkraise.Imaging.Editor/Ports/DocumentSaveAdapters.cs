using Darkraise.Imaging;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Dfp;

namespace Darkraise.Imaging.Editor.Ports;

/// <summary>
/// Wraps <c>DocumentManager.SaveAsync</c> (Formats/DocumentManager.Save.cs:14). The one place a save
/// fault becomes a message a person can act on.
/// </summary>
public sealed class DocumentSavePort(DocumentManager manager, Document document) : IDocumentSavePort
{
    private readonly DocumentManager _manager = manager ?? throw new ArgumentNullException(nameof(manager));
    private readonly Document _document = document ?? throw new ArgumentNullException(nameof(document));

    public Task<SaveOutcome> SaveAsync(
        string path,
        IProgress<OperationProgress>? progress = null,
        CancellationToken ct = default
    ) => SaveCoreAsync(path, options: null, progress, ct);

    public Task<SaveOutcome> SaveAsync(
        string path,
        DfpSaveOptions options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        ArgumentNullException.ThrowIfNull(options);
        return SaveCoreAsync(path, options, progress, ct);
    }

    private async Task<SaveOutcome> SaveCoreAsync(
        string path,
        DfpSaveOptions? options,
        IProgress<OperationProgress>? progress,
        CancellationToken ct
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            var result = await _manager.SaveAsync(_document, path, options, progress, ct).ConfigureAwait(true);
            return SaveOutcome.Saved(result.BytesWritten);
        }
        catch (OperationCanceledException)
        {
            // Deliberately NOT a refusal: see SaveOutcome's remarks.
            return SaveOutcome.Cancelled();
        }
        catch (SaveRefusedException ex)
        {
            // The host's own WriteFlattened callback declined, with the message it chose (D-MA10).
            return SaveOutcome.Refused(ex.Message);
        }
        catch (IOException ex)
        {
            return SaveOutcome.Refused(ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return SaveOutcome.Refused(ex.Message);
        }
        catch (FileFormatException ex)
        {
            return SaveOutcome.Refused(ex.Message);
        }
        // Every other exception propagates. The catches name their types rather than a common base for
        // the reason DocumentPaintAdapters.cs:34-38 records: an unrelated engine fault must surface as
        // a defect instead of being downgraded to a dismissable message.
    }
}
