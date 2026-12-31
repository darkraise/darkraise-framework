using Darkraise.Games.SpaceRanger.Res.Formats.Qmm;

namespace Darkraise.Games.SpaceRanger.Translation;

/// <summary>The translated quest, and the texts that stayed as they were or need a look.</summary>
/// <param name="Data">The quest as a <c>.qmm</c> file, also when it was read from a <c>.qm</c> file.</param>
/// <param name="Problems">The texts to look at, in the order of the file; one that stands at several places is there for each.</param>
public sealed record QuestTranslation(byte[] Data, IReadOnlyList<QuestTextProblem> Problems);

/// <summary>A text of a quest that was not translated, or whose translation may be bad.</summary>
/// <param name="Address">Where the text is in <see cref="QuestTranslation.Data"/>.</param>
/// <param name="Source">The text before the translation.</param>
/// <param name="Translation">What the quest has now; null when the text stayed as it was.</param>
/// <param name="Reasons">What went wrong or looks wrong, a sentence for each.</param>
public sealed record QuestTextProblem(QmmTextAddress Address, string Source, string? Translation, IReadOnlyList<string> Reasons);
