namespace Darkraise.Tests.Win32UI;

using Darkraise.Win32UI.Controls;

public class NodeGraphAnnotationModelTests
{
    [Fact]
    public void AnnotationsAreMovableAndResizableByDefault()
    {
        var annotation = new GraphAnnotation();
        Assert.True(annotation.Movable);
        Assert.True(annotation.Resizable);
    }

    [Fact]
    public void BoundsReadAndWriteAllFourComponents()
    {
        var annotation = new GraphAnnotation
        {
            X = 1f,
            Y = 2f,
            Width = 30f,
            Height = 40f,
        };
        Assert.Equal(new GraphBounds(1f, 2f, 30f, 40f), annotation.Bounds);
        Assert.Equal(31f, annotation.Bounds.Right);
        Assert.Equal(42f, annotation.Bounds.Bottom);

        annotation.SetBounds(new GraphBounds(5f, 6f, 70f, 80f));
        Assert.Equal(5f, annotation.X);
        Assert.Equal(80f, annotation.Height);
    }

    [Fact]
    public void BoundsEventArgsCarryBothRectangles()
    {
        var annotation = new GraphAnnotation();
        var args = new GraphAnnotationBoundsEventArgs(
            annotation,
            new GraphBounds(0f, 0f, 10f, 10f),
            new GraphBounds(5f, 5f, 10f, 10f)
        );
        Assert.Same(annotation, args.Annotation);
        Assert.Equal(5f, args.To.X);
        Assert.Equal(0f, args.From.X);
        Assert.Equal(new GraphBounds(1f, 2f, 3f, 4f), new GraphAnnotationDrawnEventArgs(new GraphBounds(1f, 2f, 3f, 4f)).Bounds);
    }
}
