using System.Text;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-sqlserver-connstring</c> target: the input, as UTF-8, is a keyword string for
/// <see cref="SqlServerSourceOptions.Parse"/>; parsed options are printed back with <see cref="SqlServerSourceOptions.ToString"/>.
/// The parser refuses with exactly <see cref="ArgumentException"/>, so a derived type such as
/// <see cref="ArgumentOutOfRangeException"/> still counts as a crash.
/// </summary>
public static class SqlServerConnectionStringTarget
{
    /// <summary>The largest input run: connection strings are short, and a larger input would only measure string allocation.</summary>
    public const int MaxInputBytes = 16_384;

    // Parsing rents nothing from DatabaseBuffers; 64 KiB bounds what it may.
    private const long MaxRequest = 65_536;

    public static FuzzTarget Target { get; } =
        new(
            "data-sqlserver-connstring",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/SqlServerConnectionStringTarget.cs",
                "src/Darkraise/Data/Drivers/SqlServer/ConnectionStrings",
                "src/Darkraise/Data/Drivers/SqlServer/SqlServerSourceOptions.cs",
                "src/Darkraise/Data/Drivers/SqlServer/SqlServerEncrypt.cs",
                "src/Darkraise/Data/Drivers/DatabaseLimits.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            PostgresMessagesTarget.Budgets(MaxRequest),
            null,
            false,
            Run,
            e => e.GetType() == typeof(ArgumentException)
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.Length > MaxInputBytes)
            return;
        string text = Encoding.UTF8.GetString(input.Span);
        context.MarkIdentifyDone();
        _ = SqlServerSourceOptions.Parse(text).ToString();
    }
}
