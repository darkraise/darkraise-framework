using System.Collections.Specialized;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Darkraise.Tests.Net;

// A real HTTP server on 127.0.0.1: HttpListener, which is http.sys on Windows and .NET's own server elsewhere. For what a server says
// by the rules; LoopbackServer is for the bytes that break them.
//
//   await using var site = new HttpSite(call => call.AnswerAsync(200, "text", "Content-Type: text/plain"));
//   site.Url                 "http://127.0.0.1:<port>/"; site.Requests has what was asked, in the order in which it was read
//   call.Request             Method, Target (path and query as sent), Headers, Body, Text, ClientPort (the same: a kept connection)
//   call.AnswerAsync(...)    the whole answer, text or bytes, with header lines; without a body for HEAD
//   call.Response            the listener's own, for an answer in pieces: set it up, write to OutputStream, flush, Close
//   call.Stopped             cancelled when the site is disposed; a callback that waits takes it
//
// The body is read before the callback runs. A callback that throws breaks its connection off: the client gets no answer, or on Linux the
// head of one whose body is missing. An answer in pieces that has begun ends there as if it were whole; LoopbackServer breaks one off.
internal sealed class HttpSite : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly Func<HttpSiteCall, Task> _answer;
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly List<HttpSiteRequest> _requests = [];
    private readonly List<Task> _answering = [];
    private readonly Task _accepting;

    public HttpSite(Func<HttpSiteCall, Task> answer)
    {
        _answer = answer;
        (_listener, Port) = Start();
        _accepting = AcceptAsync();
    }

    public int Port { get; }

    public string Url => $"http://127.0.0.1:{Port}/";

    public IReadOnlyList<HttpSiteRequest> Requests
    {
        get
        {
            lock (_gate)
                return [.. _requests];
        }
    }

    // The listener takes no port 0, and somebody else may take a free one before it does.
    private static (HttpListener Listener, int Port) Start()
    {
        for (var attempt = 1; ; attempt++)
        {
            var port = LoopbackServer.UnusedPort();
            var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            try
            {
                listener.Start();
                return (listener, port);
            }
            catch (HttpListenerException) when (attempt < 10)
            {
                listener.Close();
            }
        }
    }

    private async Task AcceptAsync()
    {
        try
        {
            while (true)
            {
                var context = await _listener.GetContextAsync().ConfigureAwait(false);
                lock (_gate)
                    _answering.Add(Task.Run(() => AnswerAsync(context)));
            }
        }
        // How a listener that was closed ends its wait differs from one system to the other.
        catch (Exception) when (_stop.IsCancellationRequested) { }
    }

    private async Task AnswerAsync(HttpListenerContext context)
    {
        try
        {
            using var body = new MemoryStream();
            await context.Request.InputStream.CopyToAsync(body, _stop.Token).ConfigureAwait(false);
            var request = new HttpSiteRequest(
                context.Request.HttpMethod,
                context.Request.RawUrl!,
                new NameValueCollection(context.Request.Headers),
                body.ToArray(),
                context.Request.RemoteEndPoint.Port
            );
            lock (_gate)
                _requests.Add(request);

            await _answer(new HttpSiteCall(request, context.Response, _stop.Token)).ConfigureAwait(false);
        }
        catch
        {
            try
            {
                // .NET's own listener, which is not Windows', sends an answer that has not begun before it aborts: an empty 200.
                // With a length that no body follows, the client sees that it was cut off.
                context.Response.ContentLength64 = 1;
            }
            catch (Exception ex) when (ex is InvalidOperationException or ProtocolViolationException) { }

            try
            {
                context.Response.Abort();
            }
            // The listener was closed first, and that has broken the connection off.
            catch (ObjectDisposedException) { }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync().ConfigureAwait(false);
        // The calls break off by themselves first: the listener would close them with an empty 200 on Linux.
        await WaitForCallsAsync().ConfigureAwait(false);
        _listener.Close();
        await _accepting.ConfigureAwait(false);
        await WaitForCallsAsync().ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task WaitForCallsAsync()
    {
        Task[] answering;
        lock (_gate)
            answering = [.. _answering];
        try
        {
            await Task.WhenAll(answering).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }
        catch (TimeoutException) { }
    }
}

internal sealed record HttpSiteRequest(string Method, string Target, NameValueCollection Headers, byte[] Body, int ClientPort)
{
    public string Text => Encoding.UTF8.GetString(Body);
}

internal sealed class HttpSiteCall(HttpSiteRequest request, HttpListenerResponse response, CancellationToken stopped)
{
    public HttpSiteRequest Request => request;

    public HttpListenerResponse Response => response;

    public CancellationToken Stopped => stopped;

    public Task AnswerAsync(int status, string body = "", params string[] headers) =>
        AnswerAsync(status, Encoding.UTF8.GetBytes(body), headers);

    public async Task AnswerAsync(int status, byte[] body, params string[] headers)
    {
        response.StatusCode = status;
        foreach (var header in headers)
            response.Headers.Add(header);
        response.ContentLength64 = body.Length;
        if (body.Length > 0 && request.Method != "HEAD")
            await response.OutputStream.WriteAsync(body, stopped).ConfigureAwait(false);
        response.Close();
    }
}
