using Darkraise.Css.Selectors;
using Darkraise.Scripting.Runtime;

namespace Darkraise.Web;

// What ends a pass of style, layout or painting that takes too long. Selectors can make a restyle cost the square of the
// document's size and more, so it reads the clock on its way: past LayoutTimeout the page stops updating and keeps what
// it shows, and a pass a script forced ends with the script's own time.
public sealed partial class WebPage
{
    private readonly PassMeter _meter;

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
        catch (PassEndedException)
        {
            page.Styles.Interrupted();
            if (ofTask)
                throw running!.TimedOut();
            Stop(page, _host.Now - start);
            return false;
        }
        finally
        {
            _meter.End();
        }
    }

    // Updates the page no more: what it shows stands.
    private void Stop(Load page, TimeSpan spent)
    {
        _layoutStopped = spent;
        page.Styles.Halt();
    }

    private sealed class PassEndedException : Exception;

    private sealed class PassMeter(IWebHost host) : ISelectorMeter
    {
        private const int StepsPerCheck = 4096;

        private TimeSpan _deadline = TimeSpan.MaxValue;
        private int _left = StepsPerCheck;

        public void Begin(TimeSpan deadline) => (_deadline, _left) = (deadline, StepsPerCheck);

        public void End() => _deadline = TimeSpan.MaxValue;

        public void Step(int count)
        {
            _left -= count;
            if (_left > 0)
                return;
            _left = StepsPerCheck;
            if (_deadline != TimeSpan.MaxValue && host.Now >= _deadline)
                throw new PassEndedException();
        }

        public void Allocate(long bytes) { }
    }
}
