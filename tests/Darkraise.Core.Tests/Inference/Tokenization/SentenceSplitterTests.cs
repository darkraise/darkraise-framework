using Darkraise.Inference.Tokenization;

namespace Darkraise.Tests.Inference.Tokenization;

public sealed class SentenceSplitterTests
{
    // A bar stands where a sentence ends.
    [Theory]
    [InlineData("Он пришёл. Она ушла.", "Он пришёл.|Она ушла.")]
    [InlineData("Уже?! Да!!! Подождите… Иду", "Уже?!|Да!!!|Подождите…|Иду")]
    [InlineData("Wait... Now go. 12 men left.", "Wait...|Now go.|12 men left.")]
    [InlineData("«Стой!» Он встал. «Иди.» “Go.” (Нет.) Да.", "«Стой!»|Он встал.|«Иди.»|“Go.”|(Нет.)|Да.")]
    [InlineData("Он ушёл. — Кто? - Я.", "Он ушёл.|— Кто?|- Я.")]
    [InlineData("Награда ждёт. ⦃V0⦄ готов! ⦃T0⦄Да", "Награда ждёт.|⦃V0⦄ готов!|⦃T0⦄Да")]
    [InlineData("Ждём…\r\n\tПора.  Идём. ", "Ждём…|Пора.|Идём.")]
    [InlineData("Он сказал… и ушёл. потом", "Он сказал… и ушёл. потом")]
    [InlineData("См. Приложение, им. Ленина, ул. Мира, т. е. Москва", "См. Приложение, им. Ленина, ул. Мира, т. е. Москва")]
    [InlineData("А. С. Пушкин и J. R. Smith", "А. С. Пушкин и J. R. Smith")]
    [InlineData("Mr. Brown met Dr. White. They left.", "Mr. Brown met Dr. White.|They left.")]
    [InlineData("Дом (см.) Иванова. Он «и др.» Иванов", "Дом (см.) Иванова.|Он «и др.» Иванов")]
    [InlineData("See No. 5 here. He said no. Then left", "See No. 5 here.|He said no.|Then left")]
    [InlineData("1. Вступление 2. Глава в 1990. Конец", "1. Вступление 2. Глава в 1990. Конец")]
    [InlineData("В 1990! Да. Скидка 50%. Да", "В 1990!|Да.|Скидка 50%.|Да")]
    [InlineData("I don't. He won’t. Кто-то. Ok.", "I don't.|He won’t.|Кто-то.|Ok.")]
    [InlineData("Весь Т4. Да", "Весь Т4.|Да")]
    [InlineData("Сайт example.com и v1.2.Beta", "Сайт example.com и v1.2.Beta")]
    [InlineData("  ...  ", "...")]
    [InlineData("   ", "")]
    [InlineData("", "")]
    public void Split_EndsASentenceOnlyWhereOneEnds(string text, string sentences)
    {
        Assert.Equal(sentences, string.Join('|', SentenceSplitter.Split(text).Select(range => text[range])));
    }

    [Fact]
    public void Split_LeavesOutOnlyWhiteSpace()
    {
        Random random = new(11);
        for (int round = 0; round < 500; round++)
        {
            string text = string.Concat(Enumerable.Range(0, 60).Select(_ => "аБв.!… \n»«⦃1-"[random.Next(13)]));
            int done = 0;
            foreach (Range range in SentenceSplitter.Split(text))
            {
                Assert.True(string.IsNullOrWhiteSpace(text[done..range.Start.Value]));
                Assert.NotEqual("", text[range]);
                Assert.Equal(text[range].Trim(), text[range]);
                done = range.End.Value;
            }

            Assert.True(string.IsNullOrWhiteSpace(text[done..]));
        }
    }
}
