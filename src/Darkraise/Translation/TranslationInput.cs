namespace Darkraise.Translation;

public class TranslationInput(Languages sourceLang, Languages targetLang, string sourceText)
{
    public Languages SourceLanguage => sourceLang;
    public Languages TargetLanguage => targetLang;
    public string SourceText => sourceText;
}
