namespace Darkraise.Imaging;

/// <summary>
/// Thrown by a <see cref="Formats.Dfp.DfpSaveOptions.WriteFlattened"/> callback to refuse the save with a
/// message a person can act on (modder-adoption spec §3.2). The save point does not move and the .dfp is
/// not written.
/// </summary>
public sealed class SaveRefusedException(string reason) : ImagingException(reason);
