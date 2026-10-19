using System.Net;
using System.Text;
using Darkraise.Win32UI.AutomationApp.Ocr;
using Darkraise.Win32UI.AutomationApp.Ocr.Uploaders;

namespace Darkraise.Win32UI.Tests.Automation;

public partial class AzureVisionEngineTests
{
    [Fact]
    public void Recognize_SendsTheUploadedUrlAsAJsonBody()
    {
        var handler = new CapturingHandler();
        using var client = new HttpClient(handler);
        var engine = new DarkraiseAzureVisionEngine(
            "https://vision.example/",
            "key",
            new FixedUploader("https://img.example/a\"b\\c.png"),
            client
        );

        var words = engine.Recognize([1, 2, 3], 1.0);

        Assert.Empty(words);
        Assert.Equal("{\"url\":\"https://img.example/a\\u0022b\\\\c.png\"}", handler.Body);
        Assert.Equal("application/json", handler.MediaType);
    }

    private sealed class FixedUploader(string url) : IImageUploader
    {
        public Task<string> UploadAsync(string base64Image) => Task.FromResult(url);
    }

    private sealed class CapturingHandler : HttpMessageHandler
    {
        public string? Body { get; private set; }

        public string? MediaType { get; private set; }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Body = request.Content!.ReadAsStringAsync(cancellationToken).GetAwaiter().GetResult();
            MediaType = request.Content.Headers.ContentType?.MediaType;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json"),
            };
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));
    }
}
