using Darkraise.Translation;

namespace Darkraise.Games.SpaceRanger.Translation;

/// <summary>Settings of a <see cref="QuestTranslator"/>, which reads them once, when it is made.</summary>
public sealed class QuestTranslatorOptions
{
    /// <summary>The language of the quest.</summary>
    public Languages Source { get; set; } = Languages.Russian;

    /// <summary>The language to translate to.</summary>
    public Languages Target { get; set; } = Languages.English;

    /// <summary>The most texts that the translator has at the same time.</summary>
    public int MaxParallel { get; set; } = 32;
}
