namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

public class AnimateBuilder : ViewBuilder<Animate, AnimateBuilder>
{
    public AnimateBuilder(AnimationType type, Control child)
        : base(new Animate { Type = type, Child = child }) { }

    public AnimateBuilder Duration(TimeSpan d)
    {
        Control.Duration = d;
        return this;
    }

    public AnimateBuilder IsActive(bool active)
    {
        Control.IsActive = active;
        return this;
    }
}
