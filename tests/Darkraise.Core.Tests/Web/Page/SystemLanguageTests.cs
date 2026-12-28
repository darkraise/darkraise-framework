using Darkraise.Css;
using Darkraise.Tests.Web.Bindings;

namespace Darkraise.Tests.Web.Page;

// .NET reads and writes numbers in the system's language unless told not to; a page must be the same in every one.
[Trait("Category", "Webview")]
public sealed class SystemLanguageTests
{
    [Theory]
    [InlineData("x.tabIndex", "-3")]
    [InlineData("(x.focus(), document.activeElement.id)", "x")]
    [InlineData("new Intl.NumberFormat('en', { notation: 'scientific' }).format(0.05)", "5E-2")]
    [InlineData("new Intl.RelativeTimeFormat('en').format(-1234.5, 'day')", "1,234.5 days ago")]
    [InlineData("new Intl.DateTimeFormat('en', { timeZone: '+05:30', dateStyle: 'medium' }).format(-1e13)", "Feb 10, 1653")]
    [InlineData(
        "[-1.5, (-1.5).toFixed(2), 1e-7, (-1234.5).toLocaleString(), parseFloat('-1.5')].join(' ')",
        "-1.5 -1.50 1e-7 -1,234.5 -1.5"
    )]
    [InlineData("(x.style.marginLeft = '-1.5px', x.style.cssText)", "margin-left: -1.5px;")]
    [InlineData("(x.style.color = 'rgba(1, 2, 3, 0.5)', x.style.color)", "rgba(1, 2, 3, 0.5)")]
    [InlineData(
        "(() => { try { document.createElement('table').insertRow(-2); } catch (e) { return e.message; } })()",
        "Failed to execute 'insertRow' on 'HTMLTableElement': The index provided (-2) is less than -1."
    )]
    public void A_page_reads_and_writes_the_same_numbers(string expression, string expected) =>
        TestCulture.RunUnderGerman(() =>
        {
            using Scripted.Page page = Scripted.Open("<p id=x tabindex=-3>x</p>", "");
            Assert.Equal(expected, page.Eval(expression));
        });

    [Theory]
    [InlineData(":nth-child(-n-3)")]
    [InlineData(":nth-child(-5)")]
    public void A_selector_is_written_the_same(string selector) =>
        TestCulture.RunUnderGerman(() => Assert.Equal(selector, CssSelector.Parse(selector).ToString()));
}
