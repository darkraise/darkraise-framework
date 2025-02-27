namespace Darkraise.Translation;

public interface ITranslator
{
    ILanguageCodeMapper LanguageCodeMapper { get; }
    Task<TranslationResult> TranslateAsync(TranslationInput input, CancellationToken cancellationToken = default);
}
