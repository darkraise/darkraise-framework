namespace Darkraise.Inference.Translation;

/// <summary>A translation, or why there is none.</summary>
/// <param name="Text">
/// The translation; null when there is none. It has every tag and value of its text, but a number, or a sign that the vocabulary of
/// the model lacks, can be missing when a second try with it as a value fails too or the model knows no markers.
/// </param>
/// <param name="Error">What failed, for the user; null when nothing did.</param>
/// <param name="Score">
/// The mean log-probability of a token; useful to list the least certain translations first.
/// </param>
/// <param name="WasSplit">Whether the text was translated in parts, because it was too long or failed as a whole.</param>
public sealed record MarianTranslation(string? Text, string? Error, double Score, bool WasSplit);
