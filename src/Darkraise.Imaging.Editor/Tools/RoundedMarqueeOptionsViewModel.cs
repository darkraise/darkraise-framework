namespace Darkraise.Imaging.Editor.Tools;

/// <summary>The Rounded Rectangle Marquee's strip: one corner radius for all four corners, in document pixels.</summary>
public sealed class RoundedMarqueeOptionsViewModel : ToolOptionsViewModel
{
    public const double MinRadius = 0;
    public const double MaxRadius = 1_000;

    private double _radius = 16;

    public double Radius
    {
        get => _radius;
        set => Set(ref _radius, Math.Clamp(value, MinRadius, MaxRadius));
    }

    public override void Load(ToolOptionsSettings settings) => Radius = settings.RoundedMarquee.Radius;

    public override void Persist(IEditorSettingsStore prefs) =>
        prefs.Update(s => s with { ToolOptions = s.ToolOptions with { RoundedMarquee = new RoundedMarqueeOptions(Radius) } });
}
