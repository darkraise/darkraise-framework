namespace Darkraise.Win32UI.AutomationApp.Ocr.Google;

internal class GoogleOcrResponse
{
    public AnnotateImageResponse[] Responses { get; set; } = [];
}

internal class AnnotateImageResponse
{
    public EntityAnnotation[] TextAnnotations { get; set; } = [];
}

internal class EntityAnnotation
{
    public string Description { get; set; } = string.Empty;
    public BoundingPoly BoundingPoly { get; set; } = new();
}

internal class BoundingPoly
{
    public Vertex[] Vertices { get; set; } = [];
}

internal class Vertex
{
    public int X { get; set; }
    public int Y { get; set; }
}
