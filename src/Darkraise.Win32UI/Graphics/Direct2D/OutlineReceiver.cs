namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Text.Fonts;

// ID2D1SimplifiedGeometrySink as DirectWrite calls it, its arrays as they come.
[GeneratedComInterface]
[Guid("2cd9069e-12e2-11dc-9fed-001143a055f9")]
internal unsafe partial interface IOutlineReceiver
{
    [PreserveSig]
    void SetFillMode(int fillMode);

    [PreserveSig]
    void SetSegmentFlags(int vertexFlags);

    [PreserveSig]
    void BeginFigure(D2D1_POINT_2F startPoint, int figureBegin);

    [PreserveSig]
    void AddLines(D2D1_POINT_2F* points, uint pointsCount);

    [PreserveSig]
    void AddBeziers(D2D1_BEZIER_SEGMENT* beziers, uint beziersCount);

    [PreserveSig]
    void EndFigure(int figureEnd);

    [PreserveSig]
    int Close();
}

// Hands glyph outlines on to managed code, stretched along the line and moved to their place.
[GeneratedComClass]
internal sealed unsafe partial class OutlineReceiver(IGlyphOutlineSink sink, float scaleX, float left, float baseline)
    : IOutlineReceiver
{
    public void SetFillMode(int fillMode) { }

    public void SetSegmentFlags(int vertexFlags) { }

    public void BeginFigure(D2D1_POINT_2F startPoint, int figureBegin) => sink.MoveTo(X(startPoint), Y(startPoint));

    public void AddLines(D2D1_POINT_2F* points, uint pointsCount)
    {
        for (uint i = 0; i < pointsCount; i++)
            sink.LineTo(X(points[i]), Y(points[i]));
    }

    public void AddBeziers(D2D1_BEZIER_SEGMENT* beziers, uint beziersCount)
    {
        for (uint i = 0; i < beziersCount; i++)
        {
            D2D1_BEZIER_SEGMENT curve = beziers[i];
            sink.CubicTo(X(curve.Point1), Y(curve.Point1), X(curve.Point2), Y(curve.Point2), X(curve.Point3), Y(curve.Point3));
        }
    }

    public void EndFigure(int figureEnd) => sink.Close();

    public int Close() => 0;

    private float X(D2D1_POINT_2F point) => left + point.X * scaleX;

    private float Y(D2D1_POINT_2F point) => baseline + point.Y;
}
