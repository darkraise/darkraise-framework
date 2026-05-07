namespace Darkraise.Win32UI.Controls.Tabs.Animation;

internal sealed class TabContentTransition
{
    private TabContentAnimation _animation = TabContentAnimation.None;
    private TimeSpan _duration;
    private TimeSpan _elapsed;

    public TabContentAnimation Animation => _animation;
    public float Progress { get; private set; }
    public bool IsComplete { get; private set; } = true;
    public int SlideDirection { get; private set; }

    public void Begin(TabContentAnimation animation, TimeSpan duration, int slideDirection = 1)
    {
        _animation = animation;
        _duration = duration;
        _elapsed = TimeSpan.Zero;
        Progress = 0f;
        SlideDirection = slideDirection;
        IsComplete = animation == TabContentAnimation.None || duration <= TimeSpan.Zero;
        if (IsComplete)
            Progress = 1f;
    }

    public void Tick(TimeSpan dt)
    {
        if (IsComplete)
            return;
        _elapsed += dt;
        if (_elapsed >= _duration)
        {
            Progress = 1f;
            IsComplete = true;
            return;
        }
        Progress = (float)(_elapsed.TotalMilliseconds / _duration.TotalMilliseconds);
    }

    public void Cancel()
    {
        IsComplete = true;
        Progress = 1f;
    }
}
