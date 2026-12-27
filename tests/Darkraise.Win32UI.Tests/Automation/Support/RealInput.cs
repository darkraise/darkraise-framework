using System.Runtime.CompilerServices;
using Darkraise.Win32UI.Automation.Input;
using Darkraise.Win32UI.Core;

namespace Darkraise.Win32UI.Tests.Automation.Support;

/// <summary>
/// A fact that moves the real pointer, presses real keys or covers the screen: skipped unless DARKRAISE_REAL_INPUT=1, so
/// that a run of the suite leaves the desktop to whoever works at it.
/// </summary>
public sealed class RealInputFactAttribute : FactAttribute
{
    public const string Variable = "DARKRAISE_REAL_INPUT";

    internal static readonly bool Allowed = Environment.GetEnvironmentVariable(Variable) == "1";

    public RealInputFactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        if (!Allowed)
            Skip = $"Uses the real mouse, keyboard or screen; set {Variable}=1 to run it.";
    }
}

/// <summary>Stands in for the real sink while real input is not allowed: a test that reaches it fails.</summary>
internal sealed class RefusingInputSink : InputSink
{
    internal const string Message =
        "This test sends real input: record it with RecordingInputSink, or make the test a [RealInputFact].";

    [ModuleInitializer]
    internal static void Install()
    {
        if (!RealInputFactAttribute.Allowed)
            Current = new RefusingInputSink();
    }

    protected override InputAnswer SendInputCore(INPUT[] inputs) => throw new InvalidOperationException(Message);

    protected override InputAnswer SetCursorPosCore(int x, int y) => throw new InvalidOperationException(Message);
}
