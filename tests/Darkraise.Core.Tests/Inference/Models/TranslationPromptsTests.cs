using Darkraise.Inference.Translation;
using Darkraise.Translation;

namespace Darkraise.Tests.Inference.Models;

public sealed class TranslationPromptsTests
{
    private static readonly TranslationInput Text = new(Languages.Russian, Languages.English, "Кошка спит.\nДождь идёт.");

    [Fact]
    public void HunYuan_gets_the_prompt_of_its_model_card() =>
        Assert.Equal(
            "Translate the following text into English. Note that you should only output the translated result without any "
                + "additional explanation:\n\nКошка спит.\nДождь идёт.",
            TranslationPrompts.HunYuan(Text, [])
        );

    [Fact]
    public void HunYuan_reads_the_terms_first() =>
        Assert.Equal(
            "Reference the following translations:\nкошка translates to cat\nдождь translates to rain\n\n"
                + "Translate the following text into English. Note that you must ONLY output the translated result without any "
                + "additional explanation:\n\nКошка спит.\nДождь идёт.",
            TranslationPrompts.HunYuan(Text, [new("кошка", "cat"), new("дождь", "rain")])
        );
}
