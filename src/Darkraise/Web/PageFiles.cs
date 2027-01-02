using System.Diagnostics.CodeAnalysis;
using Darkraise.Web.Bindings;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// How a file is asked for that another origin's server has to let the page read: a module, or one whose element has
/// <c>crossorigin</c>. With whose cookies, and naming whom as the referrer.
/// </summary>
internal sealed record CorsFetch(NetworkCredentials Credentials, string? Referrer);

/// <summary>
/// Reads the files a page refers to, from its network or through its resource loader. While the page loads, a web address is
/// asked for once: who asks again shares the answer. Later only an image's is kept, for its pixels: any other file is asked
/// for again, and the network knows how long its answer stands. Style sheets and scripts go before all else. Used on the
/// owner thread; the network's answers come on any thread.
/// </summary>
internal sealed class PageFiles(
    WebPageOptions options,
    IWebHost host,
    PageIdentity page,
    PageMemory memory,
    PageDisk disk,
    bool isFrame,
    Action<int, int> counted,
    CancellationToken token
)
{
    // The network limits the connections to each server; these hold for all of them.
    internal const int MaxRequests = 24;
    internal const int MaxOtherRequests = 16;

    private const int MaxKept = 4096;
    private const int KeptBytes = 512;

    // Of a page that is shown and names files without end while it loads.
    private const int MaxCounted = 16_384;

    // In memory: of the files that nobody waits for, and of all with those whose pixels are to be read yet.
    private readonly long _maxKeptBytes = options.Limits.ImageMemoryBudget / 4;
    private readonly long _maxHeldBytes = options.Limits.ImageMemoryBudget;
    private readonly Lock _lock = new();

    // Both by web address, that of a file asked for with its server's leave with whose cookies go along. Of the kept files the first is the one not used for the longest time.
    private readonly Dictionary<string, Request> _requests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedListNode<Kept>> _kept = new(StringComparer.Ordinal);
    private readonly LinkedList<Kept> _keptOrder = new();
    private readonly Queue<Request> _first = new();
    private readonly Queue<Request> _others = new();
    private long _heldBytes;
    private int _running;
    private int _othersRunning;
    private bool _hasLoaded;

    // Ended and replaced when the user stops the loading, which leaves the page as it is.
    private CancellationTokenSource _reading = CancellationTokenSource.CreateLinkedTokenSource(token);
    private bool _isLoading = true;
    private bool _isStopped;

    // While the page loads: the files it named, each once, and how many of them are there or failed.
    private readonly HashSet<string> _named = new(StringComparer.Ordinal);
    private readonly HashSet<string> _settled = new(StringComparer.Ordinal);

    private const string Stopped = "The loading was stopped.";
    private const string NoMemory = "The system has no more memory for it.";

    private readonly record struct Kept(string Key, PageFile File, bool IsImage, Redirects? Redirects = null)
    {
        // The image's size was read, and its pixels were not.
        public bool IsNeeded { get; init; }

        public long Bytes => KeptBytes + 2L * Key.Length + File.Content.Length;
    }

    // Where a request was sent on to, and what those who wait for it are held to, which may differ: a redirect is followed
    // that one of them allows, and each has the file when its own policies allow them all.
    private sealed class Redirects
    {
        private readonly Lock _lock = new();
        private readonly List<string> _steps = [];
        private readonly List<LoadGate?> _gates = [];
        private bool _isRefused;

        /// <summary>Whether another may have the answer too; not when it ended at a redirect that this one allows.</summary>
        public bool TryJoin(LoadGate? gate)
        {
            lock (_lock)
            {
                if (_isRefused && Allow(gate))
                    return false;
                if (!_gates.Contains(gate))
                    _gates.Add(gate);
                return true;
            }
        }

        public bool MayGoTo(string address)
        {
            lock (_lock)
            {
                _steps.Add(address);
                _isRefused = !_gates.Exists(Allow);
                return !_isRefused;
            }
        }

        public PageFile Held(PageFile file, LoadGate? gate, Action<LoadPolicy>? tell)
        {
            lock (_lock)
            {
                if (gate is not null && tell is not null)
                {
                    var way = new HeldWay(gate, tell);
                    _steps.ForEach(step => way.MayGoTo(step));
                }
                return file.Reason is not null || Allow(gate)
                    ? file
                    : new PageFile
                    {
                        Location = file.Location,
                        Failure = NetworkFailure.RefusedRedirect,
                        Reason = HeldRequests.Refusal,
                        Arrived = file.Arrived,
                    };
            }
        }

        private bool Allow(LoadGate? gate) => gate is null || _steps.TrueForAll(step => gate.MayRedirectTo!(step));
    }

    private sealed class Request(string address, NetworkDestination destination, string? referrer, CorsFetch? cors)
    {
        public string Address { get; } = address;

        // What another origin's server lets a page read, and what it does not, are two answers.
        public string Key { get; } = (cors is null ? "" : $"{cors.Credentials} ") + address;

        // Null while no policy limits the page.
        public Redirects? Redirects { get; init; }

        public Func<WebAddress, WebAddress>? Upgraded { get; init; }

        public CorsFetch? Cors { get; } = cors;

        public NetworkDestination Destination { get; } = destination;

        public string? Referrer { get; } = referrer;

        public bool IsImage => Destination == NetworkDestination.Image;

        // Whether the bytes are read for the last time.
        public bool IsLast { get; init; }

        // Ends it once it is sent.
        public CancellationToken Ended { get; set; }

        public bool GoesFirst => Destination is NetworkDestination.Style or NetworkDestination.Script or NetworkDestination.Json;

        public List<Action<PageFile>> Waiting { get; } = [];
    }

    /// <summary>Reads a file and works on it, both off the owner thread.</summary>
    /// <param name="file">A reference that is loadable.</param>
    /// <param name="destination">What the file is for.</param>
    /// <param name="work">Makes of the file, or of why there is none, what the page needs; it must not throw.</param>
    /// <param name="done">Takes that on the owner thread, also after the page is gone.</param>
    /// <param name="referrer">What the element that names the file says of the referrer, or null.</param>
    /// <param name="sheet">The style sheet that names the file, by where that was read from; null for the document.</param>
    /// <param name="isLast">Whether an image is read for its pixels, after which its bytes are of less use.</param>
    /// <param name="cors">How a file is asked for that its server has to let the page read, with its referrer; null for any other.</param>
    /// <param name="gate">What the page's policies hold the file to; null for one that no element names.</param>
    /// <param name="most">
    /// The most bytes that the work needs in <see cref="PageFile.Content"/>: a larger file may be on the disk, until the work has ended.
    /// </param>
    /// <param name="tells">Whether what goes against a policy is told: not for a file that is asked for again.</param>
    public void Read<T>(
        WebReference file,
        NetworkDestination destination,
        Func<PageFile, T> work,
        Action<T> done,
        ReferrerPolicy? referrer = null,
        string? sheet = null,
        bool isLast = false,
        CorsFetch? cors = null,
        LoadGate? gate = null,
        bool tells = true,
        int most = int.MaxValue
    )
    {
        gate ??= destination == NetworkDestination.Document ? null : page.Guard?.GateOf(DirectiveOf(destination));
        if (ReferenceEquals(gate, LoadGate.Open))
            gate = null;
        WebAddress? asked = gate is null ? null : AskedFor(file, destination);
        if (
            gate is not null
            && (tells ? page.Guard!.TellRefusal(gate, file, asked) : RefusalOf(gate, file, asked)) is { } refusal
        )
        {
            host.RunBackground(() =>
            {
                T made = Make(work, new PageFile { Location = file.Location, Reason = refusal });
                host.Post(() => done(made));
            });
            return;
        }
        bool isCounted =
            _isLoading
            && file.Kind != WebReferenceKind.Data
            && destination != NetworkDestination.Document
            && (_named.Count < MaxCounted || _named.Contains(file.Location));
        if (isCounted && _named.Add(file.Location))
            counted(_named.Count, _settled.Count);
        if (_isStopped)
            host.RunBackground(() => Deliver(new PageFile { Location = file.Location, Reason = Stopped }));
        else if (file.Kind == WebReferenceKind.Web && options.Network is { } network)
            Ask(
                network,
                new Request(
                    file.Location,
                    destination,
                    cors is null ? page.ReferrerTo(file.Location, referrer, sheet) : cors.Referrer,
                    cors
                )
                {
                    IsLast = isLast,
                    Redirects = page.Guard is { IsActive: true } ? new Redirects() : null,
                    Upgraded = gate is { Upgrades: true } ? gate.Upgraded : null,
                },
                gate,
                gate is null || !tells ? null : page.Guard!.TellerOf(gate, file),
                Deliver
            );
        else
            host.RunBackground(() => Deliver(PageFile.Of(file.Location, Load(file.Location, MaxBytesOf(destination)))));

        void Deliver(PageFile read)
        {
            T made = Make(file => work(file.Whole(most)), read);
            host.Post(() =>
            {
                // Before: whoever takes the file counts it from here on.
                read.Arrived?.Dispose();
                if (isCounted && _settled.Add(file.Location) && _isLoading)
                    counted(_named.Count, _settled.Count);
                done(made);
            });
        }
    }

    // The image of a secure page is asked for securely, and that is the address that counts. Null for the same.
    private WebAddress? AskedFor(WebReference file, NetworkDestination destination) =>
        destination == NetworkDestination.Image
        && file.Kind == WebReferenceKind.Web
        && WebAddress.Parse(file.Location, null) is { } address
            ? HttpPageNetwork.ImageAddressOf(page.Initiator, address)
            : null;

    private static string? RefusalOf(LoadGate gate, WebReference file, WebAddress? asked) =>
        asked is null ? gate.RefusalOf(file) : gate.RefusalOf(asked);

    private static PolicyDirective DirectiveOf(NetworkDestination destination) =>
        destination switch
        {
            NetworkDestination.Style => PolicyDirective.StyleElement,
            NetworkDestination.Script => PolicyDirective.ScriptElement,
            NetworkDestination.Image => PolicyDirective.Image,
            NetworkDestination.Font => PolicyDirective.Font,
            _ => PolicyDirective.Connect,
        };

    /// <summary>
    /// Works on a file off the owner thread, where an exception ends the process: one that memory lacks for is as one that
    /// could not be read.
    /// </summary>
    internal static T Make<T>(Func<PageFile, T> work, PageFile file)
    {
        try
        {
            return work(file);
        }
        catch (OutOfMemoryException)
        {
            return work(new PageFile { Location = file.Location, Reason = NoMemory });
        }
    }

    /// <summary>Gives a file that is there already, for the page that shows it.</summary>
    public void Give(string address, PageFile file)
    {
        lock (_lock)
            Keep(new Kept(address, file, IsImage: true) { IsNeeded = true });
    }

    /// <summary>The page has all its files: a file that is no image, or that failed, is asked for again when it is named again.</summary>
    public void Loaded()
    {
        _isLoading = _isStopped = false;
        _named.Clear();
        _settled.Clear();
        lock (_lock)
        {
            _hasLoaded = true;
            foreach (LinkedListNode<Kept> node in _kept.Values)
                if (!node.Value.IsImage || node.Value.File.Reason is not null)
                    Drop(node);
        }
    }

    /// <summary>
    /// Ends the requests under way, which fail, and those that wait. Until the page has loaded with what it has, what else
    /// it names fails too; a page that has loaded may ask for more.
    /// </summary>
    public void Stop()
    {
        _isStopped = _isLoading;
        CancellationTokenSource ended;
        List<Request> waiting;
        lock (_lock)
        {
            if (token.IsCancellationRequested)
                return;
            ended = _reading;
            _reading = CancellationTokenSource.CreateLinkedTokenSource(token);
            waiting = [.. _first, .. _others];
            _first.Clear();
            _others.Clear();
            _requests.Clear();
        }
        ended.Cancel();
        ended.Dispose();
        foreach (Request request in waiting)
            host.RunBackground(() => Deliver(request, new PageFile { Location = request.Address, Reason = Stopped }));
    }

    private static void Deliver(Request request, PageFile file)
    {
        foreach (Action<PageFile> deliver in request.Waiting)
            deliver(file);
    }

    /// <summary>The page is gone; its token has ended what is under way.</summary>
    public void Close()
    {
        lock (_lock)
        {
            _first.Clear();
            _others.Clear();
            _requests.Clear();
            while (_keptOrder.First is { } kept)
                Drop(kept);
            _reading.Dispose();
        }
    }

    private int MaxBytesOf(NetworkDestination destination) =>
        destination == NetworkDestination.Font
            ? Math.Min(options.Limits.MaxFontBytes, options.Limits.MaxResourceBytes)
            : options.Limits.MaxResourceBytes;

    private ResourceLoadResult? Load(string location, int maxBytes)
    {
        if (token.IsCancellationRequested)
            return null;
        try
        {
            return options.ResourceLoader.Load(location, maxBytes, token);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        // Whatever a host's loader throws: an exception that leaves background work ends the process.
        catch (Exception e)
        {
            return ResourceLoadResult.Failed(ResourceFailure.Unreadable, e.Message);
        }
    }

    private void Ask(IPageNetwork network, Request request, LoadGate? gate, Action<LoadPolicy>? tell, Action<PageFile> deliver)
    {
        PageFile? kept;
        Request? next = null;
        lock (_lock)
        {
            if (!TryGetKept(request, gate, tell, out kept))
            {
                if (_requests.TryGetValue(request.Key, out Request? same) && MayShare(same.Redirects, gate))
                {
                    same.Waiting.Add(HeldTo(same));
                    return;
                }
                _requests[request.Key] = request;
                request.Redirects?.TryJoin(gate);
                request.Waiting.Add(HeldTo(request));
                (request.GoesFirst ? _first : _others).Enqueue(request);
                next = Next();
            }
        }
        if (kept is not null)
            host.RunBackground(() =>
            {
                deliver(kept);
                kept.Disk?.Dispose();
            });
        else if (next is not null)
            Start(network, next);

        Action<PageFile> HeldTo(Request asked) =>
            asked.Redirects is { } redirects ? file => deliver(redirects.Held(file, gate, tell)) : deliver;
    }

    // What was asked for before the page had a policy does not tell where it was sent on to.
    private static bool MayShare(Redirects? redirects, LoadGate? gate) => redirects?.TryJoin(gate) ?? gate is null;

    // Under the lock: the request whose turn it is, when there is room for it.
    private Request? Next()
    {
        if (_running >= MaxRequests || token.IsCancellationRequested)
            return null;
        if (!_first.TryDequeue(out Request? next))
        {
            if (_othersRunning >= MaxOtherRequests || !_others.TryDequeue(out next))
                return null;
            _othersRunning++;
        }
        _running++;
        next.Ended = _reading.Token;
        return next;
    }

    private void Start(IPageNetwork network, Request request) => host.RunBackground(() => _ = RunAsync(network, request));

    private async Task RunAsync(IPageNetwork network, Request request)
    {
        PageFile file;
        CancellationToken ended = request.Ended;
        try
        {
            var asked = new NetworkRequest
            {
                Address = request.Address,
                Destination = request.Destination,
                Initiator = page.Initiator,
                Referrer = request.Referrer,
                Mode = request.Cors is null ? NetworkMode.NoCors : NetworkMode.Cors,
                Credentials = request.Cors?.Credentials ?? NetworkCredentials.Include,
                MayRedirectTo = request.Redirects is { } redirects ? redirects.MayGoTo : null,
                Upgraded = request.Upgraded,
            };
            using NetworkResponse response = await network.SendHeldAsync(asked, ended).ConfigureAwait(false);
            var arriving = new ArrivingFile(this, memory, disk, request.Destination, isFrame, ended);
            bool isHeld = false;
            try
            {
                (NetworkContent content, DiskFile? held) = await arriving
                    .ReadAsync(response, MaxBytesOf(request.Destination))
                    .ConfigureAwait(false);
                isHeld = !request.IsImage && content.Reason is null;
                file = PageFile.Of(response, content) with
                {
                    Disk = held,
                    Arrived = isHeld ? arriving : null,
                    IsOpaque =
                        request.Cors is null
                        && (response.HasLeftOrigin || !page.IsOwn(request.Address) || !page.IsOwn(response.Address)),
                };
            }
            finally
            {
                if (!isHeld)
                    arriving.Dispose();
            }
        }
        // Whatever else a network throws: nobody waits for this task, and the page waits for the file.
        catch (Exception e)
        {
            file = new PageFile { Location = request.Address, Reason = ended.IsCancellationRequested ? Stopped : e.Message };
        }
        Request? next;
        lock (_lock)
        {
            _running--;
            if (!request.GoesFirst)
                _othersRunning--;
            // A page that is gone has none.
            if (
                _requests.TryGetValue(request.Key, out Request? known)
                && ReferenceEquals(known, request)
                && _requests.Remove(request.Key)
                && !ended.IsCancellationRequested
                && !token.IsCancellationRequested
                && !(_hasLoaded && (!request.IsImage || file.Reason is not null))
            )
                Keep(
                    new Kept(request.Key, file, request.IsImage, request.Redirects)
                    {
                        IsNeeded = request is { IsImage: true, IsLast: false },
                    }
                );
            next = Next();
        }
        if (next is not null)
            Start(network, next);
        Deliver(request, file);
        file.Disk?.Dispose();
    }

    // Under the lock: a file on the disk has one user more then.
    private bool TryGetKept(Request request, LoadGate? gate, Action<LoadPolicy>? tell, [NotNullWhen(true)] out PageFile? file)
    {
        file = null;
        if (
            !_kept.TryGetValue(request.Key, out LinkedListNode<Kept>? node)
            || _hasLoaded && !request.IsImage
            || !MayShare(node.Value.Redirects, gate)
        )
            return false;
        if (request.IsLast)
            node.Value = node.Value with { IsNeeded = false };
        _keptOrder.Remove(node);
        _keptOrder.AddLast(node);
        file = node.Value.Redirects?.Held(node.Value.File, gate, tell) ?? node.Value.File;
        file.Disk?.Use();
        return true;
    }

    // The file kept last stays also when it is larger than all may be together, unless the page has no room for it.
    private void Keep(Kept kept)
    {
        if (_kept.TryGetValue(kept.Key, out LinkedListNode<Kept>? known))
            Drop(known);
        LinkedListNode<Kept> node = _keptOrder.AddLast(kept);
        _kept[kept.Key] = node;
        kept.File.Disk?.Use();
        Hold(kept.Bytes);
        LinkedListNode<Kept>? next = _keptOrder.First;
        while (
            next is { } oldest && oldest != node && (_heldBytes > _maxKeptBytes || _keptOrder.Count > MaxKept || memory.Left < 0)
        )
        {
            next = oldest.Next;
            if (!oldest.Value.IsNeeded)
                Drop(oldest);
        }
        while (_keptOrder.Count > 1 && (_heldBytes > _maxHeldBytes || _keptOrder.Count > MaxKept || memory.Left < 0))
            Drop(_keptOrder.First!);
        if (memory.Left < 0)
            Drop(node);
    }

    /// <summary>Gets the bytes of the files kept.</summary>
    public long HeldBytes => Interlocked.Read(ref _heldBytes);

    /// <summary>Lets go of kept files until the page has room, those whose pixels are to be read yet last. Any thread.</summary>
    public void LetGo(long bytes)
    {
        lock (_lock)
        {
            LinkedListNode<Kept>? next = _keptOrder.First;
            while (next is { } oldest && memory.Left < bytes)
            {
                next = oldest.Next;
                if (!oldest.Value.IsNeeded)
                    Drop(oldest);
            }
            while (_keptOrder.First is { } needed && memory.Left < bytes)
                Drop(needed);
        }
    }

    /// <summary>Has the pictures give way to a file that arrives. Any thread.</summary>
    internal void MakeRoomForArrived() => host.Post(memory.MakeRoomForArrived);

    /// <summary>Lets go of kept files on the disk until that has room, those whose pixels are to be read yet last. Any thread.</summary>
    internal void MakeRoomOnDisk(long bytes)
    {
        lock (_lock)
            foreach (bool isNeeded in (ReadOnlySpan<bool>)[false, true])
            {
                LinkedListNode<Kept>? next = _keptOrder.First;
                while (next is { } oldest && !disk.HasRoom(bytes, isFrame))
                {
                    next = oldest.Next;
                    if (oldest.Value.File.Disk is not null && oldest.Value.IsNeeded == isNeeded)
                        Drop(oldest);
                }
            }
    }

    private void Hold(long bytes)
    {
        Interlocked.Add(ref _heldBytes, bytes);
        memory.ChangePictures(bytes);
    }

    private void Drop(LinkedListNode<Kept> node)
    {
        _kept.Remove(node.Value.Key);
        _keptOrder.Remove(node);
        Hold(-node.Value.Bytes);
        node.Value.File.Disk?.Dispose();
    }
}
