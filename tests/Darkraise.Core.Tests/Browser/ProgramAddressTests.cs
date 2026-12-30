using Darkraise.Browser.Model;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class ProgramAddressTests
{
    [Theory]
    [InlineData("MailTo:me@example.com?subject=a%20b&body=c", "mailto", "mailto:me@example.com?subject=a%20b&body=c")]
    [InlineData("tel:+49-(30)-1", "tel", "tel:+49-(30)-1")]
    [InlineData("steam://run/1", "steam", "steam://run/1")]
    [InlineData("x:y", null, null)]
    [InlineData(
        "vscode:a\" --run 'b' \\\\s <c>[d]{e}|^`",
        "vscode",
        "vscode:a%22%20--run%20%27b%27%20%5C%5Cs%20%3Cc%3E%5Bd%5D%7Be%7D%7C%5E%60"
    )]
    [InlineData("app:%PATH%25%4", "app", "app:%25PATH%25%254")]
    [InlineData("app:ü😀", "app", "app:%C3%BC%F0%9F%98%80")]
    public void The_system_gets_an_address_that_no_command_line_misreads(string location, string? scheme, string? address) =>
        Assert.Equal(scheme is null ? null : new ProgramAddress(scheme, address!), ProgramAddress.Read(location));

    [Theory]
    [InlineData("https://example.com/")]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:,x")]
    [InlineData("file:///C:/Windows/notepad.exe")]
    [InlineData(@"C:\Windows\notepad.exe")]
    [InlineData(@"\\server\a.exe")]
    [InlineData("/bin/sh")]
    [InlineData("ms-msdt:/id PCWDiagnostic")]
    [InlineData("ms-officecmd:{}")]
    [InlineData("ms-word:ofe|u|https://evil.example/a.docx")]
    [InlineData("search-ms:query=a&crumb=location:\\\\evil.example\\s")]
    [InlineData("SHELL:startup")]
    [InlineData("vbscript:x")]
    [InlineData("ldap://evil.example/")]
    [InlineData("a b:c")]
    [InlineData("1a:c")]
    [InlineData("app:a\nb")]
    [InlineData("app:a\0b")]
    [InlineData("app:\uD800")]
    [InlineData("")]
    [InlineData(":x")]
    [InlineData("notes.txt")]
    public void The_system_never_gets_this(string location) => Assert.Null(ProgramAddress.Read(location));

    [Fact]
    public void An_address_that_is_too_long_for_the_system_is_none()
    {
        Assert.NotNull(ProgramAddress.Read("mailto:" + new string('a', 2041)));
        Assert.Null(ProgramAddress.Read("mailto:" + new string('a', 2042)));
        Assert.Null(ProgramAddress.Read("mailto:" + new string('ü', 1000)));
    }
}
