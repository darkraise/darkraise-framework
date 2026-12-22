namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>font-sfnt</c> target: the whole input is a TrueType or OpenType font, a collection of them or a WOFF font, read
/// as <see cref="FontRun"/> says.
/// </summary>
public static class FontSfntTarget
{
    public static FuzzTarget Target { get; } =
        new(
            "font-sfnt",
            FontRun.Prefixes,
            FontRun.Sources("FontSfntTarget.cs"),
            FontRun.Budgets,
            "font-sfnt.dict",
            false,
            Run,
            FontRun.IsExpected
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length <= FontRun.MaxFileBytes)
        {
            FontRun.Run(input, null, context);
        }
    }
}
