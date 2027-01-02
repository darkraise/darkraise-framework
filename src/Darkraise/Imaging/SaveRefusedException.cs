namespace Darkraise.Imaging;

/// <summary>
/// Refuses a save with a message a person can act on. A <see cref="Formats.Dfp.DfpSaveOptions.WriteFlattened"/> callback
/// throws it, and the engine does for a document whose <c>.dfp</c> would be over a limit that its reader holds a file to
/// (<see cref="Formats.Hardening.FormatCaps"/>), so that it could not be opened again. The save point does not move and
/// the file at the path stays as it was.
/// </summary>
public sealed class SaveRefusedException(string reason) : ImagingException(reason);
