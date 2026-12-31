using Darkraise.Browser.Model;
using Darkraise.Web.Networking;

namespace Darkraise.Tests.Browser;

[Trait("Category", "Webview")]
public sealed class ErrorTextTests
{
    [Theory]
    [InlineData(NetworkFailure.Offline, 0, "You are offline", "The page loads by itself when the connection is back.")]
    [InlineData(
        NetworkFailure.HostNotFound,
        0,
        "This site cannot be found",
        "There is no site called a.example. Check the address for typos."
    )]
    [InlineData(NetworkFailure.ConnectionFailed, 0, "This site cannot be reached", "a.example refused the connection.")]
    [InlineData(
        NetworkFailure.ConnectionLost,
        0,
        "The connection was lost",
        "The connection to a.example ended before the page had loaded."
    )]
    [InlineData(NetworkFailure.TimedOut, 0, "This site takes too long", "a.example did not answer in time.")]
    [InlineData(
        NetworkFailure.TooManyRedirects,
        0,
        "This page redirects in a loop",
        "a.example kept sending the browser from one address to another."
    )]
    [InlineData(
        NetworkFailure.NoEncryption,
        0,
        "This site has no secure connection",
        "a.example does not offer a secure connection that this browser supports."
    )]
    [InlineData(
        NetworkFailure.TooLarge,
        0,
        "This page is too large",
        "This page of a.example is larger than the browser can open."
    )]
    [InlineData(NetworkFailure.BadAnswer, 0, "This page cannot be read", "a.example sent something that is not a web page.")]
    [InlineData(
        NetworkFailure.RefusedAddress,
        0,
        "This address cannot be opened",
        "The browser does not open addresses of this kind."
    )]
    [InlineData(NetworkFailure.None, 404, "This page does not exist", "a.example has no page at this address (status 404).")]
    [InlineData(NetworkFailure.None, 403, "This page is not open to you", "a.example does not let you see it (status 403).")]
    [InlineData(NetworkFailure.None, 503, "This site has a problem", "a.example could not create the page (status 503).")]
    [InlineData(NetworkFailure.None, 418, "This page is empty", "a.example sent no page (status 418).")]
    public void Each_failure_has_its_sentence_and_can_be_tried_again(
        NetworkFailure failure,
        int status,
        string title,
        string sentence
    )
    {
        ErrorPage page = ErrorText.Of(new TabFailure("https://me:pw@a.example/x", failure, status));

        Assert.Equal((title, sentence, "https://a.example/x"), (page.Title, page.Sentence, page.Address));
        Assert.Equal([ErrorAction.TryAgain], page.Actions);
    }

    [Fact]
    public void Nothing_leads_past_a_bad_certificate()
    {
        ErrorPage page = ErrorText.Of(
            new TabFailure("https://a.example/", NetworkFailure.Certificate, Reason: "It expired on 2026-01-02.")
        );

        Assert.Equal(("This site's certificate is not trusted", "It expired on 2026-01-02."), (page.Title, page.Sentence));
        Assert.Equal([ErrorAction.GoBack], page.Actions);
    }

    [Fact]
    public void The_way_back_comes_before_the_one_into_the_local_network()
    {
        ErrorPage page = ErrorText.Of(new TabFailure("http://192.168.0.1/", NetworkFailure.RefusedLocalNetwork));

        Assert.Equal("A page led to your own network", page.Title);
        Assert.Equal([ErrorAction.GoBack, ErrorAction.OpenAnyway], page.Actions);
    }

    [Fact]
    public void A_file_and_a_long_name_have_a_sentence_too()
    {
        ErrorPage file = ErrorText.Of(new TabFailure("file:///C:/a%20b.html", NetworkFailure.None));
        ErrorPage site = ErrorText.Of(
            new TabFailure($"https://{new string('a', 60)}.{new string('b', 60)}.example/", NetworkFailure.TimedOut)
        );

        Assert.Equal(
            (
                "This file cannot be opened",
                "a b.html may have been moved, renamed or deleted, or the browser cannot show files of this kind."
            ),
            (file.Title, file.Sentence)
        );
        Assert.Equal($"…{new string('b', 60)}.example did not answer in time.", site.Sentence);
    }

    [Fact]
    public void Every_failure_has_a_page()
    {
        foreach (NetworkFailure failure in Enum.GetValues<NetworkFailure>())
        {
            ErrorPage page = ErrorText.Of(new TabFailure("", failure));
            Assert.NotEqual("", page.Title);
            Assert.NotEqual("", page.Sentence);
            Assert.NotEmpty(page.Actions);
        }
    }
}
