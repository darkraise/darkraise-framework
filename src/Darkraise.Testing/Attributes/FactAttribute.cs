using System.Runtime.CompilerServices;

namespace Darkraise.Testing;

/// <summary>Marks a method without parameters as a test.</summary>
/// <param name="sourceFilePath">The file that declares the test; the compiler supplies it.</param>
/// <param name="sourceLineNumber">The line that declares the test; the compiler supplies it.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public class FactAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
    : Attribute
{
    /// <summary>The file that declares the test, as the compiler supplied it; null when unknown.</summary>
    public string? SourceFilePath { get; } = sourceFilePath;

    /// <summary>The line that declares the test, as the compiler supplied it; null when unknown.</summary>
    public int? SourceLineNumber { get; } = sourceLineNumber < 1 ? null : sourceLineNumber;

    /// <summary>Run only when explicit tests are enabled.</summary>
    public bool Explicit { get; set; }

    /// <summary>Additional attempts after a test failure.</summary>
    public int Retry { get; set; }

    /// <summary>Number of successful iterations required.</summary>
    public int Repeat { get; set; } = 1;

    /// <summary>Skip when this static Boolean member is true.</summary>
    public string? SkipWhen { get; set; }

    /// <summary>Skip unless this static Boolean member is true.</summary>
    public string? SkipUnless { get; set; }

    /// <summary>The reason the test is skipped; null runs it.</summary>
    public string? Skip { get; set; }

    /// <summary>The name reports show; null shows the test's id.</summary>
    public string? DisplayName { get; set; }

    /// <summary>The test's time limit in milliseconds; 0 declares none.</summary>
    public int Timeout { get; set; }
}
