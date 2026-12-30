using System.Net;
using System.Net.Sockets;
using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;
using Darkraise.Web;
using Darkraise.Win32UI.Imaging;

namespace Darkraise.Win32UI.Tests.Web;

// D12: SVGs that reference a local listener through every vector the sanitizer removes. Sanitized, the real Direct2D
// rasterizer must make no request; unsanitized, whether it fetches is recorded in the output (the plan's Log takes the
// answer). Requests are seen as connections to a loopback TCP listener and to a named pipe a file reference names.
[Collection("Direct2DSvgExternalReferences")]
public sealed class Direct2DSvgExternalReferenceTests(ITestOutputHelper output) : IDisposable
{
    private static readonly TimeSpan Grace = TimeSpan.FromMilliseconds(500);

    private readonly Direct2DSvgRasterizer _rasterizer =
        Direct2DSvgRasterizer.TryCreate() ?? throw new InvalidOperationException("Direct2D has no SVG renderer on this host.");

    public void Dispose() => _rasterizer.Dispose();

    // Each vector's document, given the HTTP address and the file address of the listeners.
    public static TheoryData<string> Vectors() =>
        [
            "entity",
            "doctype",
            "stylesheet-pi",
            "style-import",
            "image-href",
            "image-xlink",
            "use-href",
            "fill-url",
            "feimage",
            "style-url",
            "nested-data",
        ];

    private static string Document(string vector, string http, string file)
    {
        const string Open =
            "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"20\" height=\"20\">";
        return vector switch
        {
            "entity" =>
                $"<?xml version=\"1.0\"?><!DOCTYPE svg [<!ENTITY ext SYSTEM \"{http}/entity\">]>{Open}<text>&ext;</text></svg>",
            "doctype" =>
                $"<!DOCTYPE svg PUBLIC \"-//W3C//DTD SVG 1.1//EN\" \"{http}/dtd\">{Open}<rect width=\"5\" height=\"5\"/></svg>",
            "stylesheet-pi" =>
                $"<?xml-stylesheet href=\"{http}/sheet.css\" type=\"text/css\"?>{Open}<rect width=\"5\" height=\"5\"/></svg>",
            "style-import" => $"{Open}<style>@import url(\"{http}/import.css\");</style><rect width=\"5\" height=\"5\"/></svg>",
            "image-href" =>
                $"{Open}<image href=\"{http}/a.png\" width=\"10\" height=\"10\"/><image href=\"{file}\" width=\"10\" height=\"10\"/></svg>",
            "image-xlink" =>
                $"{Open}<image xlink:href=\"{http}/b.png\" width=\"10\" height=\"10\"/><image xlink:href=\"{file}\" width=\"10\" height=\"10\"/></svg>",
            "use-href" => $"{Open}<use href=\"{http}/c.svg#x\"/><use xlink:href=\"{file}#x\"/></svg>",
            "fill-url" => $"{Open}<rect width=\"10\" height=\"10\" fill=\"url({http}/d.svg#g)\"/></svg>",
            "feimage" =>
                $"{Open}<filter id=\"f\"><feImage href=\"{http}/e.png\"/></filter><rect width=\"10\" height=\"10\" filter=\"url(#f)\"/></svg>",
            "style-url" => $"{Open}<rect width=\"10\" height=\"10\" style=\"fill: url({http}/f.svg#g)\"/></svg>",
            "nested-data" =>
                $"{Open}<image width=\"10\" height=\"10\" href=\"data:image/svg+xml;base64,{Convert.ToBase64String(Encoding.UTF8.GetBytes($"{Open}<image href=\"{http}/g.png\" width=\"5\" height=\"5\"/></svg>"))}\"/></svg>",
            _ => throw new ArgumentOutOfRangeException(nameof(vector)),
        };
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void A_sanitized_document_makes_no_request(string vector)
    {
        using var listeners = new Listeners();
        SvgSanitized sanitized = SvgSanitizer.Sanitize(Encoding.UTF8.GetBytes(Document(vector, listeners.Http, listeners.File)));
        if (sanitized.Document is { } document)
            Draw(document);

        Assert.Equal(0, listeners.Hits(Grace));
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void An_unsanitized_document_s_requests_are_recorded(string vector)
    {
        using var listeners = new Listeners();
        string outcome;
        try
        {
            Draw(Encoding.UTF8.GetBytes(Document(vector, listeners.Http, listeners.File)));
            outcome = "drawn";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            outcome = $"refused ({e.GetType().Name})";
        }
        int hits = listeners.Hits(Grace);
        output.WriteLine($"Direct2D unsanitized {vector}: {outcome}, {hits} request(s)");
    }

    private void Draw(byte[] document)
    {
        SvgDocumentInfo info = SvgDocument.Read(document);
        using PixelBuffer _ = _rasterizer.Rasterize(
            document,
            info,
            new SvgRasterRequest(new RectD(0, 0, info.Width, info.Height), 20, 20)
        );
    }

    // A loopback TCP listener and a named pipe server, each counting the connections made to it.
    private sealed class Listeners : IDisposable
    {
        private readonly TcpListener _tcp = new(IPAddress.Loopback, 0);
        private readonly string _pipe = $"darkraise-svg-{Guid.NewGuid():N}";
        private readonly CancellationTokenSource _stop = new();
        private int _hits;

        public Listeners()
        {
            _tcp.Start();
            Http = $"http://127.0.0.1:{((IPEndPoint)_tcp.LocalEndpoint).Port}";
            File = $"file:////./pipe/{_pipe}";
            _ = AcceptTcpAsync();
            _ = AcceptPipeAsync();
        }

        public string Http { get; }

        public string File { get; }

        public int Hits(TimeSpan grace)
        {
            Thread.Sleep(grace);
            return Volatile.Read(ref _hits);
        }

        public void Dispose()
        {
            _stop.Cancel();
            _tcp.Stop();
            _stop.Dispose();
        }

        private async Task AcceptTcpAsync()
        {
            try
            {
                while (true)
                {
                    using TcpClient client = await _tcp.AcceptTcpClientAsync(_stop.Token);
                    Interlocked.Increment(ref _hits);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException) { }
        }

        private async Task AcceptPipeAsync()
        {
            try
            {
                while (true)
                {
                    await using var server = new System.IO.Pipes.NamedPipeServerStream(
                        _pipe,
                        System.IO.Pipes.PipeDirection.InOut,
                        System.IO.Pipes.NamedPipeServerStream.MaxAllowedServerInstances,
                        System.IO.Pipes.PipeTransmissionMode.Byte,
                        System.IO.Pipes.PipeOptions.Asynchronous
                    );
                    await server.WaitForConnectionAsync(_stop.Token);
                    Interlocked.Increment(ref _hits);
                }
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or IOException) { }
        }
    }
}
