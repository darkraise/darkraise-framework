namespace Darkraise.Documents.Office.Presentation;

/// <summary>A slide.</summary>
public sealed class Slide
{
    /// <summary>What is on it, from the back to the front.</summary>
    public IList<SlideShape> Shapes { get; } = [];

    /// <summary>What the speaker sees beside it.</summary>
    public IList<SlideParagraph> Notes { get; } = [];

    /// <summary>Whether it is left out when the slides are shown.</summary>
    public bool IsHidden { get; set; }

    /// <summary>The text of its title; empty when it has none.</summary>
    public string Title => Shapes.OfType<SlideText>().FirstOrDefault(text => text.Kind is SlideTextKind.Title)?.Text ?? "";
}
