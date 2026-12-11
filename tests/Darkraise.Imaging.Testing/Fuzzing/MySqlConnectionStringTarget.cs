using System.Text;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>data-mysql-connstring</c> target: the input, as UTF-8, is a keyword string for
/// <see cref="MySqlSourceOptions.Parse"/>; parsed options are printed back with <see cref="MySqlSourceOptions.ToString"/>.
/// The parser refuses with exactly <see cref="ArgumentException"/>, so a derived type such as
/// <see cref="ArgumentOutOfRangeException"/> still counts as a crash.
/// </summary>
public static class MySqlConnectionStringTarget
{
    /// <summary>The largest input run: connection strings are short, and a larger input would only measure string allocation.</summary>
    public const int MaxInputBytes = 16_384;

    // Parsing rents nothing from DatabaseBuffers; 64 KiB bounds what it may.
    private const long MaxRequest = 65_536;

    public static FuzzTarget Target { get; } =
        new(
            "data-mysql-connstring",
            [PostgresMessagesTarget.Prefix],
            [
                "tests/Darkraise.Imaging.Testing/Fuzzing/MySqlConnectionStringTarget.cs",
                "src/Darkraise/Data/Drivers/MySql/ConnectionStrings",
                "src/Darkraise/Data/Drivers/MySql/MySqlSourceOptions.cs",
                "src/Darkraise/Data/Drivers/MySql/MySqlSslMode.cs",
                "src/Darkraise/Data/Drivers/MySql/MySqlGuidFormat.cs",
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
        _ = MySqlSourceOptions.Parse(text).ToString();
    }
}
