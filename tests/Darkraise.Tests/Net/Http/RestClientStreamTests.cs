using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Net.Http;

namespace Darkraise.Tests.Net.Http;

public sealed class RestClientStreamTests
{
    [Fact]
    public async Task OpenResponseAsync_ExposesLiveResponseMetadataAndDisposesItsContent()
    {
        using var listener = StartListener(out var url);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(5) });

        var responseTask = client.OpenResponseAsync(client.Get(url).Build(), CancellationToken.None);
        var context = await listener.GetContextAsync();
        var body = Encoding.UTF8.GetBytes("<html>ok</html>");
        context.Response.StatusCode = (int)HttpStatusCode.OK;
        context.Response.ContentType = "text/html";
        context.Response.ContentLength64 = body.Length;
        await context.Response.OutputStream.WriteAsync(body);
        context.Response.Close();

        var response = await responseTask;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new Uri(url), response.ResponseUri);
        Assert.Equal("text/html", response.ContentType);
        using (var reader = new StreamReader(response.Content, Encoding.UTF8, leaveOpen: true))
            Assert.Equal("<html>ok</html>", await reader.ReadToEndAsync());

        response.Dispose();

        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = response.Content.ReadByte();
        });
    }

    [Fact]
    public async Task OpenResponseAsync_PropagatesCallerCancellation()
    {
        using var listener = StartListener(out var url);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(5) });
        using var cancellation = new CancellationTokenSource();

        var responseTask = client.OpenResponseAsync(client.Get(url).Build(), cancellation.Token);
        _ = await listener.GetContextAsync();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => responseTask);
    }

    [Fact]
    public async Task OpenResponseAsync_CompletesAfterHeadersBeforeTheBodyIsWritten()
    {
        using var listener = StartListener(out var url);
        using var client = new RestClient(new RestClientOptions { Timeout = TimeSpan.FromSeconds(5) });

        var responseTask = client.OpenResponseAsync(client.Get(url).Build(), CancellationToken.None);
        var context = await listener.GetContextAsync();
        var body = Encoding.UTF8.GetBytes("<html>ok</html>");
        context.Response.StatusCode = (int)HttpStatusCode.OK;
        context.Response.ContentType = "text/html";
        context.Response.ContentLength64 = body.Length;
        await context.Response.OutputStream.WriteAsync(body.AsMemory(0, 1));
        await context.Response.OutputStream.FlushAsync();

        var bodyWritten = false;
        try
        {
            var response = await responseTask.WaitAsync(TimeSpan.FromSeconds(1));
            await using (response)
            {
                await context.Response.OutputStream.WriteAsync(body.AsMemory(1));
                bodyWritten = true;
                Assert.Equal("<html>ok</html>", await new StreamReader(response.Content).ReadToEndAsync());
            }
        }
        finally
        {
            if (!bodyWritten)
                await context.Response.OutputStream.WriteAsync(body.AsMemory(1));
            context.Response.Close();
        }
    }

    private static HttpListener StartListener(out string url)
    {
        var reservation = new TcpListener(IPAddress.Loopback, 0);
        reservation.Start();
        var port = ((IPEndPoint)reservation.LocalEndpoint).Port;
        reservation.Stop();
        url = $"http://127.0.0.1:{port}/";

        var listener = new HttpListener();
        listener.Prefixes.Add(url);
        listener.Start();
        return listener;
    }
}
