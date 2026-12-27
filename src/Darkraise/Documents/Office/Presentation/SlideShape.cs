namespace Darkraise.Documents.Office.Presentation;

/// <summary>Something on a slide. Shapes of a group are on the slide like all others.</summary>
public abstract class SlideShape
{
    private protected SlideShape() { }

    /// <summary>The name that the program shows for it.</summary>
    public string Name { get; set; } = "";

    /// <summary>What it shows, in words.</summary>
    public string? Description { get; set; }

    /// <summary>Where it is on the slide, before it is turned.</summary>
    public SlideBox Box { get; set; }
}

/// <summary>A place on a slide in points, of which an inch has 72.</summary>
/// <param name="Left">The distance from the left side.</param>
/// <param name="Top">The distance from the top.</param>
/// <param name="Width">The width.</param>
/// <param name="Height">The height.</param>
public readonly record struct SlideBox(double Left, double Top, double Width, double Height);
