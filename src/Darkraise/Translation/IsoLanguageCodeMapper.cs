namespace Darkraise.Translation;

/// <summary>Two-letter codes of ISO 639-1.</summary>
public sealed class IsoLanguageCodeMapper : ILanguageCodeMapper
{
    /// <inheritdoc/>
    public string GetLanguageCode(Languages language) =>
        language switch
        {
            Languages.English => "en",
            Languages.Russian => "ru",
            Languages.Vietnamese => "vi",
            Languages.Chinese => "zh",
            Languages.Japanese => "ja",
            Languages.Korean => "ko",
            Languages.French => "fr",
            Languages.German => "de",
            _ => throw new ArgumentOutOfRangeException(nameof(language), language, "The language has no code here."),
        };
}
