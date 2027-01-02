using Darkraise.Translation;

namespace Darkraise.Tests.Translation;

public sealed class IsoLanguageCodeMapperTests
{
    [Fact]
    public void Every_language_has_its_code()
    {
        var mapper = new IsoLanguageCodeMapper();

        var codes = Enum.GetValues<Languages>().Select(mapper.GetLanguageCode);

        Assert.Equal(["en", "ru", "vi", "zh", "ja", "ko", "fr", "de"], codes);
    }

    [Fact]
    public void A_number_that_is_no_language_is_refused()
    {
        var mapper = new IsoLanguageCodeMapper();

        Assert.Throws<ArgumentOutOfRangeException>(() => mapper.GetLanguageCode((Languages)99));
    }
}
