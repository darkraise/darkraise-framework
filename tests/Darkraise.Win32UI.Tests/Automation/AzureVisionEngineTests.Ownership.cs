using System.Net;
using System.Net.Http.Headers;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using Darkraise.Win32UI.Automation;
using Darkraise.Win32UI.AutomationApp.Ocr;

namespace Darkraise.Win32UI.Tests.Automation;

public partial class AzureVisionEngineTests
{
    [Theory]
    [InlineData("success", false)]
    [InlineData("success", true)]
    [InlineData("status", false)]
    [InlineData("status", true)]
    [InlineData("json", false)]
    [InlineData("json", true)]
    [InlineData("polygon", false)]
    [InlineData("polygon", true)]
    [InlineData("transport", false)]
    [InlineData("transport", true)]
    public void Recognize_DisposesEveryOwnerAndPreservesTheFirstFailure(string mode, bool throwingCleanup)
    {
        var responseFailure = new IOException("Response cleanup failed.");
        var requestFailure = new IOException("Request cleanup failed.");
        var handler = new OwnershipHandler(
            mode,
            throwingCleanup ? requestFailure : null,
            throwingCleanup ? responseFailure : null
        );
        using var client = new HttpClient(handler);
        var engine = new DarkraiseAzureVisionEngine(
            "https://vision.example/",
            "key",
            new FixedUploader("https://image.example/image.png"),
            client
        );

        var failure = Record.Exception(() => engine.Recognize([1, 2], 1));

        switch (mode)
        {
            case "success":
                if (throwingCleanup)
                    Assert.Same(responseFailure, failure);
                else
                    Assert.Null(failure);
                break;
            case "status":
                Assert.Contains("BadRequest", Assert.IsType<AutomationException>(failure).Message);
                break;
            case "json":
                Assert.IsAssignableFrom<JsonException>(failure);
                break;
            case "polygon":
                Assert.IsType<ArgumentException>(failure);
                break;
            case "transport":
                Assert.Same(handler.TransportFailure, failure);
                Assert.Contains(nameof(OwnershipHandler.ThrowTransport), failure!.StackTrace);
                break;
        }
        AssertOwnersDisposed(handler);
    }

    [Fact]
    public void DefaultTransport_RecyclesPooledConnectionsSoDnsChangesApply()
    {
        using var handler = DarkraiseAzureVisionEngine.CreateDefaultHandler();

        Assert.NotEqual(Timeout.InfiniteTimeSpan, handler.PooledConnectionLifetime);
        Assert.InRange(handler.PooledConnectionLifetime, TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5));
    }

    [Fact]
    public void Recognize_KeepsTheBorrowedClientUsableForSubsequentCalls()
    {
        var handler = new OwnershipHandler("success");
        using var client = new HttpClient(handler);
        var engine = new DarkraiseAzureVisionEngine(
            "https://vision.example/",
            "key",
            new FixedUploader("https://image.example/image.png"),
            client
        );

        Assert.Empty(engine.Recognize([1], 1));
        Assert.Empty(engine.Recognize([2], 1));

        Assert.Equal(2, handler.Requests.Count);
        AssertOwnersDisposed(handler);
    }

    private static void AssertOwnersDisposed(OwnershipHandler handler)
    {
        Assert.All(handler.RequestContents, content => Assert.Equal(1, content.DisposeCount));
        Assert.All(handler.ResponseContents, content => Assert.Equal(1, content.DisposeCount));
        foreach (var request in handler.Requests)
        {
            using var probe = new ByteArrayContent([]);
            Assert.Throws<ObjectDisposedException>(() => request.Content = probe);
        }
        foreach (var response in handler.Responses)
        {
            using var probe = new ByteArrayContent([]);
            Assert.Throws<ObjectDisposedException>(() => response.Content = probe);
        }
    }

    private sealed class OwnershipHandler : HttpMessageHandler
    {
        private readonly string _mode;
        private readonly Exception? _requestFailure;
        private readonly Exception? _responseFailure;
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<HttpResponseMessage> Responses { get; } = [];
        public List<OwnershipContent> RequestContents { get; } = [];
        public List<OwnershipContent> ResponseContents { get; } = [];
        public InvalidOperationException TransportFailure { get; } = new("Transport failed.");

        public OwnershipHandler(string mode, Exception? requestFailure = null, Exception? responseFailure = null)
        {
            _mode = mode;
            _requestFailure = requestFailure;
            _responseFailure = responseFailure;
        }

        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request);
            request.Content!.Dispose();
            var requestContent = new OwnershipContent("{}", _requestFailure);
            request.Content = requestContent;
            RequestContents.Add(requestContent);
            if (_mode == "transport")
                ThrowTransport();
            var body = _mode switch
            {
                "json" => "{ invalid",
                "polygon" => """{"readResult":{"blocks":[{"lines":[{"words":[{"text":"word","boundingPolygon":[]}]}]}]}}""",
                "status" => "denied",
                _ => "null",
            };
            var content = new OwnershipContent(body, _responseFailure);
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            var response = new HttpResponseMessage(_mode == "status" ? HttpStatusCode.BadRequest : HttpStatusCode.OK)
            {
                Content = content,
            };
            ResponseContents.Add(content);
            Responses.Add(response);
            return response;
        }

        public void ThrowTransport() => ExceptionDispatchInfo.Capture(TransportFailure).Throw();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Send(request, cancellationToken));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var response in Responses)
                {
                    try
                    {
                        response.Dispose();
                    }
                    catch { }
                }
                foreach (var request in Requests)
                {
                    try
                    {
                        request.Dispose();
                    }
                    catch { }
                }
            }
            base.Dispose(disposing);
        }
    }

    private sealed class OwnershipContent(string body, Exception? failure) : ByteArrayContent(Encoding.UTF8.GetBytes(body))
    {
        public int DisposeCount { get; private set; }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing)
                return;
            DisposeCount++;
            if (failure is not null)
                ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
