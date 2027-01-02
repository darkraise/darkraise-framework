using System.Buffers.Binary;
using System.Numerics;
using Darkraise.Graphics;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

/// <summary>
/// The <c>graphics-canvas</c> target: the input is a program for a <see cref="Canvas"/> under small limits, one byte for a step
/// and the bytes after it for its numbers. It is drawn on a whole picture and on three bands of it, and unless a step was
/// refused for its cost, the bands must be the same as the whole.
/// </summary>
/// <remarks>
/// A step past a limit is left out and the program goes on. Any other exception is a crash, and so is a band that differs.
/// </remarks>
public static class GraphicsCanvasTarget
{
    /// <summary>A longer input returns before it draws.</summary>
    public const int MaxFileBytes = 65_536;

    private const int Width = 48;
    private const int Height = 40;

    /// <summary>The target.</summary>
    public static FuzzTarget Target { get; } =
        new(
            "graphics-canvas",
            ["Darkraise.Graphics"],
            [
                "src/Darkraise/Graphics",
                "tests/Darkraise.Imaging.Testing/Fuzzing/GraphicsCanvasTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            new FuzzBudgets(MaxRequest: 1_048_576, IdentifyBudget: 1_048_576, BufferBudget: 1_048_576, HeapCeiling: 268_435_456),
            null,
            false,
            Run,
            _ => false
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length is 0 or > MaxFileBytes)
            return;
        context.MarkIdentifyDone();
        PixelFormat format = (input.Span[0] % 4) switch
        {
            0 => PixelFormat.Rgba8,
            1 => PixelFormat.Bgra16,
            2 => PixelFormat.Gray8,
            _ => PixelFormat.RgbaFloat,
        };
        using PixelBuffer whole = PixelBuffer.Allocate(Width, Height, format);
        bool complete = new Drawing(input.Span[1..], whole, 0, context.CancellationToken).Draw();
        int first = 0;
        foreach (int rows in (ReadOnlySpan<int>)[1, 22, 17])
        {
            using PixelBuffer band = PixelBuffer.Allocate(Width, rows, format);
            complete &= new Drawing(input.Span[1..], band, first, context.CancellationToken).Draw();
            for (int y = 0; y < rows && complete; y++)
            {
                if (!band.GetRow(0, y).SequenceEqual(whole.GetRow(0, first + y)))
                    throw new InvalidOperationException($"Row {first + y} of a band differs from the whole picture.");
            }

            first += rows;
        }
    }

    // Nested, so that only a run initializes it: FuzzTargets.All does not, before SharpFuzz maps its trace memory.
    private static class Bounds
    {
        internal static readonly GraphicsLimits Limits = new()
        {
            MaxPathPoints = 4_096,
            MaxEdgePixels = 1 << 18,
            MaxLayerBytes = 1 << 20,
        };
    }

