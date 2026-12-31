using Darkraise.Documents.Office.Spreadsheet;

namespace Darkraise.Tests.Documents.Office;

public sealed class NumberFormatTests
{
    [Theory]
    [InlineData("0", 2.5, "3")]
    [InlineData("0.00", 1.005, "1.01")]
    [InlineData("0.00", -0.5, "-0.50")]
    [InlineData("#.##", 0.5, ".5")]
    [InlineData("0.0#", 7, "7.0")]
    [InlineData("000-00", 12345, "123-45")]
    [InlineData("???.??", 4.5, "  4.5 ")]
    [InlineData("#,##0", 1234567, "1,234,567")]
    [InlineData("0,000", 12, "0,012")]
    [InlineData("0.0,,", 1234567, "1.2")]
    [InlineData("0.00%", 0.12345, "12.35%")]
    [InlineData("0.00E+00", 12345, "1.23E+04")]
    [InlineData("0.00E-00", 0.00012, "1.20E-04")]
    [InlineData("##0.0E+0", 12345, "12.3E+3")]
    [InlineData("# ?/?", 3.25, "3 1/4")]
    [InlineData("# ??/16", 0.5, "  8/16")]
    [InlineData("0/0", 1.5, "3/2")]
    [InlineData("#,##0.00_);(#,##0.00)", -12, "(12.00)")]
    [InlineData("#,##0.00_);(#,##0.00)", 12, "12.00 ")]
    [InlineData("0;-0;\"none\"", 0, "none")]
    [InlineData("[>=100]\"many\";[<0]\"few\";0", 5, "5")]
    [InlineData("[>=100]\"many\";[<0]\"few\";0", 250, "many")]
    [InlineData("[$€-407] #,##0", 5, "€ 5")]
    [InlineData("\\#0*x\"!\"", 5, "#5!")]
    [InlineData("General", 1234567.891, "1234567.891")]
    [InlineData("General", 0.1234567891234, "0.123456789")]
    [InlineData("General", 123456789012, "1.23457E+11")]
    [InlineData("General", 1e-7, "0.0000001")]
    [InlineData("General", 1.25e-12, "1.25E-12")]
    [InlineData("General \"kg\"", 2.5, "2.5 kg")]
    [InlineData("@", 2.5, "2.5")]
    public void A_number_is_shown_as_Excel_shows_it(string code, double value, string text) =>
        Assert.Equal(text, NumberFormat.Parse(code).Format(value));

    [Theory]
    [InlineData("yyyy-mm-dd", 45000, "2023-03-15")]
    [InlineData("d mmm yy", 45000, "15 Mar 23")]
    [InlineData("dddd, mmmm d", 45000, "Wednesday, March 15")]
    [InlineData("mmmmm", 45000, "M")]
    [InlineData("h:mm AM/PM", 0.75, "6:00 PM")]
    [InlineData("hh:mm:ss", 0.999999999, "00:00:00")]
    [InlineData("m:ss.00", 0.00012345, "0:10.67")]
    [InlineData("[h]:mm", 1.5, "36:00")]
    [InlineData("[mm]:ss", 0.5, "720:00")]
    [InlineData("yyyy-mm-dd", 60, "1900-02-29")]
    [InlineData("yyyy-mm-dd ddd", 1, "1900-01-01 Sun")]
    [InlineData("yyyy-mm-dd", 2958465, "9999-12-31")]
    [InlineData("yyyy-mm-dd", 2958466, "")]
    [InlineData("yyyy-mm-dd", -1, "")]
    public void A_date_is_shown_as_Excel_shows_it(string code, double value, string text)
    {
        NumberFormat format = NumberFormat.Parse(code);

        Assert.True(format.IsDate);
        Assert.Equal(text, format.Format(value));
    }

    [Fact]
    public void Old_Macs_count_from_another_day() =>
        Assert.Equal("1904-01-01", NumberFormat.Parse("yyyy-mm-dd").Format(0, uses1904: true));

    [Theory]
    [InlineData("0.00", "a", "a")]
    [InlineData("0;-0;0;\"<\"@\">\"", "a", "<a>")]
    [InlineData("@\"!\"", "a", "a!")]
    public void A_text_goes_where_the_format_says(string code, string value, string text) =>
        Assert.Equal(text, NumberFormat.Parse(code).Format(value));

    [Fact]
    public void Nonsense_is_shown_somehow()
    {
        var random = new Random(4);
        const string Signs = "0#?.,%/E+-@;[]\"\\_*ymdhsAPMGenral <>=$ ";
        for (int i = 0; i < 20_000; i++)
        {
            string code = string.Concat(Enumerable.Range(0, random.Next(1, 14)).Select(_ => Signs[random.Next(Signs.Length)]));
            NumberFormat format = NumberFormat.Parse(code);
            foreach (double value in (ReadOnlySpan<double>)[0, 1.5, -1e-300, 1e300, 45000.7, -45000.7])
                Assert.True(format.Format(value).Length < 5000);
            Assert.NotNull(format.Format("a"));
        }

        Assert.Throws<ArgumentException>(() => NumberFormat.Parse(new string('0', 2000)));
    }

    [Fact]
    public void A_format_does_not_repeat_a_text_beyond_what_a_cell_holds()
    {
        string text = new('a', 20_000);

        Assert.Equal(text, NumberFormat.Parse("@@@").Format(text));
        Assert.Equal("aa", NumberFormat.Parse("@@").Format("a"));
    }
}
