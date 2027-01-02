using System.Text;
using Darkraise.Translation;

namespace Darkraise.Inference.Translation;

/// <summary>Prompts that translation models were trained with, for <see cref="ChatTranslatorOptions.Prompt"/>.</summary>
public static class TranslationPrompts
{
    /// <summary>The prompt of Tencent's HunYuan-MT models, such as Hy-MT3, as their model card gives it.</summary>
    /// <param name="input">The text and its languages.</param>
    /// <param name="terms">The terms of the text whose translation is fixed.</param>
    /// <returns>The whole message of the user.</returns>
    public static string HunYuan(TranslationInput input, IReadOnlyList<GlossaryTerm> terms)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(terms);
        StringBuilder prompt = new();
        if (terms.Count > 0)
        {
            prompt.Append("Reference the following translations:\n");
            foreach (GlossaryTerm term in terms)
                prompt.Append(term.Source).Append(" translates to ").Append(term.Target).Append('\n');
            prompt.Append('\n');
        }

        return prompt
            .Append("Translate the following text into ")
            .Append(input.TargetLanguage)
            .Append(". Note that you ")
            .Append(terms.Count > 0 ? "must ONLY" : "should only")
            .Append(" output the translated result without any additional explanation:\n\n")
            .Append(input.SourceText)
            .ToString();
    }
}