    private ref struct Drawing(ReadOnlySpan<byte> program, PixelBuffer target, int firstRow, CancellationToken cancellationToken)
    {
        private readonly Canvas _canvas = new(target, new PointI(0, firstRow), Bounds.Limits, cancellationToken);
        private readonly CancellationToken _cancellationToken = cancellationToken;
        private ReadOnlySpan<byte> _left = program;
        private PathBuilder _builder = new();
        private GraphicsPath _path = GraphicsPath.Rectangle(new RectD(4, 4, 30, 25));
        private Paint _paint = new SolidPaint(new ColorRgba(200, 40, 90, 255));

        // The states saved since each open group began; those saved inside one end with it.
        private readonly Stack<int> _groups = [];
        private int _saves;
        private int _combined;

        internal bool Draw()
        {
            bool complete = true;
            int refused = 0;
            for (int steps = 0; !_left.IsEmpty && steps < 400; steps++)
            {
                try
                {
                    Step(Byte());
                }
                catch (LimitExceededException)
                {
                    complete = false;
                    if (++refused > 20)
                        break;
                }
            }

            for (; _groups.Count > 0; _groups.Pop())
                _canvas.EndGroup();
            return complete;
        }

        private void Step(byte step)
        {
            if (step % 24 is > 0 and < 7 && _builder.CurrentPoint is null)
                _builder.MoveTo(10, 10);
            switch (step % 24)
            {
                case 0:
                    _builder.MoveTo(Number(), Number());
                    break;
                case 1:
                case 2:
                    _builder.LineTo(Number(), Number());
                    break;
                case 3:
                    _builder.QuadraticTo(Number(), Number(), Number(), Number());
                    break;
                case 4:
                    _builder.CubicTo(Number(), Number(), Number(), Number(), Number(), Number());
                    break;
                case 5:
                    _builder.ArcTo(Number(), Number(), Number(), (step & 64) != 0, (step & 128) != 0, Number(), Number());
                    break;
                case 6:
                    _builder.Close();
                    break;
                case 7:
                    _path = _builder.ToPath();
                    _builder = new PathBuilder();
                    break;
                case 8:
                case 9:
                    _canvas.Fill(_path, _paint, Rule(step));
                    break;
                case 10:
                case 11:
                    _canvas.Stroke(_path, Pen(), _paint);
                    break;
                case 12:
                    _canvas.Clip(_path, Rule(step));
                    break;
                case 13:
                    _canvas.Save();
                    _saves++;
                    break;
                case 14 when _saves > 0:
                    _canvas.Restore();
                    _saves--;
                    break;
                case 15:
                    _canvas.Transform(Matrix());
                    break;
                case 16:
                    _canvas.Opacity = Byte() / 255.0;
                    _canvas.Blend = (PaintBlend)(Byte() % 16);
                    break;
                case 17 when _groups.Count < 8:
                    _canvas.BeginGroup((step & 32) != 0, (step & 64) != 0);
                    _groups.Push(_saves);
                    _saves = 0;
                    break;
                case 18 when _groups.Count > 0:
                    _saves = _groups.Pop();
                    _canvas.EndGroup();
                    break;
                case 19:
                    _canvas.BeginGroup();
                    try
                    {
                        _canvas.Fill(_path, _paint);
                    }
                    finally
                    {
                        _canvas.Mask = _canvas.EndMask((MaskKind)(Byte() % 2), new ColorRgba(Byte(), 90, 200, 255));
                    }

                    break;
                case 20:
                    _paint = Gradient();
                    break;
                case 21:
                    _paint = Mesh();
                    break;
                case 22:
                    _paint = Picture();
                    break;
                case 23 when _combined++ < 20:
                    GraphicsPath other = _builder.ToPath();
                    _path = _path.Combine(
                        other,
                        (PathOperation)(Byte() % 4),
                        Rule(step),
                        Rule(Byte()),
                        Bounds.Limits,
                        _cancellationToken
                    );
                    break;
            }
        }

        private static FillRule Rule(byte step) => (step & 128) != 0 ? FillRule.EvenOdd : FillRule.NonZero;

        private byte Byte()
        {
            if (_left.IsEmpty)
                return 0;
            byte value = _left[0];
            _left = _left[1..];
            return value;
        }

        // Mostly a place on the picture or near it in quarters or finer, and now and then a number that is hard on everyone.
        private double Number()
        {
            byte first = Byte();
            if (first < 240)
                return ((first - 80) / 2.0) + ((first & 3) == 3 ? Byte() / 1024.0 : 0);
            Span<byte> bits = stackalloc byte[8];
            switch (first)
            {
                case 240:
                    return double.NaN;
                case 241:
                    return double.PositiveInfinity;
                case 242:
                    return double.MaxValue;
                case 243:
                    return 1e-9 * Byte();
                case < 250:
                    return (Byte() - 128) * Math.Pow(8, first - 243);
                default:
                    for (int i = 0; i < 8; i++)
                        bits[i] = Byte();
                    return BinaryPrimitives.ReadDoubleLittleEndian(bits);
            }
        }

        private double Finite() => Number() is var value && double.IsFinite(value) ? value : 1;

        private double Size() => Math.Abs(Finite());

        private Matrix3x2D Matrix()
        {
            byte kind = Byte();
            return (kind % 3) switch
            {
                0 => Matrix3x2D.Rotation(Byte() / 20.0, new PointD(24, 20)),
                1 => Matrix3x2D.Scale(Byte() / 64.0, Byte() / 64.0),
                _ => new Matrix3x2D(Number(), Number(), Number(), Number(), Number(), Number()),
            };
        }

        private Vector4 Color() => new Vector4(Byte(), Byte(), Byte(), Byte()) / 255;

        private Stroke Pen()
        {
            byte kind = Byte();
            double[] dashes = new double[kind >> 6];
            for (int i = 0; i < dashes.Length; i++)
                dashes[i] = Size();
            return new Stroke(Size())
            {
                Cap = (LineCap)(kind % 3),
                Join = (LineJoin)((kind >> 2) % 4),
                MiterLimit = Size(),
                Dashes = [.. dashes],
                DashOffset = Finite(),
            };
        }

        private Paint Gradient()
        {
            byte kind = Byte();
            var stops = new GradientStop[1 + (kind >> 6)];
            for (int i = 0; i < stops.Length; i++)
                stops[i] = new GradientStop(Byte() / 200.0, Color());
            var spread = (GradientSpread)(kind % 6);
            double angle = Byte() / 40.0;
            return (Byte() % 4) switch
            {
                0 => new LinearGradientPaint(Point(), Point(), stops, spread),
                1 => new RadialGradientPaint(Point(), Size(), Point(), Size(), stops, spread),
                2 => new ConicGradientPaint(Point(), stops, angle, angle + 0.1 + (Byte() / 40.0), spread),
                _ => new SolidPaint(stops[0].Color),
            };
        }

        private PointD Point() => new(Finite(), Finite());

        private MeshPaint Mesh()
        {
            byte kind = Byte();
            if ((kind & 1) != 0)
            {
                var points = new PointD[(kind & 2) != 0 ? 12 : 16];
                for (int i = 0; i < points.Length; i++)
                    points[i] = Point();
                return new MeshPaint([new MeshPatch(points, [Color(), Color(), Color(), Color()])]);
            }

            var vertices = new MeshVertex[6];
            for (int i = 0; i < vertices.Length; i++)
                vertices[i] = new MeshVertex(Point(), Color());
            return MeshPaint.FromLattice(vertices, (kind & 2) != 0 ? 3 : 2);
        }

        private Paint Picture()
        {
            byte kind = Byte();
            using PixelBuffer picture = PixelBuffer.Allocate(1 + (Byte() % 9), 1 + (Byte() % 9), PixelFormat.Rgba8);
            byte value = Byte();
            foreach (ref byte sample in picture.GetPlane(0).Span)
                sample = value = (byte)((value * 5) + 17);
            var paint = new ImagePaint(
                picture,
                (TileMode)(kind % 4),
                (TileMode)((kind >> 2) % 4),
                (ImageSampling)((kind >> 4) % 2)
            );
            return (kind & 32) != 0 ? paint.WithMatrix(Matrix()) : paint;
        }
    }
}
