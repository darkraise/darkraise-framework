using System.Diagnostics.CodeAnalysis;
using Darkraise.Web.Networking;

namespace Darkraise.Web;

/// <summary>
/// Reads the files a page refers to, from its network or through its resource loader. A web address is asked for once: who
/// asks again shares the answer, also later while it is kept, as an image's is for its pixels once its size is known. Style
/// sheets and scripts go before all else. Used on the owner thread; the network's answers come on any thread.
/// </summary>
internal sealed class PageFiles(WebPageOptions options, IWebHost host, PageIdentity page, CancellationToken token)
{
    // The network limits the connections to each server; these hold for all of them.
    internal const int MaxRequests = 24;
    internal const int MaxOtherRequests = 16;

    private const int MaxKept = 4096;
    private const int KeptBytes = 512;

    private readonly long _maxKeptBytes = options.Limits.ImageMemoryBudget / 4;
    private readonly Lock _lock = new();

    // Both by web address. Of the kept files the first is the one not used for the longest time.
    private readonly Dictionary<string, Request> _requests = new(StringComparer.Ordinal);
    private readonly Dictionary<string, LinkedListNode<Kept>> _kept = new(StringComparer.Ordinal);
    private readonly LinkedList<Kept> _keptOrder = new();
    private readonly Queue<Request> _first = new();
    private readonly Queue<Request> _others = new();
    private long _heldBytes;
    private int _running;
    private int _othersRunning;
    private bool _forgetsFailures;

    private readonly record struct Kept(string Address, PageFile File)
    {
        public long Bytes => KeptBytes + 2L * Address.Length + File.Content.Length;
    }

    private sealed class Request(string address, NetworkDestination destination)
    {
        public string Address { get; } = address;

        public NetworkDestination Destination { get; } = destination;

        public bool GoesFirst => Destination is NetworkDestination.Style or NetworkDestination.Script;

        public List<Action<PageFile>> Waiting { get; } = [];
    }

    /// <summary>Reads a file and works on it, both off the owner thread.</summary>
    /// <param name="file">A reference that is loadable.</param>
    /// <param name="destination">What the file is for.</param>
    /// <param name="work">Makes of the file, or of why there is none, what the page needs; it must not throw.</param>
    /// <param name="done">Takes that on the owner thread, also after the page is gone.</param>
    public void Read<T>(WebReference file, NetworkDestination destination, Func<PageFile, T> work, Action<T> done)
    {
        if (file.Kind == WebReferenceKind.Web && options.Network is { } network)
            Ask(network, file.Location, destination, Deliver);
        else
            host.RunBackground(() => Deliver(PageFile.Of(file.Location, Load(file.Location))));

        void Deliver(PageFile read)
        {
            T made = work(read);
            host.Post(() => done(made));
        }
    }

    /// <summary>Gives a file that is there already, for the page that shows it.</summary>
    public void Give(string address, PageFile file)
    {
        lock (_lock)
            Keep(address, file);
    }

    /// <summary>The page has loaded: a file that failed is asked for again when a script names it again.</summary>
    public void Loaded()
    {
        lock (_lock)
        {
            _forgetsFailures = true;
            foreach (LinkedListNode<Kept> node in _kept.Values)
                if (node.Value.File.Reason is not null)
                    Drop(node);
        }
    }

    /// <summary>The page is gone; its token has ended what is under way.</summary>
    public void Close()
    {
        lock (_lock)
        {
            _first.Clear();
            _others.Clear();
            _requests.Clear();
            _kept.Clear();
            _keptOrder.Clear();
            _heldBytes = 0;
        }
    }

    private ResourceLoadResult? Load(string location)
    {
        if (token.IsCancellationRequested)
            return null;
        try
        {
            return options.ResourceLoader.Load(location, options.Limits.MaxResourceBytes, token);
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

    private void Ask(IPageNetwork network, string address, NetworkDestination destination, Action<PageFile> deliver)
    {
        PageFile? kept;
        Request? next = null;
        lock (_lock)
        {
            if (!TryGetKept(address, out kept))
            {
                if (_requests.TryGetValue(address, out Request? same))
                {
                    same.Waiting.Add(deliver);
                    return;
                }
                _requests[address] = same = new Request(address, destination);
                same.Waiting.Add(deliver);
                (same.GoesFirst ? _first : _others).Enqueue(same);
                next = Next();
            }
        }
        if (kept is not null)
            host.RunBackground(() => deliver(kept));
        else if (next is not null)
            Start(network, next);
    }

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
        return next;
    }

    private void Start(IPageNetwork network, Request request) => host.RunBackground(() => _ = RunAsync(network, request));

    private async Task RunAsync(IPageNetwork network, Request request)
    {
        PageFile file;
        try
        {
            var asked = new NetworkRequest
            {
                Address = request.Address,
                Destination = request.Destination,
                Initiator = page.Initiator,
                Referrer = page.SentReferrer,
            };
            using NetworkResponse response = await network.SendAsync(asked, token).ConfigureAwait(false);
            NetworkContent content = await response.ReadAsync(options.Limits.MaxResourceBytes, null, token).ConfigureAwait(false);
            file = PageFile.Of(response, content);
        }
        // Whatever else a network throws: nobody waits for this task, and the page waits for the file.
        catch (Exception e)
        {
            file = new PageFile { Location = request.Address, Reason = e.Message };
        }
        Request? next;
        lock (_lock)
        {
            _running--;
            if (!request.GoesFirst)
                _othersRunning--;
            // A page that is gone has none.
            if (
                _requests.Remove(request.Address)
                && !token.IsCancellationRequested
                && !(_forgetsFailures && file.Reason is not null)
            )
                Keep(request.Address, file);
            next = Next();
        }
        if (next is not null)
            Start(network, next);
        foreach (Action<PageFile> deliver in request.Waiting)
            deliver(file);
    }

    private bool TryGetKept(string location, [NotNullWhen(true)] out PageFile? file)
    {
        file = null;
        if (!_kept.TryGetValue(location, out LinkedListNode<Kept>? node))
            return false;
        _keptOrder.Remove(node);
        _keptOrder.AddLast(node);
        file = node.Value.File;
        return true;
    }

    // The file kept last stays also when it is larger than all may be together.
    private void Keep(string address, PageFile file)
    {
        if (_kept.TryGetValue(address, out LinkedListNode<Kept>? known))
            Drop(known);
        LinkedListNode<Kept> node = _keptOrder.AddLast(new Kept(address, file));
        _kept[address] = node;
        _heldBytes += node.Value.Bytes;
        while (_keptOrder.Count > 1 && (_heldBytes > _maxKeptBytes || _keptOrder.Count > MaxKept))
            Drop(_keptOrder.First!);
    }

    private void Drop(LinkedListNode<Kept> node)
    {
        _kept.Remove(node.Value.Address);
        _keptOrder.Remove(node);
        _heldBytes -= node.Value.Bytes;
    }
}
