namespace Darkraise.Imaging.Formats;

/// <summary>A document format the engine opens or saves outside the image codec registry.</summary>
/// <param name="Id">The format id.</param>
/// <param name="Extensions">The lower-case extensions with their dot.</param>
/// <param name="CanOpen">Whether a document opens from it.</param>
/// <param name="CanSave">Whether a document saves to it.</param>
public sealed record DocumentFormatInfo(string Id, IReadOnlyList<string> Extensions, bool CanOpen, bool CanSave);

/// <summary>The document formats: the app's own DFP and Photoshop PSD.</summary>
public static class DocumentFormats
{
    /// <summary>Every document format, DFP first.</summary>
    public static IReadOnlyList<DocumentFormatInfo> All { get; } =
    [
        new DocumentFormatInfo("dfp", [".dfp"], CanOpen: true, CanSave: true),
        new DocumentFormatInfo("psd", [".psd"], CanOpen: true, CanSave: false),
    ];
}
