using System.Text;
using Darkraise.Browser.Model;
using Darkraise.Browser.Platform;
using Darkraise.Web.Networking;
using Darkraise.Win32UI.Controls;

namespace Darkraise.Browser.Capture;

/// <summary>A profile in memory, which a capture leaves nowhere.</summary>
internal sealed class MadeUpFolder(string? session = null) : IProfileFolder, ISecretBox, IWebMark
{
    public byte[]? Read(string name) => name == "session.json" && session is not null ? Encoding.UTF8.GetBytes(session) : null;

    public void Write(string name, ReadOnlyMemory<byte> content) { }

    public void SetAside(string name) { }

    public void Delete(string name) { }

    public IReadOnlyList<ProfileEntry> List(string prefix) => [];

    public IDisposable? TryLock(string name) => new MemoryStream();

    public byte[] Close(ReadOnlySpan<byte> content) => content.ToArray();

    public byte[]? Open(ReadOnlySpan<byte> closed) => closed.ToArray();

    public void Put(string path, string address) { }
}

/// <summary>A clock that stands where it is put, so that two captures are the same.</summary>
internal sealed class MadeUpClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 12, 31, 14, 30, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow() => Now;

    public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
}

/// <summary>Answers from memory: no capture asks a server for anything.</summary>
internal sealed class MadeUpNetwork : IPageNetwork
{
    public const string Page = "https://garden.example/roses";
    public const string Parts = "https://garden.example/pond";
    public const string Plain = "http://old.example/";
    public const string Slow = "https://slow.example/";

    private const string Style =
        "<style>body{font:16px/1.6 'Segoe UI';margin:0;color:#1f2933;background:#fff}main{max-width:640px;margin:0 auto;padding:32px}"
        + "h1{font-size:32px;margin:0 0 8px}a{color:#1d4ed8}.b{height:160px;border-radius:12px;"
        + "background:linear-gradient(120deg,#f43f5e,#fb923c 60%,#facc15)}"
        + "@media(prefers-color-scheme:dark){body{background:#14181d;color:#dbe2ea}a{color:#8ab4f8}}</style>";

    private static readonly Dictionary<string, string> Pages = new()
    {
        [Page] =
            $"<!doctype html><title>Roses in winter</title>{Style}<main><div class=b></div><h1>Roses in winter</h1>"
            + "<p>Cut the stems back to a hand's width once the first frost has passed, and cover the roots with leaves."
            + "<p>Water on dry days alone. The <a href=/pond>pond</a> needs a hole in its ice.</main>",
        [Parts] =
            $"<!doctype html><title>The pond</title>{Style}<main><h1>The pond</h1><p>A camera watches the ice."
            + "<img src=http://camera.example/now.png alt='The camera' width=320 height=120><p>It moves at noon.</main>",
        [Plain] = $"<!doctype html><title>An old page</title>{Style}<main><h1>An old page</h1><p>It is not encrypted.</main>",
        ["https://weather.example/"] = "<!doctype html><title>Weather for Sunday</title><p>Snow",
    };

    public static readonly IReadOnlyList<(string Name, string Address, NetworkFailure Failure)> Failures =
    [
        ("offline", "https://offline.example/", NetworkFailure.Offline),
        ("not-found", "https://nowhere.example/", NetworkFailure.HostNotFound),
        ("connection-failed", "https://closed.example/", NetworkFailure.ConnectionFailed),
        ("connection-lost", "https://lost.example/", NetworkFailure.ConnectionLost),
        ("timed-out", "https://late.example/", NetworkFailure.TimedOut),
        ("certificate", "https://expired.example/", NetworkFailure.Certificate),
        ("no-encryption", "https://plain.example/", NetworkFailure.NoEncryption),
        ("redirects", "https://circle.example/", NetworkFailure.TooManyRedirects),
        ("too-large", "https://large.example/", NetworkFailure.TooLarge),
        ("bad-answer", "https://broken.example/", NetworkFailure.BadAnswer),
        ("refused-address", "https://odd.example/", NetworkFailure.RefusedAddress),
        ("local-network", "https://router.example/", NetworkFailure.RefusedLocalNetwork),
        ("insecure", "https://mixed.example/", NetworkFailure.RefusedInsecure),
    ];

    public Task<NetworkResponse> SendAsync(NetworkRequest request, CancellationToken cancellationToken = default)
    {
        string address = request.Address;
        if (address == Slow)
            return Task.Delay(Timeout.Infinite, cancellationToken)
                .ContinueWith<NetworkResponse>(
                    _ => throw new OperationCanceledException(cancellationToken),
                    TaskScheduler.Default
                );
        if (Pages.TryGetValue(address, out string? html))
            return Task.FromResult(
                new NetworkResponse(address, 200, new MemoryStream(Encoding.UTF8.GetBytes(html)))
                {
                    MediaType = "text/html",
                    Charset = "utf-8",
                }
            );
        NetworkFailure failure = Failures.FirstOrDefault(entry => entry.Address == address).Failure;
        if (failure == NetworkFailure.None)
            failure = address.Contains("camera", StringComparison.Ordinal)
                ? NetworkFailure.RefusedLocalNetwork
                : NetworkFailure.HostNotFound;
        return Task.FromResult(
            NetworkResponse.Failed(
                address,
                failure,
                failure == NetworkFailure.Certificate ? "it expired on 2026-12-01." : "no server was asked."
            )
        );
    }

    public string GetScriptCookies(string address, NetworkInitiator page) => "";

    public void SetScriptCookie(string address, NetworkInitiator page, string cookie) { }
}

/// <summary>A download as slow or as short as a capture needs.</summary>
internal sealed class MadeUpBody(int available, bool goesOn, bool breaks) : Stream
{
    private int _left = available;

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        int count = Math.Min(_left, buffer.Length);
        if (count == 0 && breaks)
            throw new IOException("The connection was lost.");
        if (count == 0 && goesOn)
            await Task.Delay(Timeout.Infinite, cancellationToken);
        buffer.Span[..count].Clear();
        _left -= count;
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush() { }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}

/// <summary>A computer that nothing is asked of but to show a menu.</summary>
internal sealed class MadeUpHost(Action<Action> post) : IBrowserHost
{
    public event Action? CameOnline
    {
        add { }
        remove { }
    }

    public string DownloadsFolder => @"C:\Users\Ada\Downloads";

    public bool IsInputDown => false;

    public ContextMenu? Menu { get; private set; }

    public void Post(Action action) => post(action);

    public string? Open(ProgramAddress address) => null;

    public string? OpenFile(string path) => null;

    public string? ShowInFolder(string path) => null;

    public Task<string?> PickFileAsync() => Task.FromResult<string?>(null);

    public Task<string?> PickPlaceAsync(string folder, string name) => Task.FromResult<string?>(null);

    public Task<string?> PickFolderAsync(string folder) => Task.FromResult<string?>(null);

    public Task<bool> ConfirmAsync(string title, string message, string yes) => Task.FromResult(false);

    public Task TellAsync(string title, string message) => Task.CompletedTask;

    public void Notify(string message, bool isError) { }

    public void Copy(string text) { }

    public void ShowMenu(IReadOnlyList<MenuItem> items, Control at, bool atPointer)
    {
        Menu = new ContextMenu();
        Menu.Items.AddRange(items);
        Menu.ShowAtControl(at);
    }
}
