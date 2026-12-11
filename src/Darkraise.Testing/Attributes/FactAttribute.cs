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

    /// <summary>The reason the test is skipped; null runs it.</summary>
    public string? Skip { get; set; }

    /// <summary>The name reports show; null shows the test's id.</summary>
    public string? DisplayName { get; set; }

    /// <summary>The test's time limit in milliseconds; 0 declares none.</summary>
    public int Timeout { get; set; }
}
