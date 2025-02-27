using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Darkraise.Translation;

public class TranslationResult(
    Languages sourceLang,
    Languages targetLang,
    string sourceText,
    string? targetText,
    string? error = null
)
{
    public Languages SourceLanguage => sourceLang;
    public Languages TargetLanguage => targetLang;
    public string SourceText { get; set; } = sourceText;
    public string? TargetText { get; set; } = targetText;
    public string? Error { get; set; } = error;
    public bool IsSuccessful => Error == null;
}
