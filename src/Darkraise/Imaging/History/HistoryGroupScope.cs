namespace Darkraise.Imaging;

// doc 11 §Step grouping mechanism 3: an explicit bracket for app-composed flows that must read as one
// undo step (e.g. "New From Clipboard" = add layer + set name + move). OpenGroup returns the SAME
// scope instance for a nested open (Depth counts them), so an inner Dispose is a no-op until the
// outermost Dispose runs — nested scopes flatten into the outermost. Because every SetDisplayName call
// mutates the one shared instance, whichever caller (outer or inner) names it last wins for the
// eventual coalesced entry; that is "name propagation" with no extra bookkeeping.
public sealed class HistoryGroupScope : IDisposable
{
    private readonly HistoryLog _log;
    private string _name;
    internal int Depth; // nested scopes flatten into the outermost
    internal int StartIndex; // entries index where the group's own range begins (HistoryLog.OpenGroup: _cursor + 1)

    internal HistoryGroupScope(HistoryLog log, string name, int startIndex)
    {
        _log = log;
        _name = name;
        StartIndex = startIndex;
    }

    public void SetDisplayName(string name) => _name = name;

    public void Dispose() => _log.CloseGroup(this, _name);
}
