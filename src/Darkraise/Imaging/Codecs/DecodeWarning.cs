namespace Darkraise.Imaging.Codecs;

/// <summary>A recovery a decode made from damaged or incomplete data.</summary>
/// <param name="Code">The stable code, such as <c>jpeg.truncated</c> or <c>jpeg.corrupt-data</c>.</param>
/// <param name="Message">What was recovered from, for a person to read.</param>
public sealed record DecodeWarning(string Code, string Message);
