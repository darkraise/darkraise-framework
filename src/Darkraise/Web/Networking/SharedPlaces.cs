namespace Darkraise.Web.Networking;

/// <summary>
/// Places that all pages of a browser share, such as those of open requests. One site gets a part of them at most, some are
/// kept for the user's own requests, and the sites that wait get the next free ones in turn.
/// </summary>
/// <param name="count">How many places there are.</param>
/// <param name="perSite">The most that one site holds.</param>
/// <param name="reserved">How many of them no site gets.</param>
internal sealed class SharedPlaces(int count, int perSite, int reserved)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Holder> _sites = new(StringComparer.Ordinal);
    private readonly Holder _user = new("");

    // The sites with somebody who waits, the next one first.
    private readonly LinkedList<Holder> _turns = [];
    private int _taken;

    /// <summary>Waits for a place.</summary>
    /// <param name="site">The site that asks; null for the user.</param>
    /// <param name="cancellationToken">Ends the wait.</param>
    /// <returns>The place, which is free again once it is disposed.</returns>
    public async Task<IDisposable> EnterAsync(string? site, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Holder holder;
        LinkedListNode<TaskCompletionSource> waiting;
        lock (_gate)
        {
            holder = HolderOf(site);
            if (holder.Waiting.Count == 0 && MayEnter(holder))
            {
                Take(holder);
                return new Place(this, holder);
            }
            waiting = holder.Waiting.AddLast(new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            if (holder != _user && holder.Waiting.Count == 1)
                _turns.AddLast(holder);
        }
        using (cancellationToken.UnsafeRegister(_ => GiveUp(holder, waiting, cancellationToken), null))
            await waiting.Value.Task.ConfigureAwait(false);
        return new Place(this, holder);
    }

    private Holder HolderOf(string? site)
    {
        if (site is null)
            return _user;
        if (!_sites.TryGetValue(site, out Holder? holder))
            _sites[site] = holder = new Holder(site);
        return holder;
    }

    private bool MayEnter(Holder holder) =>
        holder == _user ? _taken < count : _taken < count - reserved && holder.Taken < perSite;

    private void Take(Holder holder)
    {
        holder.Taken++;
        _taken++;
    }

    private void GiveUp(Holder holder, LinkedListNode<TaskCompletionSource> waiting, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            // It has its place already.
            if (waiting.List is null)
                return;
            holder.Waiting.Remove(waiting);
            if (holder != _user && holder.Waiting.Count == 0)
                _turns.Remove(holder);
            ForgetIdle(holder);
        }
        waiting.Value.TrySetCanceled(cancellationToken);
    }

    private void Leave(Holder holder)
    {
        lock (_gate)
        {
            holder.Taken--;
            _taken--;
            while (_user.Waiting.Count > 0 && MayEnter(_user))
                Admit(_user);
            for (LinkedListNode<Holder>? turn = _turns.First; turn is not null; )
            {
                Holder next = turn.Value;
                if (!MayEnter(next))
                {
                    turn = turn.Next;
                    continue;
                }
                Admit(next);
                _turns.Remove(turn);
                if (next.Waiting.Count > 0)
                    _turns.AddLast(next);
                turn = _turns.First;
            }
            ForgetIdle(holder);
        }
    }

    private void Admit(Holder holder)
    {
        TaskCompletionSource first = holder.Waiting.First!.Value;
        holder.Waiting.RemoveFirst();
        Take(holder);
        first.TrySetResult();
    }

    private void ForgetIdle(Holder holder)
    {
        if (holder != _user && holder.Taken == 0 && holder.Waiting.Count == 0)
            _sites.Remove(holder.Site);
    }

    private sealed class Holder(string site)
    {
        public string Site => site;

        public int Taken { get; set; }

        public LinkedList<TaskCompletionSource> Waiting { get; } = [];
    }

    private sealed class Place(SharedPlaces places, Holder holder) : IDisposable
    {
        private int _isLeft;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _isLeft, 1) == 0)
                places.Leave(holder);
        }
    }
}
