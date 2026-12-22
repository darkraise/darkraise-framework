namespace Darkraise.Tests.Web.Bindings;

// Storage and the clipboard's members. Each row's answer is Chrome 150's for the same page, an exception as "!Name: message".
[Trait("Category", "Webview")]
public sealed partial class ElementServiceTests
{
    [Theory]
    [InlineData(
        "[localStorage.getItem('zz'), localStorage.zz, (localStorage.setItem('zz', 5), localStorage.zz), localStorage.length, localStorage.key(0), localStorage.key(5)].join('|')",
        "||5|1|zz|"
    )]
    [InlineData(
        "(localStorage.setItem('zz', 5), localStorage.yy = {}, [Object.keys(localStorage).sort(), localStorage.yy, delete localStorage.zz, 'zz' in localStorage, localStorage.getItem('zz')].join('|'))",
        "yy,zz|[object Object]|true|false|"
    )]
    [InlineData("(localStorage.clear(), JSON.stringify(localStorage) + localStorage.length)", "{}0")]
    [InlineData("(localStorage.setItem('getItem', 'x'), typeof localStorage.getItem)", "function")]
    [InlineData(
        "localStorage.setItem('big', 'x'.repeat(6e6))",
        "!QuotaExceededError: Failed to execute 'setItem' on 'Storage': Setting the value of 'big' exceeded the quota."
    )]
    [InlineData(
        "localStorage.setItem('a')",
        "!TypeError: Failed to execute 'setItem' on 'Storage': 2 arguments required, but only 1 present."
    )]
    [InlineData("navigator.clipboard.writeText.name + typeof navigator.userAgent + navigator.language", "writeTextstringen-US")]
    [InlineData("document.execCommand('bold')", "false")]
    public void Members_answer_as_chromes_do(string source, string expected)
    {
        using Scripted.Page page = ElementPages.Open();
        Assert.Equal(expected, ElementPages.Answer(page, source));
    }
}
