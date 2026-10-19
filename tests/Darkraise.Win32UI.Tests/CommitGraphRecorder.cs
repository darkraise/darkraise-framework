using System.Reflection;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Win32UI.Tests;

// An IDrawingContext that records every call instead of drawing, so paint code can be asserted headlessly.
// DispatchProxy is reflection-based, which is fine in the (non-AOT) test project.
public class CommitGraphRecorder : DispatchProxy
{
    public List<(string Method, object?[] Arguments)> Calls { get; } = [];

    public static (IDrawingContext Context, CommitGraphRecorder Recorder) Create()
    {
        var context = DispatchProxy.Create<IDrawingContext, CommitGraphRecorder>();
        return (context, (CommitGraphRecorder)(object)context);
    }

    // Replaces the 6 px per character measure, for tests that need glyphs of different widths.
    public Func<string, float>? TextWidth { get; set; }

    // Text measures 6 px per character and 14 px high, so badge and prefix layout is deterministic.
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        args ??= [];
        Calls.Add((targetMethod.Name, args));
        if (targetMethod.Name == nameof(IDrawingContext.MeasureText))
            return (TextWidth?.Invoke((string)args[0]!) ?? ((string)args[0]!).Length * 6f, 14f);
        if (targetMethod.Name == nameof(IDrawingContext.CreatePath))
            return DispatchProxy.Create<IPathBuilder, CommitGraphPathRecorder>();
        if (targetMethod.Name == "get_PixelScale")
            return 1f;
        if (targetMethod.Name == nameof(IDrawingContext.TransformPoint))
            return ((float)args[0]!, (float)args[1]!);
        var type = targetMethod.ReturnType;
        return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
    }

    public IReadOnlyList<string> Texts =>
        Calls.Where(call => call.Method == nameof(IDrawingContext.DrawText)).Select(call => (string)call.Arguments[0]!).ToArray();

    // The fontStyle bitfield of the DrawText call that drew this text: bit 0 is bold.
    public int StyleOf(string text) =>
        (int)
            Calls.First(call => call.Method == nameof(IDrawingContext.DrawText) && (string)call.Arguments[0]! == text).Arguments[
                3
            ]!;

    public int Count(string method) => Calls.Count(call => call.Method == method);

    public IReadOnlyList<(float X1, float Y1, float X2, float Y2)> Lines =>
        Calls
            .Where(call => call.Method == nameof(IDrawingContext.DrawLine))
            .Select(call =>
                ((float)call.Arguments[0]!, (float)call.Arguments[1]!, (float)call.Arguments[2]!, (float)call.Arguments[3]!)
            )
            .ToArray();

    public IReadOnlyList<(float X, float Y, float W, float H, Color Color)> Rectangles =>
        Calls
            .Where(call => call.Method == nameof(IDrawingContext.FillRectangle))
            .Select(call =>
                (
                    (float)call.Arguments[0]!,
                    (float)call.Arguments[1]!,
                    (float)call.Arguments[2]!,
                    (float)call.Arguments[3]!,
                    (Color)call.Arguments[4]!
                )
            )
            .ToArray();
}

public class CommitGraphPathRecorder : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(targetMethod);
        var type = targetMethod.ReturnType;
        return type == typeof(void) || !type.IsValueType ? null : Activator.CreateInstance(type);
    }
}
