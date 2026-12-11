using System.Runtime.CompilerServices;

namespace Darkraise.Testing;

/// <summary>Marks a method as a test run once per row of its data attributes.</summary>
/// <param name="sourceFilePath">The file that declares the test; the compiler supplies it.</param>
/// <param name="sourceLineNumber">The line that declares the test; the compiler supplies it.</param>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public class TheoryAttribute([CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
    : FactAttribute(sourceFilePath, sourceLineNumber);
