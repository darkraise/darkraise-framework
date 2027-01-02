using Darkraise.Css.Cascade;
using Darkraise.Css.Selectors;
using Darkraise.Layout;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web;

// What ends a pass of style, layout or painting that takes too long. Selectors can make a restyle cost the square of the
// document's size and more, so it reads the clock on its way: past LayoutTimeout the page stops updating and keeps what
// it shows, or a part of it when that was its first layout. A pass a script forced ends with the script's own time.
public sealed partial class WebPage
{
    private readonly PassMeter _meter;

    // The page stopped because the system gave a pass no more memory, not because of its time.
    private bool _isShortOfMemory;

    // Runs a pass begun at a time; false when it took too long, which stops the page.
    private bool Bounded(Load page, TimeSpan start, Action pass)
    {
        TimeSpan deadline = start + _options.Limits.LayoutTimeout;
        Interpreter? running = IsBusy ? _engine!.Realm.Interpreter : null;
        bool ofTask = running is not null && running.Deadline < deadline;
        _meter.Begin(ofTask ? running!.Deadline : deadline);
        try
        {
            pass();
            return true;
        }
        catch (Exception e) when (e is PassEndedException or OutOfMemoryException)
        {
            page.Styles.Interrupted();
            if (_layout is { IsTaken: true })
                _layout = null;
            bool isShort = e is OutOfMemoryException;
            if (isShort && running is not null)
                throw;
            if (ofTask)
                throw running!.TimedOut();
            Stop(page, _host.Now - start, isShort);
            return false;
        }
        finally
        {
            _meter.End();
        }
    }

    // Updates the page no more: what it shows stands.
    private void Stop(Load page, TimeSpan spent, bool isShortOfMemory = false)
    {
        (_layoutStopped, _isShortOfMemory) = (spent, isShortOfMemory);
        page.Styles.Halt();
    }

    // A page that stopped before its view had a size shows nothing for good, so it goes on once the view has one. That is
    // one more pass at most: the frame it stops at then has a size.
    private void ResumeUnsized()
    {
        if (_layoutStopped is null || _current is not { } page)
            return;
        page.Styles.Resume();
        (_layoutStopped, _layout, _frame) = (null, null, null);
        _stoppedUnpainted = _isPart = false;
    }

    // How many times less than a whole layout those of a page's first part may keep, each tried when the one before took
    // too long, and the share of LayoutTimeout each has.
    private static readonly int[] FirstParts = [16, 512];
    private static readonly int[] LaterParts = [1, .. FirstParts];
    private const int FirstPartTime = 4;

    // The first layout took too long, or a later one that took over boxes of the last, which is lost with it: lays out as much
    // of the page as may still be done in time, so that it shows something. What was laid out whole before may be so again.
    private void LayOutPart(Load page, bool isLater = false)
    {
        page.Styles.StylesPseudoElements = true;
        int laidOut = 0;
        foreach (int part in isLater ? LaterParts : FirstParts)
        {
            TimeSpan time = part == 1 ? _options.Limits.LayoutTimeout : _options.Limits.LayoutTimeout / FirstPartTime;
            _meter.Begin(_host.Now + time);
            try
            {
                page.Styles.StylePart();
                _meter.Begin(_host.Now + time);
                _layout = RunLayout(page, new LayoutBudget(_meter, part, page.RoomForLayout(_place is null)));
                laidOut = part;
                break;
            }
            catch (Exception e) when (e is PassEndedException or OutOfMemoryException)
            {
                page.Styles.Interrupted();
            }
            finally
            {
                _meter.End();
            }
        }
        page.Styles.StylesPseudoElements = false;
        page.HoldLayout(_layout?.HeldBytes ?? 0);
        if (_layout is null)
            return;
        Settle(page, StyleImpact.Layout);
        _stoppedUnpainted = true;
        _isPart = laidOut > 1;
    }

    private sealed class PassMeter(IWebHost host) : ISelectorMeter
    {
        private const int StepsPerCheck = 4096;

        private TimeSpan _deadline = TimeSpan.MaxValue;
        private int _left = StepsPerCheck;

        public void Begin(TimeSpan deadline) => (_deadline, _left) = (deadline, StepsPerCheck);

        public void End() => _deadline = TimeSpan.MaxValue;

        // Between passes a script may read what a value or a drawing makes it work out: that is a part of its task.
        public void Step(int count)
        {
            if (_deadline == TimeSpan.MaxValue)
            {
                Heap.Step(count);
                return;
            }
            _left -= count;
            if (_left > 0)
                return;
            _left = StepsPerCheck;
            if (host.Now >= _deadline)
                throw new PassEndedException();
        }

        public void Allocate(long bytes) { }
    }
}
